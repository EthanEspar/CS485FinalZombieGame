using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/* Card power-ups: after every round you pick one of three (after a boss round, two picks).
   The idea is Ameen's (ModifierManager, team repo branch "test"); this version is built so the team's card scripts
   (ThrowingCard, CardProjectile) stay exactly as they are. It works through the weapon's public damage multiplier,
   the throw cooldown, the thrown-card list (ThrownCardTag) and the zombies' own damage code.

       Sharp Edges   +20% card damage                          (up to 5)
       Quick Hands   +15% throw rate                           (up to 4)
       Twin Cards    each throw sends a second card (then a third)   (up to 2)
       Heat Seeker   cards bend toward the nearest zombie      (up to 3)
       Splash        a hit also hurts zombies within 3 m (40% of it, +20% a level)   (up to 3)
       Headhunter    +0.5 on the headshot multiplier           (up to 3)
       Thick Skin    +25 health                                (up to 4)
       Second Wind   health comes back 30% faster              (up to 3)
       High Roller   +20% points for kills                     (up to 3)

   Pick with 1, 2, 3 (D-pad left, up, right on a controller). The offer waits until you choose, even into the next round.
   Nothing has to be added to the scene: this makes itself when the game starts. */
public class PowerUps : MonoBehaviour
{
    public enum Id { SharpEdges, QuickHands, TwinCards, HeatSeeker, Splash, Headhunter, ThickSkin, SecondWind, HighRoller }

    struct Def { public string name, text; public int max; }
    static readonly Dictionary<Id, Def> defs = new Dictionary<Id, Def>
    {
        { Id.SharpEdges, new Def { name = "SHARP EDGES",  text = "+20% card damage",                      max = 5 } },
        { Id.QuickHands, new Def { name = "QUICK HANDS",  text = "+15% throw rate",                       max = 4 } },
        { Id.TwinCards,  new Def { name = "TWIN CARDS",   text = "Each throw sends an extra card",        max = 2 } },
        { Id.HeatSeeker, new Def { name = "HEAT SEEKER",  text = "Cards bend toward zombies",             max = 3 } },
        { Id.Splash,     new Def { name = "SPLASH",       text = "Hits also hurt zombies nearby",         max = 3 } },
        { Id.Headhunter, new Def { name = "HEADHUNTER",   text = "Headshots hit even harder",             max = 3 } },
        { Id.ThickSkin,  new Def { name = "THICK SKIN",   text = "+25 health",                            max = 4 } },
        { Id.SecondWind, new Def { name = "SECOND WIND",  text = "Health comes back 30% faster",          max = 3 } },
        { Id.HighRoller, new Def { name = "HIGH ROLLER",  text = "+20% points for kills",                 max = 3 } },
    };

    public static PowerUps Instance { get; private set; }
    /// Raised whenever a power-up is picked or the game starts over.
    public static event System.Action Changed;

    static readonly int[] levels = new int[System.Enum.GetValues(typeof(Id)).Length];
    public static int Level(Id id) => levels[(int)id];

    // ---- what the power-ups add up to (1 or 0 with none picked)
    public static float DamageMultiplier => 1f + 0.20f * Level(Id.SharpEdges);
    public static float ThrowRate => 1f + 0.15f * Level(Id.QuickHands);
    public static float HeadshotBonus => 0.5f * Level(Id.Headhunter);
    public static float HealthBonus => 25f * Level(Id.ThickSkin);
    public static float RegenMultiplier => 1f + 0.30f * Level(Id.SecondWind);
    public static float PointsMultiplier => 1f + 0.20f * Level(Id.HighRoller);
    public static float SplashShare => Level(Id.Splash) > 0 ? 0.2f + 0.2f * Level(Id.Splash) : 0f;
    public const float SplashRadius = 3f;

    [Tooltip("How long after a round is cleared the picker waits before it appears.")]
    public float showAfter = 1.5f;

    int pending;                    // picks still to make
    Id[] offer;                     // the three being shown (null = none)
    float offerAt;                  // when the picker starts to show
    float shownAt;                  // when it appeared, for the fade-in
    ZombieDirector hooked;
    GUIStyle title, nameStyle, textStyle, keyStyle, small;
    static readonly Color gold = new Color(1f, 0.82f, 0.38f), panel = new Color(0.05f, 0.03f, 0.03f, 0.9f);

    // how the team's weapon is reached (it is never edited)
    static FieldInfo fPrefab, fForce, fArt, fThrowPoint, fDamage, fArtwork;
    static bool looked;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; looked = false; System.Array.Clear(levels, 0, levels.Length); Changed = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Instance != null) return;
        var go = new GameObject("Power-ups (made at run time)");
        DontDestroyOnLoad(go);
        go.AddComponent<PowerUps>();
    }

    void Awake() { Instance = this; }
    void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }
    void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; Unhook(); }

    // "Play again" loads the scene afresh: a new game
    void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        System.Array.Clear(levels, 0, levels.Length);
        pending = 0; offer = null;
        Unhook();
        Changed?.Invoke();
    }

    void Unhook() { if (hooked != null) hooked.RoundCleared -= OnRoundCleared; hooked = null; }

    void OnRoundCleared(int round)
    {
        var d = ZombieDirector.Instance;
        pending += d != null && d.IsBossRound(round) ? 2 : 1;
        if (offer == null) offerAt = Time.time + showAfter;
    }

    void Update()
    {
        var d = ZombieDirector.Instance;
        if (d != hooked)
        {
            Unhook();
            hooked = d;
            if (hooked != null) hooked.RoundCleared += OnRoundCleared;
        }
        if (pending <= 0) return;
        if (offer == null)
        {
            if (Time.time >= offerAt) { offer = Roll(); shownAt = Time.time; }
            return;
        }
        if (GameSettings.MenuOpen) return;
        var hp = PlayerHealth.Instance;
        if (hp != null && hp.IsDead) return;
        int pick = -1;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame) pick = 0;
            else if (kb.digit2Key.wasPressedThisFrame) pick = 1;
            else if (kb.digit3Key.wasPressedThisFrame) pick = 2;
        }
        var pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame) pick = 0;
            else if (pad.dpad.up.wasPressedThisFrame) pick = 1;
            else if (pad.dpad.right.wasPressedThisFrame) pick = 2;
        }
        if (pick >= 0 && pick < offer.Length && Time.time - shownAt > 0.25f) Choose(offer[pick]);
    }

    // three different power-ups that aren't maxed out yet
    Id[] Roll()
    {
        var pool = new List<Id>();
        foreach (var kv in defs) if (Level(kv.Key) < kv.Value.max) pool.Add(kv.Key);
        for (int i = pool.Count - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (pool[i], pool[j]) = (pool[j], pool[i]); }
        int n = Mathf.Min(3, pool.Count);
        if (n == 0) { pending = 0; return null; }              // everything is maxed out
        return pool.GetRange(0, n).ToArray();
    }

    void Choose(Id id)
    {
        levels[(int)id]++;
        pending--;
        offer = null;
        offerAt = Time.time + 0.5f;
        Changed?.Invoke();
        HudToast.Show(defs[id].name + "  " + levels[(int)id] + "/" + defs[id].max, 3f);
    }

    // ---------------------------------------------------------------- the cards
    // Called by CardWeaponBridge each time the team's weapon throws a card.
    public static void CardThrown(ThrowingCard weapon, ThrowingCard.Card card, Transform eye)
    {
        if (weapon == null) return;
        if (!looked) Look();
        var tags = ThrownCardTag.Active;
        ThrownCardTag last = null;
        for (int i = tags.Count - 1; i >= 0; i--) if (tags[i] != null && tags[i].name == card.CardName) { last = tags[i]; break; }
        if (last == null) return;

        int seek = Level(Id.HeatSeeker);
        if (seek > 0) Seek(last.gameObject, seek);

        int twins = Level(Id.TwinCards);
        if (twins <= 0 || fPrefab == null || fForce == null || eye == null) return;
        var original = last.GetComponent<CardProjectile>();
        var prefab = fPrefab.GetValue(weapon) as CardProjectile;
        if (original == null || prefab == null || fDamage == null) return;
        float damage = (float)fDamage.GetValue(original);
        float force = (float)fForce.GetValue(weapon);
        Sprite art = CardVisual.SpriteFor(weapon, card);
        var from = last.transform.position;
        for (int i = 1; i <= twins; i++)
        {
            float angle = (i == 1 ? 7f : -7f);                     // the extra cards fan out either side of the aim
            Vector3 dir = Quaternion.AngleAxis(angle, eye.up) * eye.forward;
            var extra = Object.Instantiate(prefab, from, Quaternion.LookRotation(dir));
            extra.gameObject.SetActive(true);
            extra.Initialize(card, damage, dir, force, weapon.transform, art);
            CardVisual.Relight(extra.gameObject, art);                 // a lit card like the first one
            if (seek > 0) Seek(extra.gameObject, seek);
        }
    }

    static void Look()
    {
        looked = true;
        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        fPrefab = typeof(ThrowingCard).GetField("cardPrefab", any);
        fForce = typeof(ThrowingCard).GetField("throwForce", any);
        fArtwork = typeof(ThrowingCard).GetField("artworkLibrary", any);
        fThrowPoint = typeof(ThrowingCard).GetField("throwPoint", any);
        fDamage = typeof(CardProjectile).GetField("damage", any);
        fArt = typeof(CardProjectile).GetField("artwork", any);
    }

    static Sprite ArtFor(ThrowingCard weapon, ThrowingCard.Card card)
    {
        var lib = fArtwork.GetValue(weapon) as CardArtworkLibrary;
        return lib != null ? lib.GetSprite(card.suit, card.rank) : null;
    }

    static void Seek(GameObject card, int level)
    {
        var s = card.GetComponent<HeatSeekingCard>();
        if (s == null) s = card.AddComponent<HeatSeekingCard>();
        s.turnDegreesPerSecond = 70f + 70f * level;
    }

    // ---------------------------------------------------------------- the picker
    void OnGUI()
    {
        if (offer == null || pending <= 0 || GameSettings.MenuOpen) return;
        var hp = PlayerHealth.Instance;
        if (hp != null && hp.IsDead) return;
        if (Event.current.type != EventType.Repaint) return;
        if (title == null)
        {
            title = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
            nameStyle = new GUIStyle(title); textStyle = new GUIStyle(title) { wordWrap = true, fontStyle = FontStyle.Bold };
            keyStyle = new GUIStyle(title); small = new GUIStyle(title);
            if (Hud.Display != null) { title.font = Hud.Display; nameStyle.font = Hud.Display; keyStyle.font = Hud.Display; }
            else { title.fontStyle = nameStyle.fontStyle = keyStyle.fontStyle = FontStyle.Bold; }
        }
        float k = Screen.height / 1080f;
        float fade = Mathf.SmoothStep(0f, 1f, (Time.time - shownAt) / 0.35f);
        float cw = 300f * k, ch = 150f * k, gap = 18f * k;
        float total = offer.Length * cw + (offer.Length - 1) * gap;
        float x0 = (Screen.width - total) * 0.5f, y0 = Screen.height * 0.64f;

        title.fontSize = Mathf.Max(14, Mathf.RoundToInt(36f * k));
        string head = pending > 1 ? "CHOOSE A POWER-UP   (" + pending + " to pick)" : "CHOOSE A POWER-UP";
        Hud.Shadowed(new Rect(x0, y0 - 52f * k, total, 46f * k), head, title, gold, fade);

        var old = GUI.color;
        bool pad = GameSettings.UsingGamepad;
        string[] keys = pad ? new[] { "LEFT", "UP", "RIGHT" } : new[] { "1", "2", "3" };
        for (int i = 0; i < offer.Length; i++)
        {
            var def = defs[offer[i]];
            int lv = Level(offer[i]);
            var r = new Rect(x0 + i * (cw + gap), y0, cw, ch);
            GUI.color = new Color(panel.r, panel.g, panel.b, panel.a * fade);
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = new Color(gold.r, gold.g, gold.b, fade);
            float b = Mathf.Max(2f, 3f * k);                         // the same gold border as the perk icons
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, b), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.yMax - b, r.width, b), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, b, r.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.xMax - b, r.y, b, r.height), Texture2D.whiteTexture);
            GUI.color = old;

            keyStyle.fontSize = Mathf.Max(11, Mathf.RoundToInt((pad ? 22f : 30f) * k));
            Hud.Shadowed(new Rect(r.x, r.y + 6f * k, r.width, 38f * k), keys[i], keyStyle, gold, fade);
            nameStyle.fontSize = Mathf.Max(12, Mathf.RoundToInt(34f * k));
            Hud.Shadowed(new Rect(r.x, r.y + 44f * k, r.width, 40f * k), def.name, nameStyle, Color.white, fade);
            textStyle.fontSize = Mathf.Max(10, Mathf.RoundToInt(19f * k));
            Hud.Shadowed(new Rect(r.x + 14f * k, r.y + 86f * k, r.width - 28f * k, 34f * k), def.text, textStyle, new Color(0.92f, 0.88f, 0.8f), fade);
            small.fontSize = Mathf.Max(9, Mathf.RoundToInt(16f * k));
            string lvl = lv > 0 ? "Level " + lv + " > " + (lv + 1) : "New";
            Hud.Shadowed(new Rect(r.x, r.yMax - 28f * k, r.width, 24f * k), lvl, small, new Color(0.75f, 0.7f, 0.62f), fade);
        }
    }
}

// Bends a thrown card's flight toward the nearest zombie in front of it. Added by PowerUps when Heat Seeker is picked.
public class HeatSeekingCard : MonoBehaviour
{
    public float turnDegreesPerSecond = 140f;
    public float range = 20f;
    public float coneDegrees = 40f;
    Rigidbody body;
    CasinoZombie target;

    void Awake() { body = GetComponent<Rigidbody>(); }

    void FixedUpdate()
    {
        if (body == null) return;
        Vector3 v = body.linearVelocity;
        float speed = v.magnitude;
        if (speed < 0.5f) return;
        if (target == null || !target.IsAlive) target = Find(v / speed);
        if (target == null) return;
        Vector3 to = target.AimPoint - transform.position;
        body.linearVelocity = Vector3.RotateTowards(v, to, turnDegreesPerSecond * Mathf.Deg2Rad * Time.fixedDeltaTime, 0f);
    }

    CasinoZombie Find(Vector3 forward)
    {
        var d = ZombieDirector.Instance;
        if (d == null) return null;
        CasinoZombie best = null; float bestAngle = coneDegrees;
        foreach (var z in d.Zombies)
        {
            if (z == null || !z.IsAlive || z.state == CasinoZombie.State.ToBarrier || z.state == CasinoZombie.State.Tearing) continue;
            Vector3 to = z.AimPoint - transform.position;
            if (to.magnitude > range) continue;
            float a = Vector3.Angle(forward, to);
            if (a < bestAngle) { bestAngle = a; best = z; }
        }
        return best;
    }
}
