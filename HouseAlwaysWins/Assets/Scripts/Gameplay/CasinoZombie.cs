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
// Zombies from floor spawns (no barrier) go straight to Chasing.
// A zombie that hasn't moved for stuckSeconds (and isn't busy at the boards or attacking) is handed back to the
// director, which spawns it again somewhere else, so one wedged zombie can't hold up the round.
[RequireComponent(typeof(NavMeshAgent))]
public class CasinoZombie : MonoBehaviour
{
    public enum Kind { Walker, Sprinter, Thrower }
    public enum State { ToBarrier, Tearing, Climbing, Chasing }

    public Kind kind = Kind.Walker;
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

    [Header("Stuck")]
    [Tooltip("Seconds without moving before the zombie is spawned again somewhere else. 0 = never.")]
    public float stuckSeconds = 30f;

    Animator anim;
    NavMeshAgent agent;
    float groundOffset;                 // how far the pivot sits above the floor
    float nextRepath, nextTear, nextThrow, stuckSince, climbT, nextAttack, attackDelay = 1f, anchorTime, lastProgress;
    Vector3 anchor;
    bool engaged, wasInReach;
    Vector3 standAt, climbFrom, climbTo;
    bool hasSlot, quitting;
    int sightMask = ~0;

    /// Set by ZombieDirector when it removes a zombie itself, so that doesn't count as a kill.
    [HideInInspector] public bool removedQuietly;
    /// When the director first noticed this zombie had no way to reach the player (0 = it can).
    [HideInInspector] public float lostSince;
    /// Set by the zombie's health when the card that killed it hit the head.
    [HideInInspector] public bool killedByHeadshot;

    float MoveSpeed => playerSpeed * (kind == Kind.Walker ? 0.5f : 0.8f) * speedScale;

    public static Kind KindFromName(string objectName)
    {
        string n = objectName.ToLowerInvariant();
        if (n.Contains("thrower")) return Kind.Thrower;
        if (n.Contains("sprinter")) return Kind.Sprinter;
        return Kind.Walker;
    }

    public void Init(Kind k, ZombieBarrier b, Transform player, float playerWalkSpeed, float speed = 1f, float stuckAfter = 30f)
    {
        kind = k; barrier = b; target = player; playerSpeed = playerWalkSpeed; speedScale = speed; stuckSeconds = stuckAfter;
        state = b != null ? State.ToBarrier : State.Chasing;
        stuckSince = Time.time;
        anchor = transform.position; anchorTime = Time.time;
        if (attackDelays != null && attackDelays.Length > 0) attackDelay = attackDelays[Random.Range(0, attackDelays.Length)];
    }

    void Awake()
    {
        agent = GetComponent<NavMeshAgent>();
        GetComponentInChildren<Animator>(true);
        groundOffset = agent.baseOffset * transform.lossyScale.y;
        int clip = LayerMask.NameToLayer("PlayerClip");
        if (clip >= 0) sightMask &= ~(1 << clip);                  // the invisible player blockers don't block a zombie's view
    }

    void Start()
    {
        agent.speed = MoveSpeed;
        agent.stoppingDistance = 0.2f;
        agent.autoBraking = false;
        if (!agent.isOnNavMesh && NavMesh.SamplePosition(transform.position, out var hit, 3f, NavMesh.AllAreas)) agent.Warp(hit.position);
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
        anim.SetTrigger("Die");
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
        engaged = false;
        switch (state)
        {
            case State.ToBarrier: ToBarrier(); break;
            case State.Tearing: Tearing(); break;
            case State.Climbing: Climbing(); break;
            default: Chasing(); break;
        }
        WatchForStuck();
        if (anim != null)
        {
            anim.SetFloat("Speed", agent.enabled ? agent.velocity.magnitude : 0f);
            anim.SetBool("Tearing", state == State.Tearing);
            anim.SetBool("Climbing", state == State.Climbing);
        }
    }

    // Standing still is fine at the boards, while climbing and while attacking. Anywhere else, 30 seconds
    // on the same spot means it is wedged, and the director spawns it again.
    void WatchForStuck()
    {
        bool busy = engaged || state == State.Tearing || state == State.Climbing;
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
            state = State.Tearing; nextTear = Time.time + tearInterval * Random.Range(0.5f, 1f); lastProgress = Time.time;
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
        if (Time.time < nextTear) return;
        nextTear = Time.time + tearInterval;
        if (barrier.TearBoard()) { lastProgress = Time.time; return; }
        // boards are off but the doorway never frees up: don't wait here forever
        if (stuckSeconds > 0f && Time.time - lastProgress >= stuckSeconds && ZombieDirector.Instance != null) { ZombieDirector.Instance.Respawn(this); return; }
        if (barrier.TryStartClimb(this))
        {
            agent.enabled = false;
            climbFrom = transform.position;
            Vector3 land = barrier.PlayerSidePoint + barrier.Through * 0.5f;
            if (NavMesh.SamplePosition(land, out var hit, 2f, NavMesh.AllAreas)) land = hit.position;
            climbTo = land + Vector3.up * groundOffset;
            climbT = 0f; state = State.Climbing;
        }
    }

    // ------------------------------------------------------------------ 3. climb through
    void Climbing()
    {
        climbT += Time.deltaTime / Mathf.Max(0.2f, climbSeconds);
        float t = Mathf.Clamp01(climbT);
        float sill = barrier != null ? barrier.sillHeight : 1.4f;
        Vector3 p = Vector3.Lerp(climbFrom, climbTo, Mathf.SmoothStep(0f, 1f, t));
        p.y += Mathf.Sin(t * Mathf.PI) * sill;                  // up and over the broken door
        transform.position = p;
        Face(climbTo);
        if (t < 1f) return;
        agent.enabled = true;
        if (NavMesh.SamplePosition(climbTo, out var hit, 2f, NavMesh.AllAreas)) agent.Warp(hit.position);
        if (barrier != null) barrier.Leave(this);
        state = State.Chasing; nextRepath = 0f;
    }

    // ------------------------------------------------------------------ 4. hunt the player
    void Chasing()
    {
        if (target == null) return;
        if (kind == Kind.Thrower)
        {
            float dist = Vector3.Distance(transform.position, target.position);
            if (dist <= throwRange && CanSee(target))
            {
                Stop(); Face(target.position); engaged = true;
                if (Time.time >= nextThrow) { if (anim != null) anim.SetTrigger("Throw"); Throw(playerSpeed * 2f); nextThrow = Time.time + throwCooldown; }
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
                if (anim != null) anim.SetTrigger("Attack");
                nextAttack = Time.time + attackDelay;
            }
            return;
        }
        wasInReach = false;
        MoveTo(target.position);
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
