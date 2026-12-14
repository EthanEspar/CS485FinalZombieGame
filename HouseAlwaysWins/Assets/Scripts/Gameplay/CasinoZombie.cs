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
    public float[] tierShares = { 0.5f, 0.68f, 0.8f, 1f, 0.34f };      // Walk, Run, Sprint, SuperSprint, Jog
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
    [Tooltip("How long before a board comes off the pulling animation starts (the wrench is about 0.45 s into Tear_Dealer_Pull).")]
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
    [Tooltip("Models with the dealer's one-arm attacks: how close (centre to centre) it walks up before it swings. The player only " +
             "takes damage if the swinging hand actually touches them, so this has to be inside the arm's reach.")]
    public float swingRange = 1.0f;
    [Tooltip("Dealer attacks: how near (metres) the swinging hand has to come to the player's body to count as a hit.")]
    public float handReach = 0.14f;
    [Tooltip("Dealer attacks: a short random pause after a swing before the next one (seconds, min and max).")]
    public Vector2 swingRecover = new Vector2(0.15f, 0.55f);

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
    float OwnSpeed
    {
        get
        {
            if (kind == Kind.Boss) return playerSpeed * bossSpeedShare * speedScale;
            int i0 = Mathf.Clamp(Mathf.FloorToInt(moveBlend), 0, 2), i1 = Mathf.Min(2, i0 + 1); float f = Mathf.Clamp01(moveBlend - i0);
            return Mathf.Lerp(SlotSpeed(i0), SlotSpeed(i1), f) * moveSpeedMultiplier;
        }
    }
    [Tooltip("Slowest a zombie moves (m/s) inside its spawn room on the way to the boards. Nobody sees it in there; a very slow walk used to run out of time on the way and jump to the boards.")]
    public float spawnRoomSpeed = 2.1f;
    float MoveSpeed => (state == State.ToBarrier && barrier != null ? Mathf.Max(OwnSpeed, spawnRoomSpeed) : OwnSpeed) * approachSlow;

    // A hand-made animation sets the zombie's speed itself: it moves exactly as fast as the animation's feet carry it,
    // slowing down, speeding up and pausing with it (the Pit Boss keeps its own steady speed).
    bool PaceDriven => gait != null && gait.handMade && kind != Kind.Boss;
    float pace = 1f, cycleTime; Animator gaitAnimator;

    // ------------------------------------------------------------------ movement states (ZombieMovementAI, Black Ops 1 style)
    public enum MoveState { Walking, Jogging, Sprinting }
    [Tooltip("Walking, jogging or sprinting. Set when it spawns (ZombieMovementAI); changes blend over a moment.")]
    public MoveState moveState = MoveState.Walking;
    /// The movement value it was given at spawn (round x 8 plus its own roll); -1 under the earlier rules.
    public float movementValue = -1f;
    /// True once a distant-walker conversion has sped it up (it is never converted twice).
    public bool Converted { get; private set; }
    // per slot (0 walk, 1 jog, 2 sprint): the animation this zombie uses for that state, picked once at spawn
    readonly ZombieGaitSet.Gait[] slotGait = new ZombieGaitSet.Gait[3];
    float moveBlend, moveSpeedMultiplier = 1f, lastStateChange = -99f;
    bool gaitApplied; MoveState stateBeforeLast; bool isLast;

    static ZombieGaitSet.Tier SlotTier(int s, ZombieGaitSet.Tier legacy)
    {
        if (s == 0) return ZombieGaitSet.Tier.Walk;
        if (s == 1) return ZombieGaitSet.Tier.Jog;
        return legacy == ZombieGaitSet.Tier.Sprint || legacy == ZombieGaitSet.Tier.SuperSprint ? legacy : ZombieGaitSet.Tier.Run;
    }

    // How fast slot s moves this moment. A hand-made animation moves exactly as its feet do (pace through the cycle);
    // otherwise the speed set for the state (or, under the earlier rules, the old share of the player's speed).
    float SlotSpeed(int s)
    {
        var g = slotGait[s];
        if (g != null && g.handMade) return g.groundSpeed * metresPerUnit * g.PaceAt(cycleTime) * speedScale * SlotRate(s);
        return ConfiguredSpeed(s) * speedScale;
    }
    float ConfiguredSpeed(int s)
    {
        if (ZombieMovementAI.Active) return ZombieMovementAI.Instance.SpeedOf((MoveState)s);
        if (s == 0) return playerSpeed * (tierShares != null && tierShares.Length > 0 ? tierShares[0] : 0.5f);
        if (s == 1) return playerSpeed * (tierShares != null && tierShares.Length > 4 ? tierShares[4] : 0.34f);
        return playerSpeed * TierShare;
    }
    // Playback speed of a hand-made animation: 1 = its own pace; with speedFromAnimation off, scaled to the state's speed.
    float SlotRate(int s)
    {
        var g = slotGait[s]; var ai = ZombieMovementAI.Active ? ZombieMovementAI.Instance : null;
        if (g == null || !g.handMade || ai == null || ai.speedFromAnimation) return 1f;
        float natural = g.groundSpeed * metresPerUnit;
        return natural > 0.01f ? Mathf.Clamp(ConfiguredSpeed(s) / natural, 0.4f, 3f) : 1f;
    }
    // The Animator's MoveRate for slot s at movement speed sp.
    float SlotPlayback(int s, float sp)
    {
        var g = slotGait[s];
        if (g == null) return 1f;
        if (g.handMade) return speedScale * SlotRate(s) * moveSpeedMultiplier;
        return sp > 0.2f ? Mathf.Clamp(sp / (g.groundSpeed * metresPerUnit), 0.5f, 2.2f) : 1f;
    }

    /// Sets the movement state. instant: no blend (at spawn). Returns false if it changed state too recently.
    public bool SetMoveState(MoveState s, bool instant = false, bool force = false)
    {
        var ai = ZombieMovementAI.Instance;
        if (!instant && !force && ai != null && Time.time - lastStateChange < ai.stateChangeCooldown) return false;
        moveState = s; lastStateChange = Time.time;
        if (instant || !gaitApplied) moveBlend = (float)s;
        gait = slotGait[(int)s] ?? gait;
        var steps = GetComponent<ZombieFootsteps>();
        if (steps != null && gait != null) steps.stride = Mathf.Max(0.3f, gait.stepLength * metresPerUnit);
        return true;
    }

    /// Distant-walker conversion (ZombieMovementAI): speeds it up once.
    public bool ConvertToRunner(MoveState to)
    {
        if (Converted || kind == Kind.Boss || to <= moveState) return false;
        if (!SetMoveState(to)) return false;
        Converted = true; return true;
    }

    /// The last zombie of the round: walks for a while, then turns aggressive (ZombieMovementAI).
    public void BeginLastZombie(float calmSpeed)
    {
        if (isLast) return;
        isLast = true; stateBeforeLast = moveState;
        SetMoveState(MoveState.Walking, false, true); moveSpeedMultiplier = calmSpeed;
    }
    public void LastZombieAggressive(float speed)
    {
        if (!isLast) return;
        SetMoveState(MoveState.Sprinting, false, true); moveSpeedMultiplier = speed;
    }
    public void EndLastZombie()
    {
        if (!isLast) return;
        isLast = false; moveSpeedMultiplier = 1f;
        SetMoveState(stateBeforeLast, false, true);
    }
    public bool IsLastZombie => isLast;

    /// Sets the speed tier (call right after Init). Walkers walk or jog; the Pit Boss walks.
    public void SetTier(ZombieGaitSet.Tier t)
    {
        tier = kind == Kind.Boss || (kind == Kind.Walker && t != ZombieGaitSet.Tier.Jog) ? ZombieGaitSet.Tier.Walk : t;
        if (agent != null && agent.enabled) agent.speed = MoveSpeed;
    }

    // ------------------------------------------------------------------ movement cycle
    // Each zombie plays one of the 74 generated cycles (ZombieGaitSet) for its tier, arms down or up at random, in place
    // of the model's Walk1 and Run clips, at the rate that keeps its feet planted at its real speed.
    ZombieGaitSet.Gait gait; float metresPerUnit = 0.116f; bool hasMoveRate;
    static readonly System.Collections.Generic.Dictionary<(RuntimeAnimatorController, AnimationClip, AnimationClip, AnimationClip), AnimatorOverrideController> overrides =
        new System.Collections.Generic.Dictionary<(RuntimeAnimatorController, AnimationClip, AnimationClip, AnimationClip), AnimatorOverrideController>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetGaitCache() { overrides.Clear(); }

    // One animation per movement slot, picked once (the same arm style for all three). The Animator's Walk1 and Run states
    // play a blend of the three slots (MoveState 0 walk .. 2 sprint), so a change of state is a smooth crossfade.
    // A slot with no animation of its own uses the model's original walk or run clip.
    void ApplyGait()
    {
        var set = ZombieGaitSet.Get();
        if (set == null || anims == null || anims.Length == 0) return;
        bool armsUp = Random.value < 0.5f;
        var clips = new AnimationClip[3];
        for (int s = 0; s < 3; s++)
        {
            slotGait[s] = set.Pick(SlotTier(s, tier), armsUp);
            clips[s] = slotGait[s] != null ? slotGait[s].clip : (s == 0 ? set.fallbackWalk : set.fallbackRun);
        }
        if (kind == Kind.Boss) { slotGait[1] = slotGait[2] = slotGait[0]; clips[1] = clips[2] = clips[0]; }
        gait = slotGait[(int)moveState] ?? slotGait[0];
        gaitApplied = true;
        foreach (var a in anims)
        {
            if (a == null || a.runtimeAnimatorController == null) continue;
            var baseCtrl = a.runtimeAnimatorController is AnimatorOverrideController o0 ? o0.runtimeAnimatorController : a.runtimeAnimatorController;
            var key = (baseCtrl, clips[0], clips[1], clips[2]);
            if (!overrides.TryGetValue(key, out var ov) || ov == null)
            {
                ov = new AnimatorOverrideController(baseCtrl) { name = baseCtrl.name + " (" + (gait != null ? gait.name : "own clips") + ")" };
                var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>>();
                ov.GetOverrides(list);
                AnimationClip current = clips[(int)moveState] != null ? clips[(int)moveState] : clips[0];
                for (int i = 0; i < list.Count; i++)
                {
                    var k = list[i].Key; if (k == null) continue;
                    AnimationClip to = null;
                    if (k.name == "MoveSlot_Walk") to = clips[0]; else if (k.name == "MoveSlot_Jog") to = clips[1]; else if (k.name == "MoveSlot_Sprint") to = clips[2];
                    else if (k.name == "Walk1" || k.name == "Run") to = current;           // a controller without the slots (older setup)
                    if (to != null) list[i] = new System.Collections.Generic.KeyValuePair<AnimationClip, AnimationClip>(k, to);
                }
                ov.ApplyOverrides(list);
                overrides[key] = ov;
            }
            a.runtimeAnimatorController = ov;
            foreach (var p in a.parameters) if (p.name == "MoveRate") hasMoveRate = true;
            if (a.transform.Find("Main_Joint") != null) { metresPerUnit = Mathf.Max(0.001f, a.transform.lossyScale.y); gaitAnimator = a; }
        }
        animParams = null;
        moveBlend = (float)moveState;
        var steps = GetComponent<ZombieFootsteps>();
        if (steps != null && gait != null) steps.stride = Mathf.Max(0.3f, gait.stepLength * metresPerUnit);
        if (agent != null) agent.acceleration = 30f;          // keeps up with the animations' surges and stops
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
        ClearAnimRequests();                                                           // nothing queued may pull it out of the death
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

    // (2026-12-13) A thrower re-triggers its throw while the looping throw is still playing, so a "Throw" request sat
    // queued; after the death started, the Animator's Any State took it and went back to the throw until the body was
    // removed. Same risk for a zombie killed while climbing (the Climbing bool). Before the death, drop every queued
    // trigger and set the bools that Any State listens to back to false.
    void ClearAnimRequests()
    {
        braking = false; moveSwing = false; approachSlow = 1f;
        if (anims == null) return;
        foreach (var a in anims)
        {
            if (a == null || a.runtimeAnimatorController == null) continue;
            int up = a.GetLayerIndex("UpperAttack"); if (up > 0) a.SetLayerWeight(up, 0f);     // no swing over the death
            foreach (var p in a.parameters)
            {
                if (p.type == AnimatorControllerParameterType.Trigger) a.ResetTrigger(p.nameHash);
                else if (p.type == AnimatorControllerParameterType.Bool) a.SetBool(p.nameHash, false);
                else if (p.type == AnimatorControllerParameterType.Float && p.name == "Speed") a.SetFloat(p.nameHash, 0f);
            }
        }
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
        // blend towards the movement state (ZombieMovementAI.transitionSeconds)
        float target = (float)moveState;
        if (moveBlend != target)
        {
            float secs = ZombieMovementAI.Instance != null ? Mathf.Max(0.05f, ZombieMovementAI.Instance.transitionSeconds) : 0.6f;
            moveBlend = Mathf.MoveTowards(moveBlend, target, Time.deltaTime / secs);      // one state further per transitionSeconds
        }
        bool paced = PaceDriven;
        // where the cycle is now sets how fast the body moves at this moment (the blend's slots run in step)
        prevCycleTime = cycleTime; cycleTime = 0f;
        if (gaitAnimator != null)
        {
            var st = gaitAnimator.GetCurrentAnimatorStateInfo(0);
            if (st.IsName("Walk1") || st.IsName("Run")) cycleTime = st.normalizedTime;
        }
        pace = paced && gait != null ? Mathf.Max(0.02f, gait.PaceAt(cycleTime)) : 1f;
        if (agent.enabled && !agent.isStopped) agent.speed = MoveSpeed;
        // a paced zombie that is on its way keeps walking through its pauses (the Animator would drop to Idle at 0 speed)
        bool onTheWay = agent.enabled && !agent.isStopped && !agent.pathPending && agent.hasPath && agent.remainingDistance > agent.stoppingDistance + 0.1f;
        if (anim != null)
            foreach (var a in anims)
            {
                if (a == null) continue;
                float sp = agent.enabled ? agent.velocity.magnitude : freeSpeed;
                if (paced && onTheWay) sp = Mathf.Max(sp, 0.3f);
                a.SetFloat("Speed", sp);
                if (hasMoveRate)
                {
                    int i0 = Mathf.Clamp(Mathf.FloorToInt(moveBlend), 0, 2), i1 = Mathf.Min(2, i0 + 1);
                    a.SetFloat("MoveRate", Mathf.Lerp(SlotPlayback(i0, sp), SlotPlayback(i1, sp), Mathf.Clamp01(moveBlend - i0)));
                }
                a.SetFloat("MoveState", moveBlend);
                int up = a.GetLayerIndex("UpperAttack");                   // the upper-body swing layer is only on while it swings on the move
                if (up > 0) { float w0 = a.GetLayerWeight(up), w1 = moveSwing && swinging ? 1f : 0f; a.SetLayerWeight(up, Mathf.MoveTowards(w0, w1, Time.deltaTime * (w1 > w0 ? 10f : 4f))); }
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

        if (TickBrake()) return;                                   // braking into a swing (joggers and runners)
        if (TickSwing()) return;                                   // mid-swing: finish it, the hand decides if it hits

        // close enough to hit
        Vector3 d = target.position - transform.position;
        float climb = target.position.y - (transform.position.y - groundOffset);       // the player's feet against this zombie's feet
        d.y = 0f;
        bool contact = HasContactAttacks;
        if (contact && TryApproachSwing(d.magnitude, climb)) return;      // joggers and runners: brake into the swing, or swing on the move
        bool inReach = d.magnitude <= (contact ? swingRange : attackRange) && Mathf.Abs(climb) < 1.5f && CanSee(target);     // not through a wall
        if (inReach)
        {
            Stop(); Face(target.position); engaged = true;
            if (!wasInReach) nextAttack = Mathf.Max(nextAttack, Time.time + attackWindUp);
            wasInReach = true;
            var player = PlayerHealth.Instance;
            if (Time.time >= nextAttack && player != null && player.CanBeHit)
            {
                if (contact) { PickAttack(); AnimTrigger("Attack"); StartSwing(); }          // damage comes from the hand (TickSwing)
                else
                {
                    player.TakeDamage(attackDamage);
                    AnimTrigger("Attack");
                    nextAttack = Time.time + attackDelay;
                }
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

    // ------------------------------------------------------------------ contact attacks (dealer, 2026-12-13)
    // The zombie swings when it is within swingRange. While the swing plays it stands and faces the player, and every frame
    // the swinging hand (left for a clip ending in _L, otherwise right) is tested against the player's body. Damage happens
    // once, at the moment the hand touches; a swing that touches nothing does nothing. The next swing follows the end of this
    // one after a short random pause, not a fixed timer.
    Animator attackAnimator; bool attackLooked; Transform handL, handR; CharacterController playerBody;
    bool swinging, swingHit, hadHand; float swingStart; Transform swingHand; Vector3 lastHand;

    bool HasContactAttacks
    {
        get
        {
            if (!attackLooked)
            {
                attackLooked = true;
                if (anims != null)
                    foreach (var a in anims)
                    {
                        if (a == null || a.runtimeAnimatorController == null) continue;
                        foreach (var p in a.parameters) if (p.name == "AttackIndex" && a.HasState(0, Animator.StringToHash("Attack_Dealer_0"))) attackAnimator = a;
                    }
                foreach (var t in GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "L_Middle3") handL = t; else if (t.name == "R_MiddleFinger3") handR = t;
                    else if (t.name == "L_Fingers" && handL == null) handL = t; else if (t.name == "R_Fingers" && handR == null) handR = t;
                }
            }
            return attackAnimator != null && handL != null && handR != null && kind != Kind.Boss;
        }
    }

    void StartSwing() { swinging = true; swingHit = false; swingStart = Time.time; swingHand = null; hadHand = false; var v = GetComponent<ZombieVoice>(); if (v != null) v.Shout(); }

    bool InAttackState(out float t, out string clip)
    {
        t = 0f; clip = null;
        var s = attackAnimator.GetCurrentAnimatorStateInfo(0); bool cur = false;
        for (int i = 0; i < 8 && !cur; i++) cur = s.IsName("Attack_Dealer_" + i);
        if (cur) { t = s.normalizedTime; var ci = attackAnimator.GetCurrentAnimatorClipInfo(0); if (ci.Length > 0) clip = ci[0].clip.name; return true; }
        if (attackAnimator.IsInTransition(0))
        {
            var n = attackAnimator.GetNextAnimatorStateInfo(0);
            for (int i = 0; i < 8; i++) if (n.IsName("Attack_Dealer_" + i)) { t = n.normalizedTime; var ci = attackAnimator.GetNextAnimatorClipInfo(0); if (ci.Length > 0) clip = ci[0].clip.name; return true; }
        }
        // a swing on the move plays on the upper-body layer while the legs keep going
        int L = UpperLayer;
        if (L > 0)
        {
            var u = attackAnimator.GetCurrentAnimatorStateInfo(L);
            for (int i = 0; i < 8; i++) if (u.IsName("MoveAttack_Dealer_" + i)) { t = u.normalizedTime; var ci = attackAnimator.GetCurrentAnimatorClipInfo(L); if (ci.Length > 0) clip = ci[0].clip.name; return true; }
            if (attackAnimator.IsInTransition(L))
            {
                var n = attackAnimator.GetNextAnimatorStateInfo(L);
                for (int i = 0; i < 8; i++) if (n.IsName("MoveAttack_Dealer_" + i)) { t = n.normalizedTime; var ci = attackAnimator.GetNextAnimatorClipInfo(L); if (ci.Length > 0) clip = ci[0].clip.name; return true; }
            }
        }
        return false;
    }

    // True while a swing is playing (the zombie stays put).
    bool TickSwing()
    {
        if (!swinging) return false;
        bool playing = InAttackState(out float t, out string clip);
        if (!playing && Time.time - swingStart > 0.3f || Time.time - swingStart > 2.5f)
        {
            swinging = false; nextAttack = Time.time + Random.Range(swingRecover.x, swingRecover.y);
            moveSwing = false; approachSlow = 1f;
            return false;
        }
        if (moveSwing)
        {
            // swinging on the move: keep closing in, slowing down, and stop once the hand has landed (or it is right there)
            Vector3 to = target != null ? target.position - transform.position : Vector3.zero; to.y = 0f;
            if (!swingHit && target != null && to.magnitude > moveSwingStopDistance)
            {
                approachSlow = Mathf.Clamp01(1f - (Time.time - swingStart) / moveSwingSlowSeconds) * 0.85f + 0.15f;
                MoveTo(target.position);
            }
            else { approachSlow = 1f; Stop(); }
        }
        else Stop();
        if (target != null) Face(target.position);
        if (playing && swingHand == null && clip != null) swingHand = clip.EndsWith("_L") ? handL : handR;
        // the hand's path since the last frame is tested, not just where it is now: a fast swing can pass through the body between frames
        bool touch = false;
        if (playing && swingHand != null)
        {
            Vector3 h = swingHand.position;
            if (!swingHit && t > 0.15f && t < 0.8f)
            {
                Vector3 from = hadHand ? lastHand : h;
                for (int i = 0; i <= 4 && !touch; i++) touch = TouchesPlayer(Vector3.Lerp(from, h, i / 4f));
            }
            lastHand = h; hadHand = true;
        }
        if (!swingHit && touch)
        {
            swingHit = true;
            var player = PlayerHealth.Instance;
            if (player != null && player.CanBeHit) player.TakeDamage(attackDamage);
        }
        return true;
    }

    // ------------------------------------------------------------------ attack transitions (joggers and runners, 2026-12-14)
    // A jogging or sprinting dealer doesn't stop dead in front of the player any more. On each approach it picks, at random:
    //   brake: at a footfall it plays Brake_<Jog|Run>_Dealer_<L|R> (two braking steps into the attack stance) while it slides
    //          to a stop at a steadily falling speed, then swings as usual;
    //   swing on the move: the swing plays on the upper body (Animator layer "UpperAttack") while the legs keep jogging or
    //          running; it keeps closing in, slowing, and stops once the hand has landed.
    // Walkers and the Pit Boss still walk up and swing from a stand.
    [Header("Attack transitions (joggers and runners)")]
    [Range(0f, 1f)] [Tooltip("Share of approaches that swing on the move; the rest brake first.")]
    public float swingOnTheMoveShare = 0.5f;
    [Tooltip("The brake clips' speed at their first frame, in rig units per second: x jog, y run (from dealer_anim.blend).")]
    public Vector2 brakeClipSpeed = new Vector2(14.65f, 25.71f);
    [Tooltip("Where a brake should end, as a share of swingRange from the player.")]
    public float brakeEndShare = 0.8f;
    [Tooltip("Swing on the move: about how long from the start of the swing until the hand reaches the player (s).")]
    public float moveSwingReachTime = 0.4f;
    [Tooltip("Swing on the move: it slows to a crawl over this many seconds.")]
    public float moveSwingSlowSeconds = 0.7f;
    [Tooltip("Swing on the move: it stops this close to the player (centre to centre, m).")]
    public float moveSwingStopDistance = 0.7f;

    float approachSlow = 1f, prevCycleTime, brakeStart, brakeDur, brakeV;
    bool braking, moveSwing; int approachPlan = -1, upperLayer = -2;
    static readonly float[] FootLand = { 5f / 19f, 15f / 19f };      // where the left and right foot land in every jog and run

    int UpperLayer
    {
        get
        {
            if (upperLayer == -2) upperLayer = attackAnimator != null ? attackAnimator.GetLayerIndex("UpperAttack") : -1;
            return upperLayer;
        }
    }

    // the brake clip's length (s) for this slot and lead foot; 0 if the model has none
    float BrakeClipSeconds(int idx)
    {
        if (attackAnimator == null || attackAnimator.runtimeAnimatorController == null) return 0f;
        string want = "Brake_" + (idx >= 2 ? "Run" : "Jog") + "_Dealer_" + ((idx & 1) == 1 ? "R" : "L");
        foreach (var c in attackAnimator.runtimeAnimatorController.animationClips) if (c != null && c.name == want) return c.length;
        return 0f;
    }

    static bool Crossed(float a, float b, float at)
    {
        if (b >= a) return a < at && b >= at;
        return a < at || b >= at;                                   // wrapped round the end of the cycle
    }

    void SetAnim(string param, float f, int i, bool isInt)
    {
        if (anims == null) return;
        foreach (var a in anims)
        {
            if (a == null || a.runtimeAnimatorController == null) continue;
            foreach (var p in a.parameters)
                if (p.name == param) { if (isInt) a.SetInteger(param, i); else a.SetFloat(param, f); }
        }
    }

    bool TryApproachSwing(float dist, float climb)
    {
        if (swinging || braking) return false;
        int slot = (int)moveState;
        var g = slot >= 1 ? slotGait[slot] : null;
        if (g == null || !g.handMade || Mathf.Abs(moveBlend - slot) > 0.01f || target == null) { approachPlan = -1; return false; }
        float v = agent.enabled ? agent.velocity.magnitude : 0f;
        int idxBase = slot == 2 ? 2 : 0;
        float clipLen = BrakeClipSeconds(idxBase + 1);
        float clipV = (slot == 2 ? brakeClipSpeed.y : brakeClipSpeed.x) * metresPerUnit;
        float brakeDist = clipV * clipLen * 0.5f;                      // the clip played at the matching rate always covers this
        float end = swingRange * brakeEndShare;
        if (dist > end + brakeDist + v * 0.8f + 0.5f) { approachPlan = -1; return false; }
        var player = PlayerHealth.Instance;
        if (v < 0.6f || Time.time < nextAttack || player == null || !player.CanBeHit || Mathf.Abs(climb) >= 1.5f || !CanSee(target)) return false;
        if (approachPlan < 0) approachPlan = (clipLen <= 0f || Random.value < swingOnTheMoveShare) ? 1 : 0;
        if (approachPlan == 1)
        {
            if (dist > swingRange + v * moveSwingReachTime || UpperLayer <= 0) return false;
            PickAttack(); AnimTrigger("MoveAttack"); StartSwing(); moveSwing = true; approachPlan = -1; engaged = true;
            return false;                                              // carries on moving this frame; TickSwing takes over next frame
        }
        // brake: start on a footfall, so the clip's first frame matches the legs; the one that brings it to rest nearest `end`
        float half = g.clip != null ? 0.5f * g.clip.length / Mathf.Max(0.3f, SlotPlayback(slot, v)) : 0.3f;
        bool lFoot = Crossed(prevCycleTime, Mathf.Repeat(cycleTime, 1f), FootLand[0]);
        bool rFoot = Crossed(prevCycleTime, Mathf.Repeat(cycleTime, 1f), FootLand[1]);
        float over = dist - end - brakeDist;                           // how far past the ideal start it is
        bool late = over < -0.25f * brakeDist;                         // missed it: brake now on whichever foot is down
        if (!late && (!(lFoot || rFoot) || over > v * half * 0.5f)) return false;
        bool right = rFoot || (!lFoot && Mathf.Repeat(cycleTime - FootLand[1], 1f) < Mathf.Repeat(cycleTime - FootLand[0], 1f));
        int idx = idxBase + (right ? 1 : 0);
        float rate = Mathf.Clamp(v / Mathf.Max(0.1f, clipV), 0.7f, 1.4f);
        SetAnim("BrakeIndex", 0f, idx, true); SetAnim("BrakeRate", rate, 0, false); AnimTrigger("Brake");
        braking = true; brakeStart = Time.time; brakeDur = BrakeClipSeconds(idx) / rate; approachPlan = -1; engaged = true;
        // slide so it comes to rest at `end` (it covers brakeV x brakeDur / 2); within 30% of its own speed so the feet barely slip
        brakeV = Mathf.Clamp(2f * (dist - end) / Mathf.Max(0.1f, brakeDur), 0.7f * v, 1.3f * v);
        Stop();
        return true;
    }

    bool TickBrake()
    {
        if (!braking) return false;
        engaged = true;
        float tn = (Time.time - brakeStart) / Mathf.Max(0.05f, brakeDur);
        Vector3 to = target != null ? target.position - transform.position : Vector3.zero; to.y = 0f;
        if (target != null) Face(target.position);
        float sp = brakeV * Mathf.Clamp01(1f - tn);
        if (to.magnitude > 0.55f && sp > 0f)
        {
            Vector3 step = to.normalized * sp * Time.deltaTime;          // straight at the player, even if it isn't quite facing them yet
            if (agent.enabled && agent.isOnNavMesh) agent.Move(step); else transform.position += step;
        }
        if (tn < 1f) return true;
        braking = false;
        var player = PlayerHealth.Instance;
        if (target != null && player != null && player.CanBeHit && to.magnitude <= swingRange * 1.25f && CanSee(target)) { PickAttack(); AnimTrigger("Attack"); StartSwing(); }
        else nextAttack = Time.time + 0.2f;                            // it fell short or lost the player: back to chasing
        return true;
    }

    bool TouchesPlayer(Vector3 hand)
    {
        var player = PlayerHealth.Instance; if (player == null) return false;
        if (playerBody == null) playerBody = player.GetComponent<CharacterController>();
        float r = 0.4f; Vector3 a, b;
        if (playerBody != null)
        {
            r = playerBody.radius; var c = player.transform.TransformPoint(playerBody.center); float half = Mathf.Max(0f, playerBody.height * 0.5f - r);
            a = c - Vector3.up * half; b = c + Vector3.up * half;
        }
        else { a = player.transform.position + Vector3.up * 0.4f; b = player.transform.position + Vector3.up * 1.4f; }
        Vector3 ab = b - a; float k = Mathf.Clamp01(Vector3.Dot(hand - a, ab) / Mathf.Max(1e-5f, ab.sqrMagnitude));
        return (hand - (a + ab * k)).magnitude <= r + handReach;
    }

    // A different one-arm attack each time (the Animator's AttackIndex picks Attack_Dealer_0, _1 or _2), never the same twice in a row.
    int lastAttack = -1;
    void PickAttack()
    {
        if (anims == null) return;
        foreach (var a in anims)
        {
            if (a == null || a.runtimeAnimatorController == null) continue;
            int count = 0; bool has = false;
            foreach (var p in a.parameters) if (p.name == "AttackIndex") has = true;
            if (!has) continue;
            for (int i = 0; i < 8; i++) if (a.HasState(0, Animator.StringToHash("Attack_Dealer_" + i))) count = i + 1;
            if (count == 0) continue;
            int pick = Random.Range(0, count);
            if (count > 1 && pick == lastAttack) pick = (pick + 1 + Random.Range(0, count - 1)) % count;
            lastAttack = pick; a.SetInteger("AttackIndex", pick);
        }
    }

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
