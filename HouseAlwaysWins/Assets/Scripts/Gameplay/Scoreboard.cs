using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/* The scoreboard: hold Tab (Create or the touchpad on a controller) to see how the game is going.

   Top: the round and how long the game has run. Middle: Score, Kills, Downs and Headshots.
       Score      every point earned this game, spent or not (PlayerPoints.TotalEarned)
       Kills      zombies killed, Headshots how many of those were headshots (ZombieDirector)
       Downs      times the player has gone down (PlayerHealth)
   Bottom: the slot machine parts. Each one is a black shape until it is picked up, then it fills in.
   The pictures are Assets/Resources/QuestIcons/Part_<part name>.png (made by tools/texture_gen/gen_quest_icons.py);
   a part without a picture shows as a "?" tile with its name.

   Nothing has to be added to the scene: this makes itself when the game starts. */
public class Scoreboard : MonoBehaviour
{
    static Scoreboard instance;

    [Tooltip("How quickly the board fades in and out.")]
    public float fadeSeconds = 0.12f;
    [Tooltip("How long a part takes to fill in with colour after it is picked up.")]
    public float fillSeconds = 0.8f;

    static readonly Color gold = new Color(1f, 0.82f, 0.38f), panel = new Color(0.05f, 0.03f, 0.03f, 0.88f);

    SlotMachineQuest quest; float nextLook;
    readonly Dictionary<QuestPart, float> foundAt = new Dictionary<QuestPart, float>();
    readonly Dictionary<string, Texture2D> icons = new Dictionary<string, Texture2D>();
    GUIStyle title, head, value, label, small;
    float shown, startedAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("Scoreboard (made at run time)");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<Scoreboard>();
    }

    void Start() { startedAt = Time.time; }
    void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }
    void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }
    // "Play again" loads the scene afresh: a new game, so the clock and the parts start over
    void OnSceneLoaded(Scene s, LoadSceneMode m) { startedAt = Time.time; quest = null; nextLook = 0f; foundAt.Clear(); shown = 0f; }

    void Update()
    {
        bool want = GameSettings.ScoreboardHeld && !GameSettings.MenuOpen && !GameIntro.Playing;
        shown = Mathf.MoveTowards(shown, want ? 1f : 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeSeconds));

        if (quest == null && Time.time >= nextLook) { quest = FindAnyObjectByType<SlotMachineQuest>(); nextLook = Time.time + 2f; }
        // note when each part was picked up, so it can fill in over a moment even if the board is opened later
        if (quest != null && quest.parts != null)
            foreach (var p in quest.parts)
                if (p != null && quest.Has(p) && !foundAt.ContainsKey(p)) foundAt[p] = Time.time;
    }

    Texture2D Icon(string partName)
    {
        if (!icons.TryGetValue(partName, out var t))
            icons[partName] = t = Resources.Load<Texture2D>("QuestIcons/Part_" + partName.Trim().ToLowerInvariant().Replace(' ', '_'));
        return t;
    }

    void OnGUI()
    {
        if (shown <= 0.01f || PlayerHealth.Instance == null) return;       // only in the game itself
        if (title == null)
        {
            title = new GUIStyle(GUI.skin.label) { fontSize = 44, alignment = TextAnchor.MiddleLeft };
            head = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
            value = new GUIStyle(GUI.skin.label) { fontSize = 46, alignment = TextAnchor.MiddleCenter };
            label = new GUIStyle(GUI.skin.label) { fontSize = 22, alignment = TextAnchor.MiddleCenter };
            small = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleRight };
            foreach (var s in new[] { title, head, value, label, small })
                if (Hud.Display != null) s.font = Hud.Display; else s.fontStyle = FontStyle.Bold;
        }

        // drawn for a 1080-high screen and scaled to fit, so it looks the same at any resolution
        GUI.depth = -50;                                        // on top of the rest of the HUD
        var oldMatrix = GUI.matrix; var old = GUI.color;
        float scale = Screen.height / 1080f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));
        float sw = Screen.width / scale, sh = 1080f, a = shown;

        Box(new Rect(0, 0, sw, sh), new Color(0f, 0f, 0f, 0.5f * a));

        float w = Mathf.Min(1180f, sw - 80f), x = (sw - w) * 0.5f, y = 150f;

        // ---------------------------------------------------------------- top: the game, the round, the time
        var dir = ZombieDirector.Instance;
        int round = dir != null ? dir.Round : 0;
        Hud.Shadowed(new Rect(x, y, w, 60f), "HOUSE ALWAYS WINS", title, gold, a);
        int secs = Mathf.FloorToInt(Time.time - startedAt);
        string time = secs >= 3600 ? $"{secs / 3600}:{secs / 60 % 60:00}:{secs % 60:00}" : $"{secs / 60}:{secs % 60:00}";
        Hud.Shadowed(new Rect(x, y + 6f, w, 50f), (round > 0 ? "ROUND " + round + "      " : "") + time, small, Color.white, a);
        y += 74f;

        // ---------------------------------------------------------------- middle: the four numbers
        var points = PlayerPoints.Instance; var health = PlayerHealth.Instance;
        Box(new Rect(x, y, w, 178f), new Color(panel.r, panel.g, panel.b, panel.a * a));
        Box(new Rect(x, y, w, 3f), new Color(gold.r, gold.g, gold.b, a));
        Box(new Rect(x, y + 175f, w, 3f), new Color(gold.r, gold.g, gold.b, a));
        string[] names = { "SCORE", "KILLS", "DOWNS", "HEADSHOTS" };
        int[] numbers = { points != null ? points.TotalEarned : 0, dir != null ? dir.Kills : 0, health != null ? health.Downs : 0, dir != null ? dir.Headshots : 0 };
        float cw = w / names.Length;
        for (int i = 0; i < names.Length; i++)
        {
            var c = new Rect(x + cw * i, y, cw, 178f);
            if (i > 0) Box(new Rect(c.x, y + 28f, 2f, 122f), new Color(gold.r, gold.g, gold.b, 0.25f * a));
            Hud.Shadowed(new Rect(c.x, y + 22f, cw, 34f), names[i], head, gold, a);
            Hud.Shadowed(new Rect(c.x, y + 68f, cw, 80f), numbers[i].ToString(), value, Color.white, a);
        }
        y += 178f + 46f;

        // ---------------------------------------------------------------- bottom: the slot machine parts
        if (quest != null && quest.parts != null && quest.parts.Length > 0)
        {
            int n = quest.parts.Length, have = 0;
            foreach (var p in quest.parts) if (quest.Has(p)) have++;
            string caption = quest.IsBuilt ? "SLOT MACHINE REBUILT" : have >= n ? "SLOT MACHINE PARTS      ALL FOUND" : $"SLOT MACHINE PARTS      {have} / {n}";
            Hud.Shadowed(new Rect(x, y, w, 34f), caption, head, gold, a);
            y += 48f;

            const float tile = 190f, gap = 34f;
            float tx = (sw - (n * tile + (n - 1) * gap)) * 0.5f;
            for (int i = 0; i < n; i++, tx += tile + gap)
            {
                var p = quest.parts[i];
                if (p == null) continue;
                // 0 = not found (a black shape), 1 = found (in colour)
                float fill = foundAt.TryGetValue(p, out float at) ? Mathf.Clamp01((Time.time - at) / Mathf.Max(0.01f, fillSeconds)) : 0f;
                var t = new Rect(tx, y, tile, tile);
                Box(t, new Color(panel.r, panel.g, panel.b, panel.a * a));
                Frame(t, 3f, new Color(gold.r, gold.g, gold.b, Mathf.Lerp(0.22f, 1f, fill) * a));
                var icon = Icon(p.partName);
                var inner = new Rect(t.x + 22f, t.y + 22f, tile - 44f, tile - 44f);
                if (icon != null)
                {
                    // the black shape sits on a slightly lighter tile so it can be made out
                    if (fill < 1f) Box(new Rect(t.x + 3f, t.y + 3f, tile - 6f, tile - 6f), new Color(1f, 1f, 1f, 0.07f * (1f - fill) * a));
                    GUI.color = new Color(fill, fill, fill, a);
                    GUI.DrawTexture(inner, icon, ScaleMode.ScaleToFit, true);
                    GUI.color = old;
                }
                else Hud.Shadowed(inner, fill > 0f ? p.partName.ToUpperInvariant() : "?", value, Color.Lerp(new Color(0.3f, 0.3f, 0.3f), Color.white, fill), a);
                Hud.Shadowed(new Rect(t.x - 10f, t.yMax + 8f, tile + 20f, 32f), p.partName.ToUpperInvariant(), label,
                             Color.Lerp(new Color(0.55f, 0.52f, 0.5f), Color.white, fill), a);
            }
        }

        GUI.color = old; GUI.matrix = oldMatrix;
    }

    static void Box(Rect r, Color c)
    {
        var old = GUI.color;
        GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    static void Frame(Rect r, float t, Color c)
    {
        Box(new Rect(r.x, r.y, r.width, t), c); Box(new Rect(r.x, r.yMax - t, r.width, t), c);
        Box(new Rect(r.x, r.y + t, t, r.height - 2f * t), c); Box(new Rect(r.xMax - t, r.y + t, t, r.height - 2f * t), c);
    }
}
