using UnityEngine;

// The Pit Boss's sounds, made in code so the boss works without any audio files:
//   Roar - a long, low growl (a falling saw tone with a rough tremolo and a little breath) played when the boss arrives
//   Step - a heavy thud for each stride
// To use your own sounds instead, put clips at Assets/Resources/Audio/BossRoar and Assets/Resources/Audio/BossStep.
// Everything here is original: no sound from another game is used or imitated.
public static class BossAudio
{
    const int Rate = 44100;
    static AudioClip roar, step;

    public static AudioClip Roar
    {
        get
        {
            if (roar == null) roar = Resources.Load<AudioClip>("Audio/BossRoar");
            if (roar == null) roar = MakeRoar();
            return roar;
        }
    }

    public static AudioClip Step
    {
        get
        {
            if (step == null) step = Resources.Load<AudioClip>("Audio/BossStep");
            if (step == null) step = MakeStep();
            return step;
        }
    }

    // A heavy footfall at a point in the world.
    public static void PlayStep(Vector3 at, float volume = 0.9f)
    {
        var clip = Step;
        if (clip != null) AudioSource.PlayClipAtPoint(clip, at, volume);
    }

    static AudioClip MakeRoar()
    {
        float len = 2.6f;
        int n = Mathf.RoundToInt(len * Rate);
        var data = new float[n];
        float phase = 0f, phase2 = 0f, lp = 0f;
        var rng = new System.Random(7);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate, k = t / len;
            // pitch starts at 78 Hz, climbs a little as it swells, then sinks to 38 Hz as it dies away
            float f = k < 0.25f ? Mathf.Lerp(62f, 84f, k / 0.25f) : Mathf.Lerp(84f, 38f, (k - 0.25f) / 0.75f);
            phase += f / Rate; phase -= Mathf.Floor(phase);
            phase2 += f * 1.505f / Rate; phase2 -= Mathf.Floor(phase2);
            float saw = phase * 2f - 1f;
            float rough = phase2 < 0.5f ? 1f : -1f;                                   // a square a fifth up, for a gritty edge
            float growl = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * (16f + 6f * k) * t);   // the throat flutter
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (noise - lp) * 0.08f;                                              // low-passed breath
            float s = (saw * 0.55f + rough * 0.22f) * growl + lp * 0.9f;
            float env = Mathf.Clamp01(t / 0.18f) * Mathf.Pow(1f - k, 0.8f);
            data[i] = Mathf.Clamp(s * env * 0.6f, -1f, 1f);
        }
        // soften the top end: the roar should be a rumble, not a buzz
        float y = 0f;
        for (int i = 0; i < n; i++) { y += (data[i] - y) * 0.25f; data[i] = y * 1.6f; }
        var clip = AudioClip.Create("BossRoar (generated)", n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    static AudioClip MakeStep()
    {
        float len = 0.45f;
        int n = Mathf.RoundToInt(len * Rate);
        var data = new float[n];
        float phase = 0f, lp = 0f;
        var rng = new System.Random(11);
        for (int i = 0; i < n; i++)
        {
            float t = i / (float)Rate;
            float f = Mathf.Lerp(70f, 34f, Mathf.Clamp01(t / 0.18f));
            phase += f / Rate;
            float thump = Mathf.Sin(2f * Mathf.PI * phase) * Mathf.Exp(-t * 11f);
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
            lp += (noise - lp) * 0.12f;
            float crunch = lp * Mathf.Exp(-t * 30f) * 0.6f;                           // the floor crunching under it
            data[i] = Mathf.Clamp((thump + crunch) * 0.9f, -1f, 1f);
        }
        var clip = AudioClip.Create("BossStep (generated)", n, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
