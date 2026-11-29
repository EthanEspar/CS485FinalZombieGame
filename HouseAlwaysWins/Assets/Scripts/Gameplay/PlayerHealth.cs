using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// The player's health. Put it on the player (the setup menu does).
// after 3 seconds without being hit (5 if you were hit a lot), and going down costs you every perk.
// With a Medic self-revive you get back up on half health; without one the game is over.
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
    [Tooltip("Seconds on the floor before a self-revive gets you up.")]
    public float reviveSeconds = 1.8f;
    [Tooltip("Seconds zombies can't hurt you after getting up.")]
    public float safeAfterRevive = 2f;

    public float Health { get; private set; }
    public bool IsDown { get; private set; }
    public bool IsDead { get; private set; }
    public float MaxHealth => baseHealth + (PlayerPerks.Has(Perk.Jugger) ? PlayerPerks.Instance.juggerHealthBonus : 0f);
    /// Zombies check this before they hit.
    public bool CanBeHit => !IsDown && !IsDead && Time.time >= safeUntil;
    /// False while down or dead: no throwing, no moving.
    public bool CanAct => !IsDown && !IsDead;

    float lastHit = -99f, safeUntil, reviveAt, flash;
    readonly System.Collections.Generic.List<float> hitTimes = new System.Collections.Generic.List<float>();
    bool hadJugger;
    FirstPersonController mover;
    GUIStyle big, small, bigShadow, hp;
    float trail = 1f;

    void Awake()
    {
        Instance = this;
        Health = baseHealth;
        mover = GetComponent<FirstPersonController>();
    }

    void Start()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed += OnPerksChanged;
    }

    void OnDestroy()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed -= OnPerksChanged;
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
        Health = 0f;
        var perks = PlayerPerks.Instance;
        bool revive = perks != null && perks.UseSelfRevive();
        if (perks != null) perks.LoseAll();
        if (mover != null) mover.enabled = false;
        if (revive)
        {
            IsDown = true; reviveAt = Time.time + reviveSeconds;
            HudToast.Show("SELF-REVIVE", reviveSeconds + 0.5f);
        }
        else IsDead = true;
    }

    void Update()
    {
        flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 2.5f);

        if (IsDead)
        {
            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) Restart();
            return;
        }
        if (IsDown)
        {
            if (Time.time < reviveAt) return;
            IsDown = false;
            Health = MaxHealth * 0.5f;
            safeUntil = Time.time + safeAfterRevive;
            lastHit = Time.time; hitTimes.Clear();
            if (mover != null) mover.enabled = true;
            return;
        }

        float wait = hitTimes.Count >= hurtThreshold ? regenDelayHurt : regenDelay;
        if (Health < MaxHealth && Time.time - lastHit >= wait)
        {
            float rate = regenRate * (PlayerPerks.Has(Perk.Medic) ? PlayerPerks.Instance.medicRegen : 1f);
            Health = Mathf.Min(MaxHealth, Health + rate * Time.deltaTime);
        }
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
        var old = GUI.color;
        // the screen reddens as health drops, and flashes on a hit
        float hurt = Mathf.Clamp01(1f - Health / Mathf.Max(1f, MaxHealth));
        float a = IsDead ? 0.55f : Mathf.Clamp01(hurt * 0.38f + flash * 0.25f);
        if (a > 0.01f) { GUI.color = new Color(0.45f, 0f, 0f, a); GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture); }

        // health: a thin white bar with the number above its right end, beside the round number
        float w = Hud.BarWidth, bh = 7f, x = Hud.ColumnX, y = Screen.height - 60f;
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
        var r = new Rect(0, Screen.height * 0.32f, Screen.width, 90);
        GUI.Label(new Rect(r.x + 3, r.y + 3, r.width, r.height), "GAME OVER", bigShadow);
        GUI.Label(r, "GAME OVER", big);
        GUI.Label(new Rect(0, r.y + 100, Screen.width, 40), round == 1 ? "You survived 1 round" : $"You survived {round} rounds", small);
        GUI.Label(new Rect(0, r.y + 144, Screen.width, 40), "Press R to play again", small);
    }
}
