using UnityEngine;
using UnityEngine.AI;

// The zombie's brain on this map. ZombieDirector adds it to every zombie it spawns.
//   1. ToBarrier - walks from its hidden spawn point to its barrier, on the spawn-room side
//   2. Tearing   - pulls the boards off, one every few seconds (more boards if the player keeps repairing)
//   3. Climbing  - climbs over the broken door into the map, one zombie at a time
//   4. Chasing   - hunts the player, with the movement rules from the team's ZombieAiController:
//                  walkers move at half the player's speed, sprinters at 0.8x,
//                  throwers close in to 8 m, stop and throw. Up close they hit, as in David's Zombies-game
//                  (50 damage, then again every 0.5, 1 or 2 seconds depending on the zombie).
//                  While the player is down with a Medic self-revive they back off instead (see BackOff).
//                  Where the way to the player goes over a ledge with a link on it (the Showroom stage), it hops
//                  up or down with the climbing animation (Hopping) instead of walking round to the stairs.
// Zombies from floor spawns (no barrier) go straight to Chasing.
// The elevator car has no NavMesh (it moves), so when the player is in it the zombie walks to the doorway,
// steps in on foot, and rides along if the car leaves. See "the elevator" below.
// A zombie that hasn't moved for stuckSeconds (and isn't busy at the boards or attacking) is handed back to the
// director, which spawns it again somewhere else, so one wedged zombie can't hold up the round.
[RequireComponent(typeof(NavMeshAgent))]
public class CasinoZombie : MonoBehaviour
{
    public enum Kind { Walker, Sprinter, Thrower, Boss }
    public enum State { ToBarrier, Tearing, Climbing, Chasing, Hopping }

    public Kind kind = Kind.Walker;
    [Tooltip("How fast it moves, Black Ops 3 style: walk, run, sprint, super sprint (ZombieDirector picks it by round).")]
    public ZombieGaitSet.Tier tier = ZombieGaitSet.Tier.Walk;
    [Tooltip("Speed of each tier as a share of the player's walking speed: walk, run, sprint, super sprint.")]
    public float[] tierShares = { 0.5f, 0.68f, 0.8f, 1f };
    public State state = State.Chasing;
    public ZombieBarrier barrier;
    public Transform target;
    [Tooltip("The player's walking speed. Zombie speeds are a share of this, like in the team's zombie script.")]
    public float playerSpeed = 6f;
    [Tooltip("Multiplies this zombie's speed. Set for all zombies on ZombieDirector > Zombie Speed.")]
    public float speedScale = 1f;

    [Header("Barrier")]
    public float tearInterval = 1.6f;
    public float climbSeconds = 1.3f;
    [Tooltip("How long before a board comes off the pulling animation starts (the wrench is 0.45 s into Zombie_Tear).")]
    public float tearLead = 0.45f;

    [Header("Thrower")]
    public float throwRange = 8f;
    public float throwCooldown = 1.5f;
    public float ballDamage = 25f;

    [Header("Attack")]
    [Tooltip("How close (centre to centre) it has to be to hit the player.")]
    public float attackRange = 1.7f;
    public float attackDamage = 50f;
    [Tooltip("Seconds between hits. Each zombie picks one of these when it spawns.")]
    public float[] attackDelays = { 2f, 1f, 0.5f };
    [Tooltip("The swing before the first hit lands.")]
    public float attackWindUp = 0.35f;

    [Header("Boss (Kind.Boss)")]
    [Tooltip("The Pit Boss's walking speed as a share of the player's. Slow, but it doesn't stop.")]
    public float bossSpeedShare = 0.42f;
    public float bossDamage = 70f;
    public float bossAttackRange = 2.6f;
    public float bossAttackDelay = 1.4f;
    public float bossWindUp = 0.65f;

    [Header("Stuck")]
    [Tooltip("Seconds without moving before the zombie is spawned again somewhere else. 0 = never.")]
    public float stuckSeconds = 30f;

    Animator anim;                      // the first one (null = no model, the capsule stand-in)
    Animator[] anims;                   // every Animator in the model: the Skeleton Ghost prefabs have two, and only the one
                                        // on "Joints" matches the clips, so all of them get the parameters
    NavMeshAgent agent;
    float groundOffset;                 // how far the pivot sits above the floor
    float nextStep, nextRepath, nextTear, nextThrow, stuckSince, climbT, nextAttack, attackDelay = 1f, anchorTime, lastProgress;
    Vector3 anchor;
    bool engaged, wasInReach;
    Vector3 standAt, climbFrom, climbTo;
    bool hasSlot, quitting, tearCued;
    int sightMask = ~0;

    /// Set by ZombieDirector when it removes a zombie itself, so that doesn't count as a kill.
    [HideInInspector] public bool removedQuietly;
    /// When the director first noticed this zombie had no way to reach the player (0 = it can).
    [HideInInspector] public float lostSince;
    /// When the director first noticed this zombie was several rooms behind the player (0 = it isn't).
    [HideInInspector] public float farSince;
    /// Set by the zombie's health when the card that killed it hit the head.
    [HideInInspector] public bool killedByHeadshot;

    // In the elevator the zombie isn't on the NavMesh. These are the steps of walking in and back out.
    enum CarStep { None, In, Free, ToDoor, Out }
    CarStep carStep;
    float freeSpeed;                    // how fast it is walking while off the NavMesh (for the animator)
    float sideAngle;                    // which way this one steps when two zombies end up on the same spot

    /// True while the zombie is in the elevator car or stepping through its doorway.
    public bool InElevator => carStep != CarStep.None;
    /// The point on the floor under the zombie.
    public Vector3 Feet => transform.position - Vector3.up * groundOffset;

    Collider bodyCollider; bool lookedForBody;
    /// Where aim assist aims: the upper chest.
    public Vector3 AimPoint
    {
        get
        {
            if (!lookedForBody) { lookedForBody = true; bodyCollider = GetComponentInChildren<Collider>(); }
            if (bodyCollider == null) return Feet + Vector3.up * 1.3f;
            var b = bodyCollider.bounds;
            return b.center + Vector3.up * (b.extents.y * 0.45f);
        }
    }
    /// The body from the feet to the top of the head, and how wide it is (for aim assist).
    public void Body(out float bottom, out float top, out float radius)
    {
        if (!lookedForBody) { lookedForBody = true; bodyCollider = GetComponentInChildren<Collider>(); }
        if (bodyCollider == null) { bottom = Feet.y; top = bottom + 1.8f; radius = 0.35f; return; }
        var b = bodyCollider.bounds;
        bottom = b.min.y; top = b.max.y; radius = Mathf.Max(0.25f, Mathf.Min(b.extents.x, b.extents.z));
    }
    /// False once it is dying or being taken away.
    public bool IsAlive => enabled && !removedQuietly;

    float TierShare => tierShares != null && (int)tier < tierShares.Length ? tierShares[(int)tier] : 0.5f;
    float MoveSpeed => PaceDriven ? gait.groundSpeed * metresPerUnit * speedScale * pace
                                  : playerSpeed * (kind == Kind.Boss ? bossSpeedShare : TierShare) * speedScale;

    // A hand-made animation sets the zombie's speed itself: it moves exactly as fast as the animation's feet carry it,
    // slowing down, speeding up and pausing with it (the Pit Boss keeps its own steady speed).
    bool PaceDriven => gait != null && gait.handMade && kind != Kind.Boss;
    float pace = 1f; Animator gaitAnimator;

    /// Sets the speed tier (call right after Init). Walkers always walk.
    public void SetTier(ZombieGaitSet.Tier t)
    {
        tier = kind == Kind.Walker || kind == Kind.Boss ? ZombieGaitSet.Tier.Walk : t;
        if (agent != null && agent.enabled) agent.speed = MoveSpeed;
    }

    // ------------------------------------------------------------------ movement cycle
    // Each zombie plays one of the 74 generated cycles (ZombieGaitSet) for its tier, arms down or up at random, in place
    // of the model's Walk1 and Run clips, at the rate that keeps its feet planted at its real speed.
    ZombieGaitSet.Gait gait; float metresPerUnit = 0.116f; bool hasMoveRate;
    static readonly System.Collections.Generic.Dictionary<(RuntimeAnimatorController, AnimationClip), AnimatorOverrideController> overrides =
        new System.Collections.Generic.Dictionary<(RuntimeAnimatorController, AnimationClip), AnimatorOverrideController>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetGaitCache() { overrides.Clear(); }

    void ApplyGait()
    {
        var set = ZombieGaitSet.Get();
        if (set == null || anims == null || anims.Length == 0) return;
        gait = set.Pick(tier, Random.value < 0.5f);
        if (gait == null) return;
        foreach (var a in anims)
        {
            if (a == null || a.runtimeAnimatorController == null) continue;
            var baseCtrl = a.runtimeAnimatorController is AnimatorOverrideController o0 ? o0.runtimeAnimatorController : a.runtimeAnimatorController;
            if (!overrides.TryGetValue((baseCtrl, gait.clip), out var ov) || ov == null)
            {
                ov = new AnimatorOverrideController(baseCtrl) { name = baseCtrl.name + " (" + gait.name + ")" };
                var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>>();
                ov.GetOverrides(list);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].Key != null && (list[i].Key.name == "Walk1" || list[i].Key.name == "Run"))
                        list[i] = new System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>(list[i].Key, gait.clip);
                ov.ApplyOverrides(list);
                overrides[(baseCtrl, gait.clip)] = ov;
            }
            a.runtimeAnimatorController = ov;
            foreach (var p in a.parameters) if (p.name == "MoveRate") hasMoveRate = true;
            if (a.transform.Find("Main_Joint") != null) { metresPerUnit = Mathf.Max(0.001f, a.transform.lossyScale.y); gaitAnimator = a; }
        }
        animParams = null;
        var steps = GetComponent<ZombieFootsteps>();
        if (steps != null) steps.stride = Mathf.Max(0.3f, gait.stepLength * metresPerUnit);
        if (PaceDriven && agent != null) agent.acceleration = 30f;          // keeps up with the animation's surges and stops
    }

    /// The cycle this zombie walks or runs with (null: the model's own clips).
    public string GaitName => gait != null ? gait.name : null;

    public static Kind KindFromName(string objectName)
    {
        string n = objectName.ToLowerInvariant();
        if (n.Contains("boss")) return Kind.Boss;
        if (n.Contains("thrower")) return Kind.Thrower;
        if (n.Contains("sprinter")) return Kind.Sprinter;
        return Kind.Walker;
    }

    public void Init(Kind k, ZombieBarrier b, Transform player, float playerWalkSpeed, float speed = 1f, float stuckAfter = 30f)
    {
        kind = k; barrier = b; target = player; playerSpeed = playerWalkSpeed; speedScale = speed; stuckSeconds = stuckAfter;
        tier = k == Kind.Walker || k == Kind.Boss ? ZombieGaitSet.Tier.Walk : ZombieGaitSet.Tier.Sprint;   // until SetTier
        state = b != null ? State.ToBarrier : State.Chasing;
        stuckSince = Time.time;
        anchor = transform.position; anchorTime = Time.time;
        if (attackDelays != null && attackDelays.Length > 0) attackDelay = attackDelays[Random.Range(0, attackDelays.Length)];
        sideAngle = Random.value * 360f;
        if (k == Kind.Boss)                          // the boss hits harder, from further away, and rips the boards off faster
        {
            attackDamage = bossDamage; attackRange = bossAttackRange; attackDelay = bossAttackDelay; attackWindUp = bossWindUp;
            tearInterval *= 0.5f; climbSeconds *= 1.4f;
        }
    }

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        anims = GetComponentsInChildren<Animator>(true);
        anim = anims.Length > 0 ? anims[0] : null;
        groundOffset = agent.baseOffset * transform.lossyScale.y;
        int clip = LayerMask.NameToLayer("PlayerClip");
        if (clip >= 0) sightMask &= ~(1 << clip);                  // the invisible player blockers don't block a zombie's view
    }

    void Start()
    {
        ApplyGait();
        agent.speed = MoveSpeed;
        agent.stoppingDistance = 0.2f;
        agent.autoBraking = false;
        agent.autoTraverseOffMeshLink = false;      // ledges are climbed by Hopping, with the animation, not slid across
        // (a zombie in one of the elevator shaft's spawn rooms stays where it is: the nearest NavMesh is another room's)
        bool shaftRoom = barrier != null && barrier.InElevator;
        if (!shaftRoom && !agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas)) agent.Warp(hit.position);
    }

    void OnApplicationQuit() { quitting = true; }

    [Tooltip("How long the dead zombie stays before it is removed (the length of the death animation).")]
    public float deathSeconds = 3f;

    /// Called when the zombie's health runs out. Plays the death animation, then removes it.
    public bool Die()
    {
        if (anim == null) return false;
        if (barrier != null) { barrier.Leave(this); barrier = null; }
        if (ZombieDirector.Instance != null) ZombieDirector.Instance.NotifyGone(this);   // points and round count now
        removedQuietly = true;                                                         // so OnDestroy doesn't pay twice
        AnimTrigger("Die");
        GameSfx.PlayAnyAt("ZombieDeath", transform.position + Vector3.up, 0.9f);
        var eyes = GetComponentInChildren<ZombieEyes>();                                  // the eyes go out
        if (eyes != null) eyes.Off();
        if (agent.enabled) agent.enabled = false;
        foreach (var c in GetComponentsInChildren<Collider>()) c.enabled = false;
        enabled = false;
        Destroy(gameObject, deathSeconds);
        return true;
    }

    void OnDestroy()
    {
        if (barrier != null) barrier.Leave(this);
        if (!quitting && gameObject.scene.isLoaded && ZombieDirector.Instance != null) ZombieDirector.Instance.NotifyGone(this);
    }

    void Update()
    {
        engaged = false; freeSpeed = 0f;
        switch (state)
        {
            case State.ToBarrier: ToBarrier(); break;
            case State.Tearing: Tearing(); break;
            case State.Climbing: Climbing(); break;
            case State.Hopping: Hopping(); break;
            default:
                if (carStep == CarStep.None && agent.enabled && agent.isOnOffMeshLink) StartHop();
                else Chasing();
                break;
        }
        WatchForStuck();
        if (kind == Kind.Boss && agent.enabled && agent.velocity.sqrMagnitude > 0.2f && Time.time >= nextStep)
        {
            nextStep = Time.time + 0.85f;                 // a heavy footfall you can hear coming
            BossAudio.PlayStep(Feet);
        }
        bool paced = PaceDriven;
        if (paced)
        {
            // where the walk cycle is now sets how fast the body moves at this moment
            pace = 1f;
            if (gaitAnimator != null)
            {
                var clips = gaitAnimator.GetCurrentAnimatorClipInfo(0);
                if (clips.Length > 0 && clips[0].clip == gait.clip)
                    pace = Mathf.Max(0.02f, gait.PaceAt(gaitAnimator.GetCurrentAnimatorStateInfo(0).normalizedTime));
            }
            if (agent.enabled && !agent.isStopped) agent.speed = MoveSpeed;
        }
        // a paced zombie that is on its way keeps walking through its pauses (the Animator would drop to Idle at 0 speed)
        bool onTheWay = agent.enabled && !agent.isStopped && !agent.pathPending && agent.hasPath && agent.remainingDistance > agent.stoppingDistance + 0.1f;
        if (anim != null)
            foreach (var a in anims)
            {
                if (a == null) continue;
                float sp = agent.enabled ? agent.velocity.magnitude : freeSpeed;
                if (paced && onTheWay) sp = Mathf.Max(sp, 0.3f);
                a.SetFloat("Speed", sp);
                if (hasMoveRate && gait != null)
                    a.SetFloat("MoveRate", paced ? speedScale
                                         : sp > 0.2f ? Mathf.Clamp(sp / (gait.groundSpeed * metresPerUnit), 0.5f, 2.2f) : 1f);
                a.SetBool("Tearing", state == State.Tearing);
                a.SetBool("Climbing", state == State.Climbing || state == State.Hopping);
            }
    }

    // Standing still is fine at the boards, while climbing and while attacking. Anywhere else, 30 seconds
    // on the same spot means it is wedged, and the director spawns it again.
    void WatchForStuck()
    {
        bool busy = engaged || state == State.Tearing || state == State.Climbing || state == State.Hopping;
        if (busy || (transform.position - anchor).sqrMagnitude > 0.75f * 0.75f)
        {
            anchor = transform.position; anchorTime = Time.time;
            return;
        }
        if (stuckSeconds > 0f && Time.time - anchorTime >= stuckSeconds && ZombieDirector.Instance != null)
        {
            anchorTime = Time.time;
            ZombieDirector.Instance.Respawn(this);
        }
    }

    // ------------------------------------------------------------------ 1. walk to the barrier
    void ToBarrier()
    {
        if (barrier == null) { state = State.Chasing; return; }
        if (!hasSlot && Time.time >= nextRepath) hasSlot = barrier.TryStartAttack(this, out standAt);
        Vector3 goal = hasSlot ? standAt : barrier.ZombieSidePoint - barrier.Through * 1.6f;     // no room at the boards: wait behind
        MoveTo(goal);
        Vector3 d = goal - transform.position; d.y = 0f;
        bool there = d.magnitude < 0.6f
            || (agent.enabled && agent.isOnNavMesh && !agent.pathPending && agent.hasPath && agent.remainingDistance < 0.35f && d.magnitude < 2.2f);
        if (hasSlot && there)
        {
            Stop();
            state = State.Tearing; nextTear = Time.time + Mathf.Max(tearLead + 0.1f, tearInterval * Random.Range(0.5f, 1f)); lastProgress = Time.time; tearCued = false;
            return;
        }
        // Safety net: if something in the spawn room blocks the way for a long time, step straight to the boards.
        if (hasSlot && Time.time - stuckSince > 25f)
        {
            Teleport(standAt);
            stuckSince = Time.time;
        }
    }

    // ------------------------------------------------------------------ 2. pull the boards off
    void Tearing()
    {
        if (barrier == null) { state = State.Chasing; return; }
        Face(barrier.PlayerSidePoint);
        // start the pull early, so the wrench in the animation lands as the board comes off
        if (!tearCued && Time.time >= nextTear - tearLead && barrier.BoardsUp > 0) { tearCued = true; AnimTrigger("Tear"); }
        if (Time.time < nextTear) return;
        nextTear = Time.time + tearInterval; tearCued = false;
        if (barrier.TearBoard()) { lastProgress = Time.time; return; }
        // boards are off but the doorway never frees up: don't wait here forever
        if (stuckSeconds > 0f && Time.time - lastProgress >= stuckSeconds && ZombieDirector.Instance != null) { ZombieDirector.Instance.Respawn(this); return; }
        if (barrier.TryStartClimb(this))
        {
            agent.enabled = false;
            climbFrom = transform.position;
            Vector3 land = barrier.PlayerSidePoint + barrier.Through * 0.5f;
            var lift = ElevatorController.Instance;
            if (barrier.InElevator) { if (lift != null) land.y = lift.FloorY; }          // into the elevator car, which has no NavMesh
            else if (NavMesh.SamplePosition(land, out var hit, 2f, NavMesh.AllAreas)) land = hit.position;
            climbTo = land + Vector3.up * groundOffset;
            climbT = 0f; state = State.Climbing;
        }
    }

    // ------------------------------------------------------------------ 3. climb through
    void Climbing()
    {
        climbT += Time.deltaTime / Mathf.Max(0.2f, climbSeconds);
        float t = Mathf.Clamp01(climbT);
        // The body only has to rise far enough for the tucked legs to clear the broken door, not the door's whole height.
        float sill = barrier != null ? barrier.sillHeight : 1.4f;
        float share = ZombieDirector.Instance != null ? ZombieDirector.Instance.climbHeight : 0.5f;
        Vector3 p = Vector3.Lerp(climbFrom, climbTo, Mathf.SmoothStep(0f, 1f, t));
        p.y += Mathf.Sin(t * Mathf.PI) * sill * share;         // up and over the broken door
        transform.position = p;
        Face(climbTo);
        if (t < 1f) return;
        if (barrier != null && barrier.InElevator)
        {
            // climbed into the elevator car: carry on as a zombie that walked in through the door (no NavMesh in there)
            var lift = ElevatorController.Instance;
            barrier.Leave(this);
            if (lift != null && !lift.IsMoving && lift.ContainsPoint(Feet + Vector3.up * 0.9f))
            {
                carStep = CarStep.Free; state = State.Chasing; nextRepath = 0f;
                return;
            }
            // the car left while it was climbing: it comes back somewhere else
            if (ZombieDirector.Instance != null) ZombieDirector.Instance.Respawn(this); else Destroy(gameObject);
            return;
        }
        agent.enabled = true;
        if (NavMesh.SamplePosition(climbTo, out var hit, 2f, NavMesh.AllAreas)) agent.Warp(hit.position);
        if (barrier != null) barrier.Leave(this);
        state = State.Chasing; nextRepath = 0f;
    }

    // ------------------------------------------------------------------ over a ledge (the Showroom stage)
    // The NavMesh agent has reached a link between the floor and the stage top. It waits there while this moves the body:
    // up first and then forward when climbing, forward and then down when dropping, with a small arc either way.
    Vector3 hopFrom, hopTo; float hopT, hopSeconds, hopArc;
    void StartHop()
    {
        var link = agent.currentOffMeshLinkData;
        hopFrom = transform.position;
        hopTo = link.endPos + Vector3.up * groundOffset;
        float rise = hopTo.y - hopFrom.y;
        hopSeconds = (rise > 0.2f ? 0.95f : 0.6f) * (kind == Kind.Boss ? 1.3f : kind == Kind.Walker ? 1.15f : 1f);
        hopArc = rise > 0.2f ? 0.3f : 0.2f;
        hopT = 0f;
        agent.updatePosition = false; agent.updateRotation = false;
        state = State.Hopping;
    }

    void Hopping()
    {
        hopT += Time.deltaTime / Mathf.Max(0.2f, hopSeconds);
        float t = Mathf.Clamp01(hopT);
        bool up = hopTo.y > hopFrom.y;
        // going up the body rises early and moves forward late; coming down it is the other way round
        float across = up ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 1f, t)) : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.75f, t));
        float rise = up ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0f, 0.7f, t)) : Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 1f, t));
        Vector3 p = Vector3.Lerp(hopFrom, hopTo, across);
        p.y = Mathf.Lerp(hopFrom.y, hopTo.y, rise) + Mathf.Sin(t * Mathf.PI) * hopArc;
        transform.position = p;
        Face(new Vector3(hopTo.x, transform.position.y, hopTo.z));
        if (t < 1f) return;
        if (agent.enabled)
        {
            if (agent.isOnOffMeshLink) agent.CompleteOffMeshLink();
            agent.updatePosition = true; agent.updateRotation = true;
            if (agent.isOnNavMesh && (agent.nextPosition - (hopTo - Vector3.up * groundOffset)).sqrMagnitude > 0.5f * 0.5f) agent.Warp(hopTo - Vector3.up * groundOffset);
        }
        state = State.Chasing; nextRepath = 0f;
    }

    // ------------------------------------------------------------------ 4. hunt the player
    void Chasing()
    {
        if (target == null) return;
        var lift = ElevatorController.Instance;
        bool riding = lift != null && lift.ContainsPoint(target.position + Vector3.up * 0.9f);     // the player is in the elevator car
        if (carStep != CarStep.None && !StayInCar(lift, riding)) return;
        // the player is down with a self-revive (or has just got up): leave them alone and move off
        var hp = PlayerHealth.Instance;
        if (hp != null && hp.ZombiesBackOff) { BackOff(hp.zombieBackOff); wasInReach = false; return; }
        if (kind == Kind.Thrower)
        {
            float dist = Vector3.Distance(transform.position, target.position);
            if (dist <= throwRange && CanSee(target))
            {
                Stop(); Face(target.position); engaged = true;
                if (Time.time >= nextThrow) { AnimTrigger("Throw"); Throw(playerSpeed * 2f); nextThrow = Time.time + throwCooldown; }
                return;
            }
        }

        // close enough to hit
        Vector3 d = target.position - transform.position;
        float climb = target.position.y - (transform.position.y - groundOffset);       // the player's feet against this zombie's feet
        d.y = 0f;
        bool inReach = d.magnitude <= attackRange && Mathf.Abs(climb) < 1.5f && CanSee(target);     // not through a wall
        if (inReach)
        {
            Stop(); Face(target.position); engaged = true;
            if (!wasInReach) nextAttack = Mathf.Max(nextAttack, Time.time + attackWindUp);
            wasInReach = true;
            var player = PlayerHealth.Instance;
            if (Time.time >= nextAttack && player != null && player.CanBeHit)
            {
                player.TakeDamage(attackDamage);
                AnimTrigger("Attack");
                nextAttack = Time.time + attackDelay;
            }
            return;
        }
        wasInReach = false;
        if (carStep != CarStep.None) { MoveInCar(lift, riding); return; }
        if (riding && WalkToCar(lift)) return;
        MoveTo(target.position);
    }

    // ------------------------------------------------------------------ backing off a downed player
    // Walks away from the player until it is `keep` metres off, then stands and watches. Straight away if there is
    // floor that way, otherwise off to a side; a zombie with nowhere to go (a corner, the elevator car) just stops.
    static readonly float[] backOffAngles = { 0f, 50f, -50f, 100f, -100f };
    void BackOff(float keep)
    {
        engaged = true;                                             // standing still here isn't being stuck
        if (carStep != CarStep.None || !agent.enabled || !agent.isOnNavMesh) { Stop(); return; }
        Vector3 away = transform.position - target.position; away.y = 0f;
        float dist = away.magnitude;
        if (dist >= keep) { Stop(); Face(target.position); return; }
        if (Time.time < nextRepath) return;                         // already walking to the last spot picked
        nextRepath = Time.time + 0.3f;
        away = dist > 0.05f ? away / dist : Quaternion.Euler(0f, sideAngle, 0f) * Vector3.forward;
        float best = dist; Vector3 goal = transform.position;
        foreach (float angle in backOffAngles)
        {
            Vector3 p = transform.position + Quaternion.Euler(0f, angle, 0f) * away * 5f;
            if (!NavMesh.SamplePosition(p, out var hit, 2.5f, NavMesh.AllAreas)) continue;
            Vector3 d = hit.position - target.position; d.y = 0f;
            if (d.magnitude <= best) continue;
            best = d.magnitude; goal = hit.position;
            if (best >= dist + 2.5f) break;                         // good enough: take it rather than look for better
        }
        if (best < dist + 0.5f) { Stop(); Face(target.position); return; }      // cornered
        agent.isStopped = false; agent.speed = MoveSpeed;
        agent.SetDestination(goal);
    }

    // ------------------------------------------------------------------ the elevator
    // The player is in the car and this zombie is still on the NavMesh: go to the doorway, then step in.
    // False = the elevator has no doorway set up, so chase the old way.
    bool WalkToCar(ElevatorController lift)
    {
        if (!lift.DoorPoints(lift.HeadingTop, out var outside, out _)) return false;
        Vector3 d = outside - transform.position; d.y = 0f;
        bool atDoor = d.magnitude < 1.2f && Mathf.Abs(outside.y - Feet.y) < 1.2f;
        if (!atDoor) { MoveTo(outside); return true; }
        if (lift.IsBusy) { Stop(); Face(target.position); engaged = true; return true; }      // the doors are shut: wait for them
        agent.enabled = false;                                                               // from here on it walks by itself
        carStep = CarStep.In;
        return true;
    }

    // Every frame a zombie is in the car: keep it standing on the car's floor (so it rides up and down with it).
    // False = it was handed back to the director.
    bool StayInCar(ElevatorController lift, bool riding)
    {
        if (lift == null) { LeaveCar(transform.position); return true; }
        if (lift.IsMoving && !(riding && lift.ContainsPoint(Feet + Vector3.up * 0.9f)))
        {
            // the car left without the player, or this one was still in the doorway: it comes back from a barrier near the player
            if (ZombieDirector.Instance != null) ZombieDirector.Instance.Respawn(this);
            else Destroy(gameObject);
            return false;
        }
        Vector3 p = transform.position; p.y = lift.FloorY + groundOffset;
        transform.position = p;
        return true;
    }

    void MoveInCar(ElevatorController lift, bool riding)
    {
        if (!lift.DoorPoints(lift.HeadingTop, out var outside, out var inside)) { LeaveCar(transform.position); return; }
        bool inCar = lift.ContainsPoint(Feet + Vector3.up * 0.9f);
        switch (carStep)
        {
            case CarStep.In:                                        // through the doorway
                if (inCar) carStep = CarStep.Free;
                else if (!riding) carStep = CarStep.Out;
                else if (Walk(inside, 0f, null) < 0.3f) carStep = CarStep.Free;
                break;
            case CarStep.Free:                                      // in the car with the player
                if (!riding) carStep = CarStep.ToDoor;
                else Walk(target.position, 0.9f, lift);
                break;
            case CarStep.ToDoor:                                    // the player got out: back to the doorway...
                if (riding) carStep = CarStep.Free;
                else if (lift.IsBusy) engaged = true;               // the doors are shut: wait
                else if (Walk(inside, 0f, null) < 0.3f) carStep = CarStep.Out;
                break;
            case CarStep.Out:                                       // ...and out onto the landing, back on the NavMesh
                if (riding) carStep = CarStep.In;
                else if (lift.IsBusy) engaged = true;
                else if (Walk(outside, 0f, null) < 0.3f) LeaveCar(outside);
                break;
        }
    }

    void LeaveCar(Vector3 at)
    {
        carStep = CarStep.None; freeSpeed = 0f;
        agent.enabled = true;
        if (NavMesh.SamplePosition(at, out var hit, 2.5f, NavMesh.AllAreas)) agent.Warp(hit.position);
        nextRepath = 0f;
    }

    // Walks straight at a point without the NavMesh, keeping a little apart from the other zombies doing the same.
    // Returns how far away the point still is. stopAt = don't come closer than this; keepIn = stay inside the car's walls.
    float Walk(Vector3 goal, float stopAt, ElevatorController keepIn)
    {
        Vector3 p = transform.position;
        Vector3 to = new Vector3(goal.x - p.x, 0f, goal.z - p.z);
        float dist = to.magnitude;
        Vector3 step = dist > stopAt + 0.001f ? to / dist * Mathf.Min(dist - stopAt, MoveSpeed * Time.deltaTime) : Vector3.zero;

        Vector3 push = Vector3.zero;
        var director = ZombieDirector.Instance;
        if (director != null)
            foreach (var other in director.Zombies)
            {
                if (other == null || other == this || !other.InElevator) continue;
                Vector3 away = p - other.transform.position; away.y = 0f;
                float gap = away.magnitude;
                if (gap >= 0.9f) continue;
                if (gap < 0.01f) away = Quaternion.Euler(0f, sideAngle, 0f) * Vector3.forward;      // on the same spot: pick a side
                push += away.normalized * (0.9f - gap);
            }
        p += step + push * (3f * Time.deltaTime);
        if (keepIn != null) p = keepIn.ClampToCar(p, 0.35f);
        freeSpeed = Time.deltaTime > 0f ? step.magnitude / Time.deltaTime : 0f;
        transform.position = p;
        Face(goal);
        return dist;
    }

    void AnimTrigger(string trigger)
    {
        if (anims == null) return;
        if (animParams == null)                                    // the triggers this model's Animator actually has
        {
            animParams = new System.Collections.Generic.HashSet<string>();
            foreach (var a in anims)
                if (a != null && a.runtimeAnimatorController != null)
                    foreach (var p in a.parameters) animParams.Add(p.name);
        }
        if (!animParams.Contains(trigger)) return;
        foreach (var a in anims) if (a != null) a.SetTrigger(trigger);
    }
    System.Collections.Generic.HashSet<string> animParams;

    bool CanSee(Transform t)
    {
        Vector3 a = transform.position + Vector3.up * 0.5f, b = t.position + Vector3.up * 0.9f;
        if (!Physics.Linecast(a, b, out var hit, sightMask, QueryTriggerInteraction.Ignore)) return true;
        return hit.transform == t || hit.transform.IsChildOf(t) || hit.transform.IsChildOf(transform);
    }

    // Same projectile as the team's thrower: a small green ball, twice the player's speed.
    void Throw(float speed)
    {
        Vector3 from = transform.position + Vector3.up * (1.5f - groundOffset) + transform.forward * 0.9f;
        var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "Zombie Projectile";
        ball.transform.position = from; ball.transform.localScale = Vector3.one * 0.35f;
        ball.GetComponent<Collider>().isTrigger = true;
        ball.GetComponent<Renderer>().material.color = new Color(0.25f, 0.85f, 0.25f);
        var rb = ball.AddComponent<Rigidbody>();
        rb.useGravity = false; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = (target.position + Vector3.up * 0.9f - from).normalized * speed;
        int layer = LayerMask.NameToLayer("Projectile");               // passes the invisible player blockers, like the cards
        if (layer >= 0) ball.layer = layer;
        var b = ball.AddComponent<ZombieBallStandIn>();
        b.owner = transform; b.damage = ballDamage;
    }

    // ------------------------------------------------------------------ moving
    void MoveTo(Vector3 goal)
    {
        if (agent.enabled && agent.isOnNavMesh)
        {
            agent.isStopped = false; agent.speed = MoveSpeed;
            if (Time.time >= nextRepath) { agent.SetDestination(goal); nextRepath = Time.time + 0.25f; }
            return;
        }
        // not on the NavMesh (it wasn't baked in here): walk in a straight line
        if (Time.time >= nextRepath) nextRepath = Time.time + 0.25f;
        Vector3 flat = new Vector3(goal.x, transform.position.y, goal.z);
        transform.position = Vector3.MoveTowards(transform.position, flat, MoveSpeed * Time.deltaTime);
        Face(goal);
    }

    void Stop()
    {
        if (agent.enabled && agent.isOnNavMesh) { agent.isStopped = true; agent.velocity = Vector3.zero; }
    }

    void Teleport(Vector3 floorPoint)
    {
        if (agent.enabled && NavMesh.SamplePosition(floorPoint, out var hit, 2f, NavMesh.AllAreas)) agent.Warp(hit.position);
        else transform.position = floorPoint + Vector3.up * groundOffset;
    }

    void Face(Vector3 point)
    {
        Vector3 d = point - transform.position; d.y = 0f;
        if (d.sqrMagnitude < 1e-4f) return;
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(d.normalized), Time.deltaTime * 8f);
    }
}
