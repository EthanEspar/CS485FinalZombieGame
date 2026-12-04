using UnityEngine;

/* The opening of a game: the screen starts black and fades in slowly while the view shakes, as if the casino is
   coming down around the player. The shaking dies away as the picture clears. Round 1 is held back until the fade
   has finished (ZombieDirector waits for Playing to go false), so "Round 1" appears once the player can see.

   Nothing has to be added to the scene: ZombieDirector adds this to itself when the game starts. To tune it, add
   the component to the ZombieDirector object yourself and change the numbers there.
   The player can move and look during the fade. */
public class GameIntro : MonoBehaviour
{
    /// True from the start of the game until the fade-in has finished.
    public static bool Playing { get; private set; }

    [Tooltip("How long the screen stays fully black before the fade starts.")]
    public float blackSeconds = 0.8f;
    [Tooltip("How long the fade from black takes.")]
    public float fadeSeconds = 4.5f;
    [Tooltip("How hard the view shakes, in degrees at its strongest. 0 = no shake.")]
    public float shakeDegrees = 2.2f;
    [Tooltip("The shake carries on this long after the fade, dying away.")]
    public float shakeTail = 0.8f;
    [Tooltip("Moments (seconds into the game) when something heavy comes down: a sharp jolt on top of the rumble.")]
    public float[] jolts = { 0.4f, 1.5f, 2.3f, 3.6f };
    [Tooltip("Played once when the game starts (a collapse rumble). Empty = no sound.")]
    public AudioClip rumbleSound;

    float startTime;
    Texture2D black;
    Transform shaken; Quaternion restRotation; bool holdsRest;
    FirstPersonController player;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Playing = false; }

    void Awake()
    {
        Playing = true;
        startTime = Time.time;
        black = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        black.SetPixel(0, 0, Color.black); black.Apply();
    }

    void Start()
    {
        player = FindAnyObjectByType<FirstPersonController>();
        if (rumbleSound != null && Camera.main != null) AudioSource.PlayClipAtPoint(rumbleSound, Camera.main.transform.position);
    }

    void OnDestroy()
    {
        Playing = false;
        StopShake();
        if (black != null) Destroy(black);
    }

    float Elapsed => Time.time - startTime;
    float FadeEnd => blackSeconds + Mathf.Max(0.1f, fadeSeconds);

    // After every Update, so this lands on top of whatever the player controller did to the camera this frame.
    void LateUpdate()
    {
        float t = Elapsed;
        if (t >= FadeEnd) Playing = false;
        if (t >= FadeEnd + shakeTail) { StopShake(); enabled = false; return; }
        if (shakeDegrees <= 0f || Time.timeScale <= 0f) return;

        var cam = Camera.main;
        if (cam == null) return;
        Transform ct = cam.transform;
        // strongest in the dark, gone by the end of the tail
        float strength = 1f - Mathf.SmoothStep(0f, 1f, t / (FadeEnd + shakeTail));
        float jolt = 0f;
        if (jolts != null)
            foreach (float at in jolts)
                if (t >= at) jolt += Mathf.Exp(-(t - at) * 4.5f);
        float amount = shakeDegrees * (strength * 0.55f + Mathf.Min(1.2f, jolt) * 0.9f * Mathf.Max(0.25f, strength));
        float n = t * 11f;
        var offset = Quaternion.Euler((Mathf.PerlinNoise(n, 0.3f) - 0.5f) * 2f * amount,
                                      (Mathf.PerlinNoise(0.7f, n) - 0.5f) * 2f * amount,
                                      (Mathf.PerlinNoise(n * 0.6f, 5.1f) - 0.5f) * 2f * amount * 0.7f);

        // If the camera is the object the player controller turns, it is set afresh every frame: just add to it.
        // Otherwise remember how it sat and shake around that.
        bool setEveryFrame = player != null && player.cameraPivot == ct;
        if (setEveryFrame) { StopShake(); ct.localRotation *= offset; return; }
        if (shaken != ct) { StopShake(); shaken = ct; restRotation = ct.localRotation; holdsRest = true; }
        ct.localRotation = restRotation * offset;
    }

    void StopShake()
    {
        if (holdsRest && shaken != null) shaken.localRotation = restRotation;
        holdsRest = false; shaken = null;
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || black == null) return;
        float t = Elapsed;
        if (t >= FadeEnd) return;
        float k = Mathf.Clamp01((t - blackSeconds) / Mathf.Max(0.1f, fadeSeconds));
        float alpha = 1f - k * k * (3f - 2f * k);                  // slow to start, slow to finish
        GUI.depth = -900;                                          // over the HUD, under the pause menu
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, alpha);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), black);
        GUI.color = old;
    }
}
