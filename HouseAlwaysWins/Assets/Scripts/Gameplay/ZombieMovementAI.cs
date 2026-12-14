using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/* Black Ops 1-style zombie movement: every movement setting in one place (2026-12-13).

   1. Movement state from the round
        movementValue = round * movementMultiplier            (8: round 1 = 8, round 5 = 40, round 9 = 72)
      Each zombie adds its own random amount once, when it spawns (variationMin..variationMax, -12..12 by default), and keeps it:
        0..walkingMax = Walking, ..joggingMax = Jogging, above = Sprinting
      So a round has mixed speeds, nobody re-rolls, and the share of faster zombies grows round by round. Round 1 is walkers
      only and nothing sprints before earliestSprintRound, so the variation never makes the opening rounds harder.
      (These thresholds follow a published Black Ops 1 mod script; they are BO1-inspired, not a copy of every retail map.)
      The movement value only picks the state. How fast each state moves is set separately below.

   2. Speeds. A hand-made animation (dealer_anim.blend) moves the zombie exactly as fast as its feet carry it, so nothing
      slides. With speedFromAnimation on, each state moves at its animations' own pace; off, the animations play faster or
      slower so they average the speed set here. A state with no hand-made animation moves at the speed set here.
      Names in Blender: Walk_ = walking, Jog_ = jogging, Run_ = sprinting.

   3. Runner conversion: every runnerConversionInterval seconds, ONE walker that is far from the player (a long walk on
      the NavMesh, so walls and closed doors count) becomes a jogger, or a sprinter once the round itself jogs. Never the
      same zombie twice, never the Pit Boss, never the last zombie.

   4. The last zombie: when only one regular zombie is left and nothing more is coming, it walks for lastZombieCalmSeconds,
      giving the player time to rebuild, buy and get ready, then turns aggressive (sprints, faster by lastZombieAggressiveSpeed).
      If more zombies turn up it goes back to how it was.

   Changes of state blend over transitionSeconds, and a zombie can't change state again for stateChangeCooldown seconds.
   Turn useRoundMovement off to go back to the earlier rules (speed by zombie type, ZombieDirector's speed tiers).

   AI was used for this part
*/
public class ZombieMovementAI : MonoBehaviour
{
    public static ZombieMovementAI Instance { get; private set; }
    /// The round rule is in use (this component exists, is on, and useRoundMovement is ticked).
    public static bool Active => Instance != null && Instance.isActiveAndEnabled && Instance.useRoundMovement;

    [Tooltip("Off: the earlier rules (walkers walk or jog, sprinters and throwers run then sprint, by ZombieDirector's speed tiers).")]
    public bool useRoundMovement = true;

    [Header("Movement value from the round")]
    public float movementMultiplier = 8f;
    [Tooltip("Movement values up to this are Walking...")]
    public float walkingMax = 40f;
    [Tooltip("...up to this Jogging, above it Sprinting.")]
    public float joggingMax = 70f;

    [Header("Each zombie's own variation (rolled once at spawn)")]
    [Tooltip("Added to the round's value once per zombie, at random between these. Black Ops 1's own script rolls 0..35, which makes rounds 3 to 5 mostly joggers; -12..12 keeps each round's average on the table and still mixes speeds.")]
    public float variationMin = -12f;
    public float variationMax = 12f;
    [Tooltip("Before this round every zombie walks, whatever its roll.")]
    public int earliestJogRound = 2;
    [Tooltip("Before this round nothing sprints.")]
    public int earliestSprintRound = 5;

    [Header("Speeds (m/s)")]
    [Tooltip("On: hand-made animations set their own speed. Off: they are sped up or slowed down to the speeds below (feet stay planted either way).")]
    public bool speedFromAnimation = true;
    public float walkingSpeed = 0.6f;
    public float joggingSpeed = 1.5f;
    public float sprintingSpeed = 3.0f;

    [Header("Transitions")]
    [Tooltip("Seconds to blend from one movement state to another.")]
    public float transitionSeconds = 0.6f;
    [Tooltip("A zombie can't change state again for this long (stops flickering between states).")]
    public float stateChangeCooldown = 4f;

    [Header("Runner conversion (distant walkers speed up)")]
    public bool runnerConversion = true;
    [Tooltip("Seconds between conversions: one zombie at most each time.")]
    public float runnerConversionInterval = 10f;
    [Tooltip("Only a walker at least this far from the player, walking distance on the NavMesh (metres).")]
    public float runnerConversionDistance = 18f;
    [Tooltip("No conversions before this round.")]
    public int runnerConversionFromRound = 2;
    [Tooltip("How many of the farthest walkers to measure each time (keeps it cheap).")]
    public int runnerConversionChecks = 6;

    [Header("Last zombie")]
    public bool lastZombieBehaviour = true;
    [Tooltip("Seconds the last zombie only walks, so the player can rebuild, buy and get ready.")]
    public float lastZombieCalmSeconds = 25f;
    [Tooltip("Its speed while calm, times its walking speed.")]
    public float lastZombieCalmSpeed = 1f;
    [Tooltip("Once aggressive it sprints, times this.")]
    public float lastZombieAggressiveSpeed = 1.15f;

    // -------------------------------------------------------------------------------------------------------------------
    public static CasinoZombie.MoveState Classify(float value, float walkMax, float jogMax)
        => value <= walkMax ? CasinoZombie.MoveState.Walking : value <= jogMax ? CasinoZombie.MoveState.Jogging : CasinoZombie.MoveState.Sprinting;

    /// The round's own state, before each zombie's variation.
    public CasinoZombie.MoveState RoundState(int round) => Classify(round * movementMultiplier, walkingMax, joggingMax);

    /// A new zombie's movement value and state for this round (rolled once).
    public CasinoZombie.MoveState RollState(int round, out float value)
    {
        value = round * movementMultiplier + Random.Range(variationMin, variationMax);
        var s = Classify(value, walkingMax, joggingMax);
        if (round < earliestJogRound) s = CasinoZombie.MoveState.Walking;
        if (round < earliestSprintRound && s == CasinoZombie.MoveState.Sprinting) s = CasinoZombie.MoveState.Jogging;
        return s;
    }

    public float SpeedOf(CasinoZombie.MoveState s) => s == CasinoZombie.MoveState.Walking ? walkingSpeed : s == CasinoZombie.MoveState.Jogging ? joggingSpeed : sprintingSpeed;

    // -------------------------------------------------------------------------------------------------------------------
    CasinoZombie last; float lastSince; bool lastAggressive;
    float nextConversion;
    NavMeshPath path;                                   // made in OnEnable: Unity won't build one in a field initializer
    List<CasinoZombie> candidates;

    /// The zombie that is currently the last one (null if none).
    public CasinoZombie LastZombie => last;
    public int Conversions { get; private set; }

    void OnEnable()
    {
        Instance = this; nextConversion = Time.time + runnerConversionInterval;
        if (path == null) path = new NavMeshPath();
        if (candidates == null) candidates = new List<CasinoZombie>();
    }
    void OnDisable() { if (Instance == this) Instance = null; }

    void Update()
    {
        if (!useRoundMovement) { ClearLast(); return; }
        var director = ZombieDirector.Instance;
        if (director == null) return;
        var hp = PlayerHealth.Instance;
        if (hp != null && hp.IsDead) { ClearLast(); return; }
        UpdateLastZombie(director);
        if (runnerConversion && Time.time >= nextConversion)
        {
            nextConversion = Time.time + Mathf.Max(1f, runnerConversionInterval);
            if (director.Round >= runnerConversionFromRound) ConvertOne(director);
        }
    }

    // ---- the last zombie
    void UpdateLastZombie(ZombieDirector director)
    {
        CasinoZombie only = null; int regular = 0;
        foreach (var z in director.Zombies)
        {
            if (z == null || z.removedQuietly || !z.IsAlive) continue;
            if (z.kind == CasinoZombie.Kind.Boss) { regular = 99; break; }       // a boss is still out: nobody is "the last"
            regular++; only = z;
        }
        bool isLast = lastZombieBehaviour && director.Round > 0 && regular == 1 && director.StillToSpawn == 0 && !director.BossActive;
        if (!isLast) { ClearLast(); return; }
        if (only != last)
        {
            ClearLast();
            last = only; lastSince = Time.time; lastAggressive = false;
            last.BeginLastZombie(lastZombieCalmSpeed);
        }
        else if (!lastAggressive && Time.time - lastSince >= lastZombieCalmSeconds)
        {
            lastAggressive = true;
            last.LastZombieAggressive(lastZombieAggressiveSpeed);
        }
    }

    void ClearLast()
    {
        if (last != null) last.EndLastZombie();
        last = null; lastAggressive = false;
    }

    // ---- runner conversion: the farthest walkers are measured along the NavMesh; the farthest eligible one speeds up
    void ConvertOne(ZombieDirector director)
    {
        var player = director.player; if (player == null) return;
        if (!NavMesh.SamplePosition(player.position, out var ph, 3f, NavMesh.AllAreas)) return;
        candidates.Clear();
        foreach (var z in director.Zombies)
            if (z != null && z.IsAlive && !z.removedQuietly && z.kind != CasinoZombie.Kind.Boss && z != last && !z.Converted
                && z.moveState == CasinoZombie.MoveState.Walking && !z.InElevator
                && (z.state == CasinoZombie.State.Chasing || z.state == CasinoZombie.State.ToBarrier))
                candidates.Add(z);
        if (candidates.Count == 0) return;
        Vector3 pp = ph.position;
        candidates.Sort((a, b) => (b.transform.position - pp).sqrMagnitude.CompareTo((a.transform.position - pp).sqrMagnitude));
        CasinoZombie pick = null; float best = -1f;
        for (int i = 0; i < candidates.Count && i < runnerConversionChecks; i++)
        {
            var z = candidates[i];
            float straight = Vector3.Distance(z.transform.position, pp);
            if (straight > runnerConversionDistance * 4f) { pick = z; break; }       // very far: no need to measure
            float len = straight;
            if (NavMesh.SamplePosition(z.transform.position, out var zh, 2f, NavMesh.AllAreas)
                && NavMesh.CalculatePath(zh.position, pp, NavMesh.AllAreas, path))
            {
                len = 0f; var c = path.corners;
                for (int k = 1; k < c.Length; k++) len += Vector3.Distance(c[k - 1], c[k]);
                if (path.status != NavMeshPathStatus.PathComplete) len = Mathf.Max(len, runnerConversionDistance);   // a closed door: it is far
            }
            if (len >= runnerConversionDistance && len > best) { best = len; pick = z; }
        }
        if (pick == null) return;
        var to = RoundState(director.Round) >= CasinoZombie.MoveState.Jogging && director.Round >= earliestSprintRound
               ? CasinoZombie.MoveState.Sprinting : CasinoZombie.MoveState.Jogging;
        if (pick.ConvertToRunner(to)) Conversions++;
    }
}
