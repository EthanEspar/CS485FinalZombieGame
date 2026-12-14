using UnityEngine;

/// The zombies' movement cycles, Black Ops 3 style: four speeds (walk, run, sprint, super sprint), each split into
/// arms-down and arms-up variants, 74 cycles in all (30 walk, 25 run, 17 sprint, 2 super sprint). Each zombie picks one
/// at random when it spawns (CasinoZombie). Made by House Always Wins -> Build Zombie Gaits (ZombieGaitBuilder), which
/// writes the clips to Assets/Art/ZombieAnims/Gaits and this list to Resources/ZombieGaitSet.asset.
public class ZombieGaitSet : ScriptableObject
{
    // Jog (2026-12-13) is last so the tiers already saved in the asset keep their numbers. In speed it sits between Walk and Run.
    public enum Tier { Walk, Run, Sprint, SuperSprint, Jog }

    [System.Serializable]
    public class Gait
    {
        public string name;
        public Tier tier;
        public bool armsUp;
        public AnimationClip clip;
        [Tooltip("How fast the feet travel over the ground at normal playback, in the rig's own units per second.")]
        public float groundSpeed;
        [Tooltip("Length of one step (half a cycle), in the rig's own units.")]
        public float stepLength;
        [Tooltip("Animated by hand in Blender (dealer_anim.blend), not generated.")]
        public bool handMade;
        [Tooltip("Hand-made only: how fast the body moves at each moment of the cycle, as a share of groundSpeed (one value per frame). The zombie moves at this pace, so it slows and pauses with the animation.")]
        public float[] pace;

        /// The pace at a point of the cycle (0..1). 1 if the animation has no pace.
        public float PaceAt(float t)
        {
            if (pace == null || pace.Length == 0) return 1f;
            float x = Mathf.Repeat(t, 1f) * pace.Length;
            int i = Mathf.FloorToInt(x) % pace.Length;
            return Mathf.Lerp(pace[i], pace[(i + 1) % pace.Length], x - Mathf.Floor(x));
        }
    }

    [Tooltip("Use the 74 generated cycles for a speed that has no hand-made ones. Off: those zombies use the model's own Walk and Run clips.")]
    public bool useGenerated = false;
    public Gait[] gaits = new Gait[0];
    [Tooltip("The model's own walk and run clips, used for a movement state with no animation of its own (set by Import Blender Gaits).")]
    public AnimationClip fallbackWalk, fallbackRun;

    static ZombieGaitSet loaded; static bool looked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { loaded = null; looked = false; }

    /// The set in Resources, or null if the gaits haven't been built.
    public static ZombieGaitSet Get()
    {
        if (!looked) { looked = true; loaded = Resources.Load<ZombieGaitSet>("ZombieGaitSet"); }
        return loaded;
    }

    /// A random cycle for this speed and arm position. Hand-made cycles win: if a speed has any, only those are used
    /// (any arm position if none match). Without them the generated ones are used if useGenerated is on, else none.
    public Gait Pick(Tier tier, bool armsUp)
    {
        bool hand = false;
        foreach (var g in gaits) if (Usable(g, tier) && g.handMade) hand = true;
        if (!hand && !useGenerated) return null;
        int n = 0;
        foreach (var g in gaits) if (Usable(g, tier) && g.handMade == hand && g.armsUp == armsUp) n++;
        bool anyArms = n == 0;
        if (anyArms) foreach (var g in gaits) if (Usable(g, tier) && g.handMade == hand) n++;
        if (n == 0) return null;
        int k = Random.Range(0, n);
        foreach (var g in gaits)
        {
            if (!Usable(g, tier) || g.handMade != hand || (!anyArms && g.armsUp != armsUp)) continue;
            if (k-- == 0) return g;
        }
        return null;
    }

    static bool Usable(Gait g, Tier tier) => g != null && g.clip != null && g.tier == tier;
}
