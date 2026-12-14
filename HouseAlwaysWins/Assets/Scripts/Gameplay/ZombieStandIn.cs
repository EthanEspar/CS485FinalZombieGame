using UnityEngine;
using UnityEngine.AI;

// The zombie's body and health: a capsule stand-in, or a real model (CreateFromPrefab), with the team's
// health numbers (Walker 30 HP, Sprinter 45, Thrower 60 in round 1) and a health bar over its head.
// It is an ICardDamageable, so the team's CardProjectile damages it exactly like the team's own ZombieHealth.
// On top of that it works out where the card hit (head or body) and adds the Deep Impact perk's extra damage.
public class ZombieStandIn : MonoBehaviour, ICardDamageable
{
    public string displayName = "Zombie";

    /// The name over the health bar. Walkers and sprinters are both just "Zombie" (their eyes still differ: orange and
    /// red); the thrower and the Pit Boss keep their own names.
    public static string ShownName(CasinoZombie.Kind kind) =>
        kind == CasinoZombie.Kind.Boss ? "Pit Boss" : kind == CasinoZombie.Kind.Thrower ? "Thrower" : "Zombie";
    public float maximumHealth = 30f;
    [Tooltip("A card that passes above this share of the zombie's height is a headshot (0.75 = the top quarter).")]
    [Range(0.5f, 0.95f)] public float headFrom = 0.75f;

    /// True for the Pit Boss: it gets the big bar at the top of the screen, and the Joker and Deep Impact are scaled down for it.
    [HideInInspector] public bool boss;
    public bool IsBoss => boss;
    public float CurrentHealth { get; private set; }
    Collider body;

    /// Round-1 health of each type, as in the team repo.
    public static float BaseHealth(CasinoZombie.Kind kind) =>
        kind == CasinoZombie.Kind.Walker ? 30f : kind == CasinoZombie.Kind.Sprinter ? 45f : kind == CasinoZombie.Kind.Thrower ? 60f : 240f;     // the boss: eight walkers

    /// size: 1 = the team's zombie size (capsule scale 1.3).
    public static GameObject Create(CasinoZombie.Kind kind, Vector3 position, float size, float health)
    {
        string n = ShownName(kind);
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = $"{n} ({health:0} HP)";
        go.transform.localScale = Vector3.one * 1.3f * Mathf.Clamp(size, 0.4f, 2f);
        go.transform.position = position;                            // before the agent is added, so it starts on the NavMesh
        go.GetComponent<Renderer>().material.color = Tint(kind);

        var agent = go.AddComponent<NavMeshAgent>();                 // same numbers as the team's prefabs
        agent.radius = 0.5f; agent.height = 2f; agent.baseOffset = 1f;
        agent.speed = 3.5f; agent.acceleration = 8f; agent.angularSpeed = 120f;

        var z = go.AddComponent<ZombieStandIn>();
        z.displayName = kind == CasinoZombie.Kind.Boss ? "Pit Boss" : n; z.maximumHealth = health; z.CurrentHealth = health;
        z.boss = kind == CasinoZombie.Kind.Boss;
        return go;
    }

    /// Spawns a real zombie model instead of the capsule. The prefab's pivot should be at its feet.
    /// height: how tall the zombie should stand, in metres. The model is measured and scaled to fit, whatever size it
    /// was made at. 0 = don't measure, use prefabScale x size as the scale.
    public static GameObject CreateFromPrefab(GameObject prefab, CasinoZombie.Kind kind, Vector3 floorPoint, float size, float health, float prefabScale = 1f, float height = 0f, float eyeGlow = 0f)
    {
        // The zombie itself is an empty object that the NavMeshAgent moves and turns; the model hangs under it and keeps the
        // turn its prefab was saved with. (The Skeleton Ghost prefabs are saved turned 180 degrees: spawned without that,
        // the skeleton walks backwards.)
        var go = new GameObject($"{kind} ({health:0} HP)");
        go.transform.position = floorPoint;
        var model = Object.Instantiate(prefab, floorPoint, prefab.transform.rotation, go.transform);
        model.name = "Model";
        model.transform.localScale = Vector3.one;
        float modelHeight = MeasureHeight(model);                    // at scale 1
        float scale = height > 0f && modelHeight > 0.001f ? height / modelHeight : prefabScale * Mathf.Clamp(size, 0.4f, 2f);
        model.transform.localScale = Vector3.one * scale;
        float tall = modelHeight > 0.001f ? modelHeight * scale : 1.8f;      // how tall it stands in the world
        foreach (var rb in go.GetComponentsInChildren<Rigidbody>()) { rb.isKinematic = true; rb.useGravity = false; }   // the NavMeshAgent moves it, physics must not
        foreach (var a in go.GetComponentsInChildren<Animator>(true))
        {
            a.gameObject.SetActive(true);
            a.enabled = true;
            a.applyRootMotion = false;
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        if (go.GetComponentInChildren<Collider>() == null)
        {
            var col = go.AddComponent<CapsuleCollider>();
            col.center = Vector3.up * (tall * 0.5f); col.height = tall; col.radius = 0.35f;
        }
        if (kind == CasinoZombie.Kind.Boss) TintModel(model, new Color(0.78f, 0.5f, 0.46f));          // bone stained dark red
        if (eyeGlow > 0f) GlowEyes(model, kind, eyeGlow);
        go.AddComponent<ZombieFootsteps>().stride = kind == CasinoZombie.Kind.Sprinter ? 1.25f : kind == CasinoZombie.Kind.Boss ? 1.1f : 0.8f;
        go.AddComponent<ZombieVoice>();                             // moans while it walks, snarls while it runs and as it swings (2026-12-14)
        go.AddComponent<ZombieGrounding>();                         // the planted foot meets the floor (it floated 12-18 cm before)
        var agent = go.AddComponent<NavMeshAgent>();                 // person-sized, in metres (the zombie object itself isn't scaled)
        agent.radius = kind == CasinoZombie.Kind.Boss ? 0.6f : 0.4f; agent.height = tall; agent.baseOffset = 0f;
        agent.speed = 3.5f; agent.acceleration = 8f; agent.angularSpeed = 120f;
        var z = go.AddComponent<ZombieStandIn>();
        z.displayName = ShownName(kind); z.maximumHealth = health; z.CurrentHealth = health;
        z.boss = kind == CasinoZombie.Kind.Boss;
        return go;
    }

    // Multiplies the colour of every material on the model (each gets its own copy, so the shared ones stay as they are).
    static void TintModel(GameObject model, Color tint)
    {
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.materials;
            foreach (var m in mats)
            {
                if (m == null) continue;
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", m.GetColor("_BaseColor") * tint);
                else if (m.HasProperty("_Color")) m.SetColor("_Color", m.GetColor("_Color") * tint);
            }
            r.materials = mats;
        }
    }

    // ------------------------------------------------------------------ glowing eyes
    /// The eye colour of each type.
    public static Color EyeColor(CasinoZombie.Kind kind) =>
        kind == CasinoZombie.Kind.Walker ? new Color(1f, 0.48f, 0.06f)
        : kind == CasinoZombie.Kind.Sprinter ? new Color(1f, 0.1f, 0.05f)
        : kind == CasinoZombie.Kind.Boss ? new Color(1f, 0.02f, 0.02f)
        : new Color(0.2f, 0.6f, 1f);

    static readonly System.Collections.Generic.Dictionary<(Material, CasinoZombie.Kind), Material> glowMats = new System.Collections.Generic.Dictionary<(Material, CasinoZombie.Kind), Material>();
    static Texture2D eyeMask, humanEyeMask; static bool eyeMaskLooked;

    // Lights the skull's eyeballs. Assets/Resources/ZombieEyeGlow.png is white where the Skeleton Ghost heads keep their
    // eyes on the texture, and it becomes the head material's emission map, tinted per type. One glowing copy of each
    // head material is made per type and shared by every zombie of that type, so it costs nothing per zombie.
    static void GlowEyes(GameObject model, CasinoZombie.Kind kind, float strength)
    {
        // the dealer has real eyeballs with a flare (ZombieEyes); its sockets only keep a faint painted glow, as if lit by them
        bool realEyes = ZombieEyes.Attach(model, kind, strength);
        if (!eyeMaskLooked)
        {
            eyeMaskLooked = true;
            eyeMask = Resources.Load<Texture2D>("ZombieEyeGlow");
            humanEyeMask = Resources.Load<Texture2D>("ZombieEyeGlow_Human");   // the realistic zombie's eyes (Dec 6)
        }
        foreach (var r in model.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials; bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                var m = mats[i];
                if (m == null) continue;
                // the old skull heads ("Head...") and the realistic zombie's skin ("M_Zombie_Skin...") each have their own eye mask
                var mask = m.name.StartsWith("Head") ? eyeMask : m.name.StartsWith("M_Zombie_Bone") || m.name.StartsWith("M_Zombie_Skin") ? humanEyeMask : null;
                if (mask == null) continue;
                if (!glowMats.TryGetValue((m, kind), out var glow) || glow == null)
                {
                    glow = new Material(m) { name = m.name + " (" + kind + " eyes)" };
                    glow.SetTexture("_EmissionMap", mask);
                    glow.SetColor("_EmissionColor", EyeColor(kind) * (realEyes && !m.name.StartsWith("Head") ? 0.1f : strength));
                    glow.EnableKeyword("_EMISSION");
                    glow.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    glowMats[(m, kind)] = glow;
                }
                mats[i] = glow; changed = true;
            }
            if (changed) r.sharedMaterials = mats;
        }
    }

    // How tall a freshly spawned model is, from its feet (the pivot) to the top of its collider, or of its meshes if it has none.
    static float MeasureHeight(GameObject go)
    {
        float baseY = go.transform.position.y, top = float.MinValue;
        foreach (var c in go.GetComponentsInChildren<Collider>())
        {
            if (c.isTrigger) continue;
            float y;
            if (c is CapsuleCollider cap) y = cap.transform.TransformPoint(cap.center).y + Mathf.Max(cap.height * 0.5f, cap.radius) * Mathf.Abs(cap.transform.lossyScale.y);
            else if (c is BoxCollider box) y = box.transform.TransformPoint(box.center).y + box.size.y * 0.5f * Mathf.Abs(box.transform.lossyScale.y);
            else continue;
            top = Mathf.Max(top, y);
        }
        if (top == float.MinValue)
            foreach (var r in go.GetComponentsInChildren<Renderer>()) top = Mathf.Max(top, r.bounds.max.y);
        return top == float.MinValue ? 0f : top - baseY;
    }

    public static Color Tint(CasinoZombie.Kind kind) =>
        kind == CasinoZombie.Kind.Walker ? new Color(0.36f, 0.44f, 0.32f)
        : kind == CasinoZombie.Kind.Sprinter ? new Color(0.55f, 0.22f, 0.18f)
        : kind == CasinoZombie.Kind.Boss ? new Color(0.5f, 0.12f, 0.1f)
        : new Color(0.38f, 0.33f, 0.52f);

    void Awake() { CurrentHealth = maximumHealth; }

    // ------------------------------------------------------------------ health bar
    // A thin red bar over the zombie's head with its name above it. It shows for the zombie under the crosshair
    // and for a few seconds on any zombie that was just hurt.
    const float BarSeconds = 3f;            // how long the bar stays after a hit
    const float BarRange = 45f;             // no bars beyond this many metres
    static readonly Color BarRed = new Color(0.8f, 0.1f, 0.07f), BarBack = new Color(0f, 0f, 0f, 0.6f), BarLost = new Color(1f, 1f, 1f, 0.85f);
    static GUIStyle nameStyle;
    static int aimFrame = -1; static ZombieStandIn aimedAt;
    float shownUntil, lostFrom, lostAt;     // lostFrom: the health share before the last hit (drawn white for a moment)

    static ZombieStandIn AimedAt(Camera cam)
    {
        if (aimFrame == Time.frameCount) return aimedAt;
        aimFrame = Time.frameCount; aimedAt = null;
        int mask = ~0;
        foreach (var n in new[] { "PlayerClip", "Interact", "Projectile" }) { int l = LayerMask.NameToLayer(n); if (l >= 0) mask &= ~(1 << l); }
        var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
        if (Physics.SphereCast(ray, 0.12f, out var hit, BarRange, mask, QueryTriggerInteraction.Ignore))
            aimedAt = hit.collider.GetComponentInParent<ZombieStandIn>();
        return aimedAt;
    }

    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint || CurrentHealth <= 0f || GameSettings.MenuOpen) return;
        if (boss) { DrawBossBar(); return; }
        var cam = Camera.main;
        if (cam == null) return;
        if (AimedAt(cam) == this) shownUntil = Mathf.Max(shownUntil, Time.time + 0.6f);
        float left = shownUntil - Time.time;
        if (left <= 0f) return;

        if (body == null) body = GetComponentInChildren<Collider>();
        Vector3 head = body != null ? new Vector3(body.bounds.center.x, body.bounds.max.y, body.bounds.center.z) : transform.position + Vector3.up * 1.8f;
        Vector3 sp = cam.WorldToScreenPoint(head + Vector3.up * 0.22f);
        if (sp.z <= 0.3f || sp.z > BarRange) return;

        float k = Screen.height / 1080f, a = Mathf.Clamp01(left / 0.4f);
        float w = 96f * k, h = Mathf.Max(3f, 5f * k);
        float x = Mathf.Round(sp.x - w * 0.5f), y = Mathf.Round(Screen.height - sp.y - h);
        float share = Mathf.Clamp01(CurrentHealth / Mathf.Max(0.01f, maximumHealth));
        var old = GUI.color;
        GUI.color = new Color(BarBack.r, BarBack.g, BarBack.b, BarBack.a * a);
        GUI.DrawTexture(new Rect(x - 1f, y - 1f, w + 2f, h + 2f), Texture2D.whiteTexture);
        float flash = 1f - Mathf.Clamp01((Time.time - lostAt) / 0.35f);                 // what the last hit took, fading out
        if (flash > 0f && lostFrom > share)
        {
            GUI.color = new Color(BarLost.r, BarLost.g, BarLost.b, BarLost.a * a * flash);
            GUI.DrawTexture(new Rect(x + w * share, y, w * (lostFrom - share), h), Texture2D.whiteTexture);
        }
        GUI.color = new Color(BarRed.r, BarRed.g, BarRed.b, a);
        GUI.DrawTexture(new Rect(x, y, Mathf.Max(1f, w * share), h), Texture2D.whiteTexture);
        GUI.color = old;

        if (nameStyle == null)
        {
            nameStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerLeft, fontStyle = FontStyle.Bold, wordWrap = false };
            nameStyle.normal.textColor = Color.white;
        }
        nameStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(12f * k));
        Hud.Shadowed(new Rect(x - 1f, y - 22f * k - 2f, w * 2f, 22f * k), displayName.ToUpperInvariant(), nameStyle, new Color(0.95f, 0.93f, 0.9f), a);
    }

    // The boss's bar: wide, at the top of the screen, from the moment it arrives until it dies.
    static GUIStyle bossName;
    void DrawBossBar()
    {
        if (GameIntro.Playing) return;
        float k = Screen.height / 1080f;
        float w = Mathf.Min(Screen.width * 0.46f, 760f * k), h = Mathf.Max(8f, 18f * k);
        float x = Mathf.Round((Screen.width - w) * 0.5f), y = Mathf.Round(64f * k);
        float share = Mathf.Clamp01(CurrentHealth / Mathf.Max(0.01f, maximumHealth));
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.7f);
        GUI.DrawTexture(new Rect(x - 3f, y - 3f, w + 6f, h + 6f), Texture2D.whiteTexture);
        float flash = 1f - Mathf.Clamp01((Time.time - lostAt) / 0.4f);
        if (flash > 0f && lostFrom > share)
        {
            GUI.color = new Color(1f, 1f, 1f, 0.9f * flash);
            GUI.DrawTexture(new Rect(x + w * share, y, w * (lostFrom - share), h), Texture2D.whiteTexture);
        }
        GUI.color = new Color(0.62f, 0.05f, 0.04f, 1f);
        GUI.DrawTexture(new Rect(x, y, Mathf.Max(1f, w * share), h), Texture2D.whiteTexture);
        GUI.color = old;
        if (bossName == null)
        {
            bossName = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, wordWrap = false, fontStyle = FontStyle.Bold };
            if (Hud.Display != null) bossName.font = Hud.Display;
        }
        bossName.fontSize = Mathf.Max(14, Mathf.RoundToInt(34f * k));
        Hud.Shadowed(new Rect(x, y - 44f * k, w, 44f * k), displayName.ToUpperInvariant(), bossName, new Color(0.92f, 0.86f, 0.78f));
    }

    /// Called by the team's CardProjectile when a card hits (and by anything else that hurts zombies).
    public void TakeDamage(float amount)
    {
        if (CurrentHealth <= 0f) return;
        bool head = false;
        var card = ThrownCardTag.Nearest(transform.position, 3f);
        if (card != null)
        {
            head = HitHeight(card) >= headFrom;
            // A headshot multiplies the card's damage. Not a Joker's: that already takes half the zombie's health.
            if (head && ZombieDirector.Instance != null && card.name != "Joker") amount *= Mathf.Max(1f, ZombieDirector.Instance.headshotDamage + PowerUps.HeadshotBonus);
            // The boss counts as eight walkers' worth of health for these two, so they stay a bonus and don't melt it.
            if (PlayerPerks.Has(Perk.DeepImpact)) amount += (boss ? maximumHealth / 8f : maximumHealth) * PlayerPerks.Instance.deepImpactShare;
            if (boss && card.name == "Joker") amount = Mathf.Min(amount, maximumHealth * 0.06f);     // a Joker takes half a normal zombie's health, not half the boss's
        }
        Apply(amount, head);
        if (PowerUps.SplashShare > 0f) Splash(amount * PowerUps.SplashShare);       // the Splash power-up
    }

    // Hurts the zombies standing near this one. A splash never causes another splash.
    void Splash(float amount)
    {
        var d = ZombieDirector.Instance;
        if (d == null || amount <= 0f) return;
        Vector3 here = transform.position;
        var near = new System.Collections.Generic.List<ZombieStandIn>();         // collected first: a kill removes the zombie from the director's list
        foreach (var other in d.Zombies)
        {
            if (other == null || other.gameObject == gameObject || !other.IsAlive) continue;
            if ((other.transform.position - here).sqrMagnitude > PowerUps.SplashRadius * PowerUps.SplashRadius) continue;
            var hit = other.GetComponent<ZombieStandIn>();
            if (hit != null && hit.CurrentHealth > 0f) near.Add(hit);
        }
        foreach (var hit in near) if (hit != null && hit.CurrentHealth > 0f) hit.Apply(amount, false);
    }

    /// Gives a zombie that the director took away and brought back the health it had left, so walking away from a
    /// wounded zombie doesn't heal it.
    public void RestoreHealth(float health)
    {
        CurrentHealth = Mathf.Clamp(health, 1f, maximumHealth);
    }

    /// Kills the zombie outright (the editor's F2 test key).
    public void Kill() { Apply(CurrentHealth + 1f, false); }

    void Apply(float amount, bool head)
    {
        lostFrom = Mathf.Clamp01(CurrentHealth / Mathf.Max(0.01f, maximumHealth)); lostAt = Time.time;
        CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
        shownUntil = Time.time + BarSeconds;
        if (CurrentHealth > 0f) return;
        var z = GetComponent<CasinoZombie>();
        if (z != null) z.killedByHeadshot = head;
        if (z != null && z.Die()) return;
        Destroy(gameObject);
    }

    // Where along the zombie's height the card's flight line passes it: 0 = feet, 1 = top of the head.
    float HitHeight(ThrownCardTag card)
    {
        // The body's real bottom and height, from its collider. That is right for the capsule (pivot in the middle)
        // and for a zombie model (pivot at the feet, any scale).
        float bottom, height;
        if (body == null) body = GetComponentInChildren<Collider>();
        if (body != null) { bottom = body.bounds.min.y; height = body.bounds.size.y; }
        else { float half = transform.lossyScale.y; bottom = transform.position.y - half; height = 2f * half; }     // a Unity capsule is 2 units tall
        Vector3 p = card.transform.position, d = card.Direction;
        Vector3 to = transform.position - p;
        float flat = d.x * d.x + d.z * d.z;
        float t = flat > 1e-4f ? (to.x * d.x + to.z * d.z) / flat : 0f;   // where the line is closest to the zombie's centre line
        float y = p.y + d.y * t;
        return Mathf.Clamp01((y - bottom) / Mathf.Max(0.01f, height));
    }
}
