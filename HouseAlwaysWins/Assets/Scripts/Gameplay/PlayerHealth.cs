using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// The player's health. Put it on the player (the setup menu does).
// Health comes back after 3 seconds without being hit (5 if you were hit a lot), and going down costs you every perk.
// Without a Medic self-revive, going down is game over. With one, the player drops to the floor for reviveSeconds:
// the picture goes black and white, the view lies on its side near the ground, and the zombies back away
// (CasinoZombie.BackOff). The player can still look around from the floor (mouse or right stick), but not move or throw.
// Then the player gets up on half health with a moment in which nothing can hit them.
public class PlayerHealth : MonoBehaviour
{
    public static PlayerHealth Instance { get; private set; }

    public float baseHealth = 100f;
    [Tooltip("Seconds without being hit before health starts coming back.")]
    public float regenDelay = 3f;
    [Tooltip("The wait is longer after this many hits inside the window below.")]
    public float regenDelayHurt = 5f;
    public int hurtThreshold = 4;
    public float hurtWindow = 6f;
    [Tooltip("Health per second once it starts coming back.")]
    public float regenRate = 40f;
    [Tooltip("Seconds zombies can't hurt you after getting up. They also keep their distance for this long.")]
    public float safeAfterRevive = 2f;

    [Header("Down with a Medic self-revive")]
    [Tooltip("Seconds on the floor before the self-revive gets you up.")]
    public float reviveSeconds = 7f;        // (was downSeconds = 8; renamed so scenes saved with the old number pick up the new one)
    [Tooltip("How far up and down the player can look while lying on the floor, in degrees.")]
    public float downLookUp = 55f, downLookDown = 35f;
    [Tooltip("How high the eyes are above the floor while lying down, in metres.")]
    public float proneEyeHeight = 0.35f;
    [Tooltip("How far the view tips onto its side while lying down, in degrees.")]
    public float proneRoll = 16f;
    [Tooltip("Zombies back off until they are this far from the downed player, in metres.")]
    public float zombieBackOff = 10f;
    [Tooltip("How much colour is taken out of the picture while down. 1 = black and white.")]
    [Range(0f, 1f)] public float downGrey = 1f;

    public float Health { get; private set; }
    public bool IsDown { get; private set; }
    public bool IsDead { get; private set; }
    public float MaxHealth => baseHealth + (PlayerPerks.Has(Perk.Jugger) ? PlayerPerks.Instance.juggerHealthBonus : 0f) + PowerUps.HealthBonus;
    /// Zombies check this before they hit.
    public bool CanBeHit => !IsDown && !IsDead && !GameEnding.Won && Time.time >= safeUntil;
    /// False while down or dead: no throwing, no moving.
    public bool CanAct => !IsDown && !IsDead && !GameEnding.Won;
    /// How many times the player has gone down this game (the last one, the game over, counts).
    public int Downs { get; private set; }
    /// True while the player is on the floor with a self-revive and for a moment after: zombies move away instead of chasing.
    public bool ZombiesBackOff => IsDown || (!IsDead && Time.time < safeUntil);

    float lastHit = -99f, safeUntil, reviveAt, downAt, flash;
    readonly System.Collections.Generic.List<float> hitTimes = new System.Collections.Generic.List<float>();
    bool hadJugger;
    FirstPersonController mover;
    CharacterController body;
    Transform eye;                      // the camera pivot, moved by this script while the mover is switched off
    float eyeY, eyePitch;               // where it was when the player went down
    Volume greyVolume; float grey;
    GUIStyle big, small, bigShadow, hp;
    float trail = 1f;

    void Awake()
    {
        Instance = this;
        Health = baseHealth;
        mover = GetComponent<FirstPersonController>();
        body = GetComponent<CharacterController>();
    }

    void Start()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed += OnPerksChanged;
        lastMax = MaxHealth;
        PowerUps.Changed += OnPowerUpsChanged;
    }

    void OnDestroy()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed -= OnPerksChanged;
        PowerUps.Changed -= OnPowerUpsChanged;
    }

    // Thick Skin: the extra health is there at once, not something to wait for
    float lastMax;
    void OnPowerUpsChanged()
    {
        float max = MaxHealth;
        if (max > lastMax && !IsDown && !IsDead) Health = Mathf.Min(max, Health + (max - lastMax));
        lastMax = max;
    }

    void OnPerksChanged()
    {
        bool jugger = PlayerPerks.Has(Perk.Jugger);
        if (jugger && !hadJugger) Health = MaxHealth;          // buying Jugger fills the bigger bar
        hadJugger = jugger;
        Health = Mathf.Min(Health, MaxHealth);
    }

    public void TakeDamage(float amount)
    {
        if (!CanBeHit || amount <= 0f) return;
        Health -= amount;
        lastHit = Time.time; flash = 1f;
        hitTimes.Add(Time.time);
        hitTimes.RemoveAll(t => Time.time - t > hurtWindow);
        if (Health <= 0f) GoDown();
    }

    void GoDown()
    {
        Health = 0f; Downs++;
        var perks = PlayerPerks.Instance;
        bool revive = perks != null && perks.UseSelfRevive();
        if (perks != null) perks.LoseAll();
        if (mover != null) mover.enabled = false;
        if (revive)
        {
            IsDown = true; downAt = Time.time; reviveAt = Time.time + Mathf.Max(1.5f, reviveSeconds);
            eye = mover != null ? mover.cameraPivot : null;
            if (eye != null)
            {
                eyeY = eye.localPosition.y;
                eyePitch = eye.localEulerAngles.x; if (eyePitch > 180f) eyePitch -= 360f;
                downPitch = Mathf.Clamp(eyePitch, -downLookUp, downLookDown);
            }
        }
        else IsDead = true;
    }

    void Update()
    {
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 2.5f);
        // black and white comes in quickly on the way down and drains back to colour over a second once up
        grey = Mathf.MoveTowards(grey, IsDown ? 1f : 0f, Time.deltaTime / (IsDown ? 0.35f : 1f));
        SetGrey(grey * downGrey);

        if (IsDead)
        {
            // R, or Cross on a controller
            if ((Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                || (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame)) Restart();
            return;
        }
        if (IsDown)
        {
            Lie();
            if (Time.time < reviveAt) return;
            IsDown = false;
            Health = MaxHealth * 0.5f;
            safeUntil = Time.time + safeAfterRevive;
            lastHit = Time.time; hitTimes.Clear();
            if (mover != null) { mover.SetPitch(downPitch); mover.enabled = true; }     // carry on looking where they were looking
            return;
        }

        float wait = hitTimes.Count >= hurtThreshold ? regenDelayHurt : regenDelay;
        if (Health < MaxHealth && Time.time - lastHit >= wait)
        {
            float rate = regenRate * (PlayerPerks.Has(Perk.Medic) ? PlayerPerks.Instance.medicRegen : 1f) * PowerUps.RegenMultiplier;
            Health = Mathf.Min(MaxHealth, Health + rate * Time.deltaTime);
        }
    }

    // Lying on the floor: the view sinks to just above the ground and tips onto its side, and comes back up
    // over the last moment so that getting up joins on to where the mover takes over again.
    float downPitch;
    void Lie()
    {
        if (eye == null) return;
        // looking around from the floor: the same mouse and stick settings as on your feet
        if (Cursor.lockState == CursorLockMode.Locked && !GameSettings.MenuOpen && mover != null)
        {
            Vector2 look = Vector2.zero;
            if (Mouse.current != null) look = Mouse.current.delta.ReadValue() * (mover.lookSensitivity * GameSettings.SensitivityScale);
            Vector2 stick = GameSettings.PadLook();
            if (stick != Vector2.zero)
            {
                float s = GameSettings.PadSensitivityScale * Time.deltaTime;
                look += new Vector2(stick.x * mover.stickLookSpeed.x, stick.y * mover.stickLookSpeed.y) * s;
            }
            transform.Rotate(0f, look.x, 0f);
            downPitch = Mathf.Clamp(downPitch - look.y, -downLookUp, downLookDown);
        }
        float k = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Min((Time.time - downAt) / 0.45f, (reviveAt - Time.time) / 0.7f)));
        float floor = body != null ? body.center.y - body.height * 0.5f : 0f;
        var p = eye.localPosition;
        eye.localPosition = new Vector3(p.x, Mathf.Lerp(eyeY, floor + proneEyeHeight, k), p.z);
        eye.localEulerAngles = new Vector3(downPitch, 0f, proneRoll * k);
    }

    // The black and white picture: a post-processing volume made here the first time it is needed, so nothing has to be
    // added to the scene. It only takes the colour out (and firms up the contrast a little); the HUD keeps its colours.
    void SetGrey(float amount)
    {
        if (greyVolume == null)
        {
            if (amount <= 0.001f) return;
            var go = new GameObject("Downed Black And White (made at run time)");
            go.transform.SetParent(transform, false);
            go.layer = 0;
            greyVolume = go.AddComponent<Volume>();
            greyVolume.isGlobal = true; greyVolume.priority = 1000f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            var colour = profile.Add<ColorAdjustments>(true);
            colour.saturation.Override(-100f);
            colour.contrast.Override(18f);
            greyVolume.sharedProfile = profile;
            var cam = Camera.main;
            if (cam != null)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                data.renderPostProcessing = true;
                data.volumeLayerMask |= 1;              // the Default layer, where the volume is
            }
        }
        greyVolume.weight = Mathf.Clamp01(amount);
        greyVolume.enabled = amount > 0.001f;
    }

    // "REVIVING" and a bar that fills over the time on the floor, in the lower middle of the screen.
    GUIStyle reviving;
    void DrawReviving()
    {
        if (reviving == null)
        {
            reviving = new GUIStyle(GUI.skin.label) { fontSize = 30, alignment = TextAnchor.MiddleCenter };
            if (Hud.Display != null) reviving.font = Hud.Display; else reviving.fontStyle = FontStyle.Bold;
        }
        float w = 320f, x = (Hud.W - w) * 0.5f, y = Hud.H * 0.68f;
        float done = Mathf.Clamp01((Time.time - downAt) / Mathf.Max(0.1f, reviveAt - downAt));
        Hud.Shadowed(new Rect(x, y - 46f, w, 40f), "REVIVING", reviving, Color.white);
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.65f); GUI.DrawTexture(new Rect(x - 2, y - 2, w + 4, 11f), Texture2D.whiteTexture);
        GUI.color = new Color(1f, 1f, 1f, 0.18f); GUI.DrawTexture(new Rect(x, y, w, 7f), Texture2D.whiteTexture);
        GUI.color = Color.white; GUI.DrawTexture(new Rect(x, y, w * done, 7f), Texture2D.whiteTexture);
        GUI.color = old;
    }

    void Restart()
    {
        var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.buildIndex);
#endif
    }

    void OnGUI()
    {
        var hudMatrix = Hud.Begin();          // the HUD's own size (see Hud)
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        var old = GUI.color;
        // the screen reddens as health drops, and flashes on a hit
        float hurt = Mathf.Clamp01(1f - Health / Mathf.Max(1f, MaxHealth));
        float a = IsDead ? 0.55f : Mathf.Clamp01(hurt * 0.38f + flash * 0.25f) * (1f - grey);      // no red over the black and white
        if (a > 0.01f) { GUI.color = new Color(0.45f, 0f, 0f, a); GUI.DrawTexture(new Rect(0, 0, Hud.W, Hud.H), Texture2D.whiteTexture); }

        // health: a thin white bar with the number above its right end, beside the round number
        float w = Hud.BarWidth, bh = 7f, x = Hud.ColumnX, y = Hud.H - 60f;
        float share = Mathf.Clamp01(Health / Mathf.Max(1f, MaxHealth));
        trail = Mathf.Max(share, Mathf.MoveTowards(trail, share, Time.deltaTime * 0.6f));
        GUI.color = new Color(0f, 0f, 0f, 0.65f); GUI.DrawTexture(new Rect(x - 2, y - 2, w + 4, bh + 4), Texture2D.whiteTexture);
        GUI.color = new Color(1f, 1f, 1f, 0.16f); GUI.DrawTexture(new Rect(x, y, w, bh), Texture2D.whiteTexture);
        GUI.color = new Color(0.85f, 0.12f, 0.08f, 0.9f); GUI.DrawTexture(new Rect(x, y, w * trail, bh), Texture2D.whiteTexture);     // what was just lost
        GUI.color = Color.white; GUI.DrawTexture(new Rect(x, y, w * share, bh), Texture2D.whiteTexture);
        GUI.color = old;
        if (hp == null)
        {
            hp = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.LowerRight };
            if (Hud.Display != null) hp.font = Hud.Display; else hp.fontStyle = FontStyle.Bold;
        }
        Hud.Shadowed(new Rect(x, y - 36f, w, 32f), Mathf.CeilToInt(Health) + " HP", hp, Color.white);

        if (IsDown) DrawReviving();
        if (!IsDead) return;
        if (big == null)
        {
            big = new GUIStyle(GUI.skin.label) { fontSize = 72, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            big.normal.textColor = new Color(0.85f, 0.08f, 0.05f);
            bigShadow = new GUIStyle(big); bigShadow.normal.textColor = new Color(0f, 0f, 0f, 0.9f);
            small = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleCenter };
            small.normal.textColor = Color.white;
        }
        int round = ZombieDirector.Instance != null ? ZombieDirector.Instance.Round : 0;
        var r = new Rect(0, Hud.H * 0.32f, Hud.W, 90);
        GUI.Label(new Rect(r.x + 3, r.y + 3, r.width, r.height), "GAME OVER", bigShadow);
        GUI.Label(r, "GAME OVER", big);
        GUI.Label(new Rect(0, r.y + 100, Hud.W, 40), round == 1 ? "You survived 1 round" : $"You survived {round} rounds", small);
        var dir = ZombieDirector.Instance;
        if (dir != null)
            GUI.Label(new Rect(0, r.y + 140, Hud.W, 40), $"Score {(PlayerPoints.Instance != null ? PlayerPoints.Instance.TotalEarned : 0)}     Kills {dir.Kills}     Headshots {dir.Headshots}     Downs {Downs}", small);
        GUI.Label(new Rect(0, r.y + 188, Hud.W, 40), GameSettings.UsingGamepad ? "Press " + GameSettings.PadConfirmName + " to play again" : "Press R to play again", small);
    }
}
