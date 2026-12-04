using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/* The sound of the fires: crackling and popping wood, coming from each fire the player is near.

   There are about fifty fires on the map, far too many to give a sound each, so a handful of speakers (voices)
   move to whichever fires are nearest the player and fade in and out as the player walks. Fires in rooms the
   area culler has switched off make no sound.

   Nothing has to be added to the scene: this makes itself when the game starts and finds the fires by name
   (the GEN_Fire particle systems the builder makes under each FX_Fire marker).
   The sounds are the loops in Assets/Resources/Audio/Fire (made by tools/audio/fire_loops.py); any clip put in
   that folder is used. To tune while playing, select "Fire Audio (made at run time)". */
public class FireAudio : MonoBehaviour
{
    static FireAudio instance;

    [Tooltip("How many fires can be heard at once.")]
    public int voices = 6;
    [Tooltip("A fire is silent beyond this distance, in metres.")]
    public float hearWithin = 12f;
    [Tooltip("A fire is at full volume inside this distance.")]
    public float fullWithin = 1.8f;
    [Range(0f, 1f)] public float crackle = 0.1f;
    [Tooltip("How quickly a fire's sound fades in and out as the nearest fires change.")]
    public float fadeSeconds = 0.7f;

    class Voice { public AudioSource source; public Transform fire; public float level; }
    readonly List<Transform> fires = new List<Transform>();
    readonly List<Voice> pool = new List<Voice>();
    readonly List<Transform> nearest = new List<Transform>();
    readonly List<float> nearestDist = new List<float>();
    AudioClip[] clips;
    float nextPick;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("Fire Audio (made at run time)");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<FireAudio>();
    }

    void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }
    void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }
    void OnSceneLoaded(Scene s, LoadSceneMode m) { FindFires(); }

    void Start()
    {
        clips = Resources.LoadAll<AudioClip>("Audio/Fire");
        FindFires();
    }

    void FindFires()
    {
        fires.Clear();
        foreach (var v in pool) { v.fire = null; v.level = 0f; if (v.source != null) { v.source.volume = 0f; v.source.Stop(); } }
        foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsInactive.Include))
            if (ps != null && ps.gameObject.name == "GEN_Fire") fires.Add(ps.transform);
    }

    void Update()
    {
        if (clips == null || clips.Length == 0 || fires.Count == 0) return;
        var cam = Camera.main;
        if (cam == null) return;
        Vector3 ear = cam.transform.position;

        if (Time.unscaledTime >= nextPick)
        {
            nextPick = Time.unscaledTime + 0.3f;
            PickNearest(ear);
            // voices on a fire that is no longer one of the nearest let go of it (they fade out first, below)
            foreach (var v in pool) if (v.fire != null && !nearest.Contains(v.fire)) v.fire = null;
            // every nearest fire without a voice takes a silent one
            foreach (var f in nearest)
            {
                bool has = false;
                foreach (var v in pool) if (v.fire == f) { has = true; break; }
                if (has) continue;
                var free = FreeVoice();
                if (free == null) break;
                free.fire = f;
                free.source.transform.position = f.position + Vector3.up * 0.4f;
                free.source.clip = clips[Random.Range(0, clips.Length)];
                free.source.pitch = Random.Range(0.9f, 1.1f);
                free.source.time = Random.Range(0f, Mathf.Max(0.01f, free.source.clip.length - 0.05f));     // so no two fires crackle in step
                free.source.Play();
            }
        }

        float step = Time.unscaledDeltaTime / Mathf.Max(0.05f, fadeSeconds);
        foreach (var v in pool)
        {
            v.level = Mathf.MoveTowards(v.level, v.fire != null ? 1f : 0f, step);
            v.source.volume = v.level * crackle;
            v.source.minDistance = fullWithin; v.source.maxDistance = hearWithin;
            if (v.fire == null && v.level <= 0f && v.source.isPlaying) v.source.Stop();
        }
    }

    // The fires that are switched on and within earshot, nearest first, at most one per voice.
    void PickNearest(Vector3 ear)
    {
        nearest.Clear(); nearestDist.Clear();
        float limit = hearWithin * hearWithin;
        foreach (var f in fires)
        {
            if (f == null || !f.gameObject.activeInHierarchy) continue;
            float d = (f.position - ear).sqrMagnitude;
            if (d > limit) continue;
            int at = nearestDist.Count;
            while (at > 0 && nearestDist[at - 1] > d) at--;
            if (at >= voices) continue;
            nearest.Insert(at, f); nearestDist.Insert(at, d);
            if (nearest.Count > voices) { nearest.RemoveAt(voices); nearestDist.RemoveAt(voices); }
        }
    }

    // A voice that isn't on a fire and has finished fading out. Makes a new one while there are fewer than `voices`.
    Voice FreeVoice()
    {
        foreach (var v in pool) if (v.fire == null && v.level <= 0f) return v;
        if (pool.Count >= Mathf.Max(1, voices)) return null;
        var go = new GameObject("Fire voice " + (pool.Count + 1));
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false; src.loop = true; src.volume = 0f;
        src.spatialBlend = 1f; src.dopplerLevel = 0f; src.spread = 60f;
        src.rolloffMode = AudioRolloffMode.Linear;
        var voice = new Voice { source = src };
        pool.Add(voice);
        return voice;
    }
}
