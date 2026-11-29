using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/* Keeps the computer cool by not drawing, lighting or simulating rooms the player can't see.

The map is split into 30 areas. Assets/Resources/AreaVisibility.json says, for every pair of areas,
whether a sight line exists between them and which doors have to be open for it. It was worked out in Blender by
casting 16,000 sight lines per pair against the walls, floors and ceilings (text block "area_vis_note" in the .blend).
The file also says which area every prop, light marker and FX marker sits in.

While the game runs, this script finds the area(s) the player is in, looks up what can be seen from there with the
doors as they are now, and switches everything in the other areas off: prop renderers, lights, fire and smoke.
Walls, floors, ceilings, doors, barriers and anything that moves are never touched, and neither are colliders,
so zombies and the player behave the same whether an area is shown or not.

It also limits real-time shadows to the few lights nearest the camera, which is the most expensive thing on screen.

F3 shows frames per second and what is switched on. F4 turns the hiding off and on, to compare.

AI was used for this part
*/


public class AreaCuller : MonoBehaviour
{
    public static AreaCuller Instance { get; private set; }

    public Transform player;
    [Tooltip("Untick to draw the whole map all the time (F4 in play mode).")]
    public bool hideUnseenAreas = true;
    [Tooltip("Seconds between checks.")]
    public float checkEvery = 0.2f;
    [Tooltip("Seconds after the game starts before anything is hidden, so the reflection probes capture every room first.")]
    public float startDelay = 2f;
    [Tooltip("The player counts as inside an area from this far outside its edge, so doorways show both sides.")]
    public float edgePadding = 1.2f;

    [Header("Shadows")]
    [Tooltip("How many lights may cast real-time shadows at once: the nearest ones win. 0 = no limit.")]
    public int maxShadowLights = 4;
    [Tooltip("Lights further from the camera than this never cast shadows.")]
    public float shadowRange = 22f;

#pragma warning disable 0649   // these are filled in from the JSON file
    [Serializable] class Box { public Vector3 min, max; }
    [Serializable] class Zone { public string name; public Box[] boxes; }
    [Serializable] class Link { public int a, b; public int[] masks; }
    [Serializable] class Obj { public string n; public int z; }
    [Serializable] class Table { public Zone[] zones; public string[] doors; public Link[] links; public Obj[] objects; }
#pragma warning restore 0649

    Table table;
    Bounds[][] boxes;
    List<Link>[] linksOf;
    List<Renderer>[] renderers;
    List<GameObject>[] generated;
    bool[] shown, want;
    BuyableDoor[] doors;
    readonly List<Light> shadowLights = new List<Light>();
    readonly List<LightShadows> shadowModes = new List<LightShadows>();
    readonly List<int> order = new List<int>();
    float nextCheck, fps, liveAt;
    int shownCount, shadowCount, lightCount;
    bool overlay;
    Camera cam;
    GUIStyle label;

    void Awake() { Instance = this; }

    void Start()
    {
        liveAt = Time.time + startDelay;
        var asset = Resources.Load<TextAsset>("AreaVisibility");
        if (asset != null) table = JsonUtility.FromJson<Table>(asset.text);
        if (table == null || table.zones == null || table.zones.Length == 0)
        {
            Debug.LogWarning("[AreaCuller] Assets/Resources/AreaVisibility.json is missing, so every room stays switched on.");
            table = null;
        }
        if (player == null)
        {
            var pi = FindAnyObjectByType<PlayerInteractor>();
            if (pi != null) player = pi.transform;
        }
        CollectShadowLights();
        if (table == null) return;

        int n = table.zones.Length;
        boxes = new Bounds[n][]; linksOf = new List<Link>[n]; renderers = new List<Renderer>[n]; generated = new List<GameObject>[n];
        shown = new bool[n]; want = new bool[n];
        for (int i = 0; i < n; i++)
        {
            var zb = table.zones[i].boxes ?? new Box[0];
            boxes[i] = new Bounds[zb.Length];
            for (int k = 0; k < zb.Length; k++) { var b = new Bounds(); b.SetMinMax(zb[k].min, zb[k].max); boxes[i][k] = b; }
            linksOf[i] = new List<Link>(); renderers[i] = new List<Renderer>(); generated[i] = new List<GameObject>();
            shown[i] = true;
        }
        if (table.links != null)
            foreach (var l in table.links)
                if (l.a >= 0 && l.a < n && l.b >= 0 && l.b < n) { linksOf[l.a].Add(l); linksOf[l.b].Add(l); }

        // doors, in the order the table lists them
        var allDoors = FindObjectsByType<BuyableDoor>(FindObjectsInactive.Include);
        doors = new BuyableDoor[table.doors != null ? table.doors.Length : 0];
        for (int i = 0; i < doors.Length; i++)
            foreach (var d in allDoors) if (d.doorName == table.doors[i]) doors[i] = d;

        // what belongs to each area
        var zoneOf = new Dictionary<string, int>();
        if (table.objects != null) foreach (var o in table.objects) if (o.z >= 0 && o.z < n) zoneOf[o.n] = o.z;
        var seen = new HashSet<Renderer>();
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
        {
            if (!zoneOf.TryGetValue(t.name, out int z)) continue;
            foreach (var child in t.GetComponentsInChildren<Transform>(true))
            {
                if (child == t || !child.name.StartsWith("GEN_")) continue;
                // things the scene builder made under a marker or a prop: lights, fire, smoke, screen flicker
                if (child.gameObject.activeSelf) generated[z].Add(child.gameObject);
                foreach (var ps in child.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = ps.main;
                    if (main.loop) main.prewarm = true;          // so a fire is already burning when its room comes back
                }
            }
            foreach (var r in t.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.enabled || r is ParticleSystemRenderer || seen.Contains(r)) continue;
                if (InsideGenerated(r.transform, t)) continue;
                seen.Add(r); renderers[z].Add(r);
            }
        }
    }

    static bool InsideGenerated(Transform t, Transform top)
    {
        for (; t != null && t != top; t = t.parent) if (t.name.StartsWith("GEN_")) return true;
        return false;
    }

    void CollectShadowLights()
    {
        foreach (var l in FindObjectsByType<Light>(FindObjectsInactive.Include))
            if (l.type != LightType.Directional && l.shadows != LightShadows.None) { shadowLights.Add(l); shadowModes.Add(l.shadows); }
    }

    void Update()
    {
        fps = Mathf.Lerp(fps, 1f / Mathf.Max(0.0001f, Time.unscaledDeltaTime), 0.05f);
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.f3Key.wasPressedThisFrame) overlay = !overlay;
            if (kb.f4Key.wasPressedThisFrame) { hideUnseenAreas = !hideUnseenAreas; nextCheck = 0f; }
        }
        if (Time.time < nextCheck) return;
        nextCheck = Time.time + Mathf.Max(0.05f, checkEvery);
        if (table != null) UpdateAreas();
        UpdateShadows();
    }

    // ------------------------------------------------------------------ areas
    void UpdateAreas()
    {
        int n = want.Length;
        bool all = !hideUnseenAreas || player == null || Time.time < liveAt;
        if (!all)
        {
            Vector3 p = player.position + Vector3.up;
            for (int i = 0; i < n; i++) want[i] = false;
            bool any = false;
            for (int i = 0; i < n; i++) if (Near(i, p, edgePadding)) { Reveal(i); any = true; }
            if (!any) for (int i = 0; i < n; i++) if (Near(i, p, 6f)) { Reveal(i); any = true; }      // on stairs, in a doorway
            if (!any) all = true;                                                                    // somewhere the table doesn't know
        }
        shownCount = 0;
        for (int i = 0; i < n; i++)
        {
            bool on = all || want[i];
            if (on) shownCount++;
            if (on == shown[i]) continue;
            shown[i] = on;
            foreach (var r in renderers[i]) if (r != null) r.enabled = on;
            foreach (var g in generated[i]) if (g != null) g.SetActive(on);
        }
    }

    bool Near(int zone, Vector3 p, float pad)
    {
        foreach (var b in boxes[zone]) if (b.SqrDistance(p) <= pad * pad) return true;
        return false;
    }

    // The area itself, plus every area with a sight line to it through the doors that are open right now.
    void Reveal(int zone)
    {
        want[zone] = true;
        int open = 0;
        for (int i = 0; i < doors.Length; i++) if (doors[i] == null || doors[i].IsOpen) open |= 1 << i;     // a door we can't find counts as open
        foreach (var l in linksOf[zone])
        {
            int other = l.a == zone ? l.b : l.a;
            if (want[other] || l.masks == null) continue;
            foreach (int needs in l.masks) if ((needs & ~open) == 0) { want[other] = true; break; }
        }
    }

    // ------------------------------------------------------------------ shadows: only the lights nearest the camera
    void UpdateShadows()
    {
        if (cam == null) cam = Camera.main;
        if (cam == null) return;
        Vector3 c = cam.transform.position;
        order.Clear(); lightCount = 0;
        for (int i = 0; i < shadowLights.Count; i++)
        {
            var l = shadowLights[i];
            if (l == null || !l.isActiveAndEnabled) continue;
            lightCount++;
            if (maxShadowLights > 0 && (l.transform.position - c).sqrMagnitude > shadowRange * shadowRange) { if (l.shadows != LightShadows.None) l.shadows = LightShadows.None; continue; }
            order.Add(i);
        }
        if (maxShadowLights > 0 && order.Count > maxShadowLights)
            order.Sort((a, b) => (shadowLights[a].transform.position - c).sqrMagnitude.CompareTo((shadowLights[b].transform.position - c).sqrMagnitude));
        shadowCount = 0;
        for (int k = 0; k < order.Count; k++)
        {
            var l = shadowLights[order[k]];
            bool on = maxShadowLights <= 0 || k < maxShadowLights;
            var mode = on ? shadowModes[order[k]] : LightShadows.None;
            if (l.shadows != mode) l.shadows = mode;
            if (on) shadowCount++;
        }
    }

    void OnGUI()
    {
        if (!overlay) return;
        if (label == null) { label = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold }; label.normal.textColor = Color.white; }
        string areas = table == null ? "no area table" : $"{shownCount} of {want.Length} areas on" + (hideUnseenAreas ? "" : " (hiding OFF)");
        string text = $"{fps:0} fps   {areas}   {lightCount} shadow lights lit, {shadowCount} casting   [F3 hide, F4 toggle area hiding]";
        var old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.6f); GUI.DrawTexture(new Rect(Screen.width * 0.5f - 380f, 8f, 760f, 28f), Texture2D.whiteTexture);
        GUI.color = old;
        GUI.Label(new Rect(Screen.width * 0.5f - 370f, 10f, 760f, 26f), text, label);
    }
}
