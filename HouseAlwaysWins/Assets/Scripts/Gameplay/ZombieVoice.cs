using System.Collections.Generic;
using UnityEngine;

/// A zombie's voice (2026-12-14): it moans or snarls now and then from where it is, and snarls as it swings at the player.
///   walking:   a slow moan every few seconds (ZombieGroan1, 2, ...)
///   jogging:   moans and snarls mixed, a little more often
///   sprinting: snarls, often (ZombieSnarl1, 2, ...)
/// Each sound gets its own pitch, so a crowd doesn't sound like copies. Only the `maxVoices` zombies nearest the player
/// can be voicing at once, so a big round doesn't turn into a wall of noise. It goes quiet the moment the zombie dies
/// (the death sound is CasinoZombie's). Added to every zombie by ZombieStandIn; nothing to set up.
/// The sounds are made from CC0 recordings by tools/audio/zombie_voices.py (HouseAlwaysWins_Source).
public class ZombieVoice : MonoBehaviour
{
    [Tooltip("Seconds between sounds while walking (random between x and y).")] public Vector2 walkGap = new Vector2(9f, 18f);
    [Tooltip("Seconds between sounds while jogging.")] public Vector2 jogGap = new Vector2(7f, 13f);
    [Tooltip("Seconds between sounds while sprinting.")] public Vector2 sprintGap = new Vector2(4.5f, 9f);
    [Range(0f, 1f)] public float volume = 0.75f;
    [Tooltip("Not heard beyond this many metres.")] public float hearing = 22f;
    [Tooltip("At most this many zombies voicing at once: a nearer zombie takes over from the farthest one.")] public int maxVoices = 3;
    [Range(0f, 1f)] [Tooltip("Chance of a snarl when it swings at the player.")] public float swingSnarlChance = 0.3f;
    [Tooltip("No swing snarl within this many seconds of its last sound.")] public float swingSnarlRest = 5f;

    static readonly List<ZombieVoice> all = new List<ZombieVoice>();
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { all.Clear(); }

    CasinoZombie zombie; AudioSource source; float next, fadeOut = -1f, lastSaid = -99f; static Transform ear;
    public bool Speaking => source != null && source.isPlaying;

    void OnEnable() { all.Add(this); }
    void OnDisable() { all.Remove(this); }

    void Start()
    {
        zombie = GetComponent<CasinoZombie>();
        next = Time.time + Random.Range(0.5f, walkGap.y);           // so a group spawned together doesn't moan in time
    }

    void Update()
    {
        if (fadeOut >= 0f) { Fade(); return; }
        if (zombie != null && !zombie.enabled) { fadeOut = 0f; return; }      // dead: stop mid-moan, the death sound takes over
        if (Time.time < next) return;
        var state = zombie != null ? zombie.moveState : CasinoZombie.MoveState.Walking;
        Vector2 gap = state == CasinoZombie.MoveState.Sprinting ? sprintGap : state == CasinoZombie.MoveState.Jogging ? jogGap : walkGap;
        next = Time.time + Random.Range(gap.x, gap.y);
        bool snarl = state == CasinoZombie.MoveState.Sprinting || (state == CasinoZombie.MoveState.Jogging && Random.value < 0.5f);
        Say(snarl, false);
    }

    /// A snarl as it swings (CasinoZombie calls this when an attack starts). Cuts off whatever it was saying.
    public void Shout()
    {
        if (fadeOut >= 0f || Time.time - lastSaid < swingSnarlRest || Random.value > swingSnarlChance) return;
        Say(true, true);
        next = Mathf.Max(next, Time.time + 2f);
    }

    void Say(bool snarl, bool now)
    {
        if (ear == null) { if (Camera.main == null) return; ear = Camera.main.transform; }
        float dist = (ear.position - transform.position).magnitude;
        if (dist > hearing) return;
        if (!now && Speaking) return;
        // only a few at once: when they're all taken, a nearer zombie cuts off the farthest one, a farther one keeps quiet
        int busy = 0; ZombieVoice far = null; float farDist = -1f;
        foreach (var v in all)
        {
            if (v == this || !v.Speaking) continue;
            busy++; float dv = (ear.position - v.transform.position).magnitude;
            if (dv > farDist) { farDist = dv; far = v; }
        }
        if (busy >= maxVoices)
        {
            if (far == null || farDist <= dist + 1f) return;
            far.source.Stop();
        }
        var clip = GameSfx.AnyClip(snarl ? "ZombieSnarl" : "ZombieGroan");
        if (clip == null) return;
        if (source == null)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 1f; source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear; source.minDistance = 2f; source.maxDistance = hearing;
        }
        bool boss = zombie != null && zombie.kind == CasinoZombie.Kind.Boss;
        source.pitch = boss ? Random.Range(0.68f, 0.78f) : snarl ? Random.Range(1.0f, 1.22f) : Random.Range(0.86f, 1.06f);
        source.volume = volume * (snarl ? 0.85f : 1f);
        source.clip = clip; source.Play(); lastSaid = Time.time;
    }

    void Fade()
    {
        if (source == null || !source.isPlaying) { enabled = false; return; }
        fadeOut += Time.deltaTime;
        source.volume = Mathf.Max(0f, source.volume - Time.deltaTime / 0.12f);
        if (source.volume <= 0f) { source.Stop(); enabled = false; }
    }
}
