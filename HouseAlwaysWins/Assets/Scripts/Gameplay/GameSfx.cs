using System.Collections.Generic;
using UnityEngine;

/* One-line sound effects:
       GameSfx.Play("Purchase", 0.45f);             flat, the same volume wherever the player is (things the player does)
       GameSfx.Play("Purchase", 0.45f, 0.2f);       the same, starting 0.2 s from now
       GameSfx.PlayAt("DoorOpen", door.position);   from a place in the world
       GameSfx.Loop("Hammer", true);                a sound that runs while something is going on. Call it every frame with
                                                    true or false: it fades in quickly and fades OUT when it goes false,
                                                    so walking away never cuts it dead.
   The name is a clip in Assets/Resources/Audio/Sfx. A name with no clip is silently skipped, so a sound can be
   added or swapped just by dropping a file with that name in the folder (made by tools/audio/sfx.py):
       Purchase   buying a door, debris or a perk, the slot machine coming back to life, and the points for a repaired board
       Hammer     (loop) nailing a board back onto a barrier, while the Use key is held
       Repair     the last blow as the board goes home
       Pickup     picking up a quest part
       DoorOpen   a bought door swinging open
       Deny       F pressed on something the player can't afford (a door, debris, a perk): PlayerPoints.Deny
   Sounds with several takes are numbered (ZombieStep1, ZombieStep2, ...) and played with PlayAny / PlayAnyAt, which pick
   one at random and never the same one twice running. Placeholders made by tools/audio/zombie_sfx.py:
       ZombieStep1-4    a zombie's footstep (ZombieFootsteps, heard near the player only). Removed 2026-12-13 (they were
                        bone knocks; kept in Assets/Art/Audio_Removed): zombies are silent until new ZombieStep files are added
       ZombieDeath1-3   a zombie dying (CasinoZombie.Die). Since 2026-12-14 made from CC0 recordings (tools/audio/zombie_voices.py):
                        a long groan that sags and gives out, then the body hitting the floor. The synthesised ones are in
                        Assets/Art/Audio_Removed (ZombieDeath_Synth1-3)
       ZombieGroan1-6   a walker's moan, ZombieSnarl1-7 a runner's snarl (ZombieVoice; also made by zombie_voices.py)
       BoardTear1-3     a zombie pulling a board off a barrier (ZombieBarrier.TearBoard)
       CardThrow1-3     the player throwing a card (CardWeaponBridge) */
public static class GameSfx
{
    /// How loud the cha-ching and the pickup are (they are meant to sit under everything else).
    public const float PurchaseVolume = 0.42f, PickupVolume = 0.5f;
    /// The "can't afford" buzz. It is short and much louder than the cha-ching, so it plays quieter.
    public const float DenyVolume = 0.25f;

    static readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
    static SfxRunner runner;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { clips.Clear(); takes.Clear(); lastTake.Clear(); runner = null; }

    static AudioClip Clip(string name)
    {
        if (!clips.TryGetValue(name, out var clip)) clips[name] = clip = Resources.Load<AudioClip>("Audio/Sfx/" + name);
        return clip;
    }

    static SfxRunner Runner
    {
        get
        {
            if (runner == null)
            {
                var go = new GameObject("Game Sfx (made at run time)");
                Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<SfxRunner>();
            }
            return runner;
        }
    }

    public static void Play(string name, float volume = 1f, float delay = 0f)
    {
        var clip = Clip(name);
        if (clip != null) Runner.Play(clip, volume, delay);
    }

    public static void PlayAt(string name, Vector3 position, float volume = 1f)
    {
        var clip = Clip(name);
        if (clip == null) return;
        var go = new GameObject("Sfx " + name);
        go.transform.position = position;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip; src.volume = volume; src.spatialBlend = 1f; src.dopplerLevel = 0f;
        src.rolloffMode = AudioRolloffMode.Linear; src.minDistance = 3f; src.maxDistance = 30f;
        src.Play();
        Object.Destroy(go, clip.length + 0.2f);
    }

    static readonly Dictionary<string, int> takes = new Dictionary<string, int>(), lastTake = new Dictionary<string, int>();

    /// The name of one of the numbered takes of a sound ("ZombieStep" -> "ZombieStep3"), or null if there are none.
    public static string Any(string name)
    {
        if (!takes.TryGetValue(name, out int n))
        {
            n = 0;
            while (n < 12 && Clip(name + (n + 1)) != null) n++;
            takes[name] = n;
        }
        if (n == 0) return Clip(name) != null ? name : null;
        lastTake.TryGetValue(name, out int last);
        int pick = n == 1 ? 1 : 1 + (last + Random.Range(0, n - 1)) % n;      // never the take that just played
        lastTake[name] = pick;
        return name + pick;
    }

    public static void PlayAny(string name, float volume = 1f)
    {
        string take = Any(name);
        if (take != null) Play(take, volume);
    }

    public static void PlayAnyAt(string name, Vector3 position, float volume = 1f)
    {
        string take = Any(name);
        if (take != null) PlayAt(take, position, volume);
    }

    /// The clip of one take, for things that keep their own AudioSource (footsteps).
    public static AudioClip AnyClip(string name)
    {
        string take = Any(name);
        return take != null ? Clip(take) : null;
    }

    public static void Loop(string name, bool on, float volume = 1f, float fadeOutSeconds = 0.45f)
    {
        if (!on && runner == null) return;
        var clip = Clip(name);
        if (clip != null) Runner.Loop(name, clip, on, volume, fadeOutSeconds);
    }
}

/// The object that does GameSfx's playing. Made by GameSfx; nothing to set up.
public class SfxRunner : MonoBehaviour
{
    AudioSource flat;
    class Looping { public AudioSource source; public bool on; public float level, volume, fadeOut; }
    readonly Dictionary<string, Looping> loops = new Dictionary<string, Looping>();

    AudioSource NewSource()
    {
        var src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake = false; src.spatialBlend = 0f;
        return src;
    }

    public void Play(AudioClip clip, float volume, float delay)
    {
        if (delay <= 0f)
        {
            if (flat == null) flat = NewSource();
            flat.PlayOneShot(clip, volume);
            return;
        }
        var src = NewSource();                       // a source of its own, so the wait doesn't hold anything else up
        src.clip = clip; src.volume = volume;
        src.PlayDelayed(delay);
        Destroy(src, delay + clip.length + 0.2f);
    }

    public void Loop(string name, AudioClip clip, bool on, float volume, float fadeOut)
    {
        if (!loops.TryGetValue(name, out var l))
        {
            if (!on) return;
            l = new Looping { source = NewSource() };
            l.source.clip = clip; l.source.loop = true; l.source.volume = 0f;
            loops[name] = l;
        }
        l.on = on; l.volume = volume; l.fadeOut = fadeOut;
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        foreach (var l in loops.Values)
        {
            if (l.on && !l.source.isPlaying) { l.source.time = 0f; l.source.Play(); }
            l.level = Mathf.MoveTowards(l.level, l.on ? 1f : 0f, dt / (l.on ? 0.06f : Mathf.Max(0.05f, l.fadeOut)));
            l.source.volume = l.level * l.volume;
            if (!l.on && l.level <= 0f && l.source.isPlaying) l.source.Stop();
            l.on = false;                            // has to be asked for again every frame, so a forgotten loop can't run on
        }
    }
}
