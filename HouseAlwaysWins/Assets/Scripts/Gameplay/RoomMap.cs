using System.Collections.Generic;
using UnityEngine;

/* Which room a point is in, and how many doorways apart two rooms are.
   ZombieDirector uses it so zombies only come out of barriers near the player, and to notice zombies
   that have been left several rooms behind.
    - The room boxes are the ones in Assets/Resources/AreaVisibility.json (the same file AreaCuller reads).
    - The doorway list below says which rooms open onto each other. It was checked against the baked
      NavMesh on 2026-12-03 and redone for the new wing on 2026-12-11. If a room or doorway is added to the map, add it here too. */
public static class RoomMap
{
    // rooms joined by a doorway (a buyable door, a barrier, or an open arch)
    static readonly string[,] Doorways =
    {
        { "Entrance", "GameFloor" }, { "GameFloor", "Bar" }, { "GameFloor", "CardRoom" }, { "GameFloor", "Showroom" },
        { "Showroom", "Elevator" }, { "Elevator", "Foyer" }, { "Foyer", "Theater" },
        // the new wing (2026-12-11): west side Stage - Prop Room - Kitchen - Storage - Bar, east side Stage - Dressing Room - Speakeasy - Coat Room - Card Room
        { "Theater", "PropStairs" }, { "PropStairs", "PropRoom" }, { "PropRoom", "Kitchen" }, { "Kitchen", "Storage" }, { "Storage", "Bar" },
        { "Theater", "Dressing" }, { "Dressing", "Speakeasy" }, { "Speakeasy", "CoatRoom" }, { "CoatRoom", "CardRoom" },
        // the spawn rooms behind the barriers
        { "Entrance", "CoatCheck" }, { "Entrance", "Security" }, { "GameFloor", "CountRoom" }, { "Bar", "Restrooms" },
        { "CardRoom", "Cashier" }, { "Foyer", "BoxOffice" }, { "Foyer", "Ushers" },
        { "Theater", "FireExitW" }, { "Theater", "FireExitE" }, { "Theater", "StageLeft" }, { "Theater", "StageRight" },
        { "PropRoom", "PropLoft" }, { "PropRoom", "PropWings" },
        { "Kitchen", "KitchenPantry" }, { "Kitchen", "KitchenFreezer" }, { "Kitchen", "KitchenScullery" },
        { "Storage", "StorageDock" }, { "Storage", "StorageCellar" },
        { "Dressing", "DressingWardrobe" }, { "Dressing", "DressingMakeup" }, { "Dressing", "DressingShowers" },
        { "Speakeasy", "SpeakeasyCellar" }, { "Speakeasy", "SpeakeasyBackRoom" }, { "Speakeasy", "SpeakeasyKegRoom" },
        { "CoatRoom", "CoatLostFound" }, { "CoatRoom", "CoatOffice" },
    };

    /// What Hops returns for rooms that aren't connected, or aren't known.
    public const int Unknown = 99;

#pragma warning disable 0649      // these are filled in by JsonUtility
    [System.Serializable] class Box { public Vector3 min, max; }
    [System.Serializable] class Zone { public string name; public Box[] boxes; }
    [System.Serializable] class Table { public Zone[] zones; }
#pragma warning restore 0649

    static Zone[] zones;
    static int[,] hops;
    static bool tried;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Reset() { zones = null; hops = null; tried = false; }

    /// False if the room table couldn't be read. Then every room is "unknown" and nothing is limited by room.
    public static bool Ready { get { Load(); return zones != null; } }
    public static int Count { get { Load(); return zones != null ? zones.Length : 0; } }
    public static string Name(int room) { Load(); return zones != null && room >= 0 && room < zones.Length ? zones[room].name : "?"; }

    public static int Find(string name)
    {
        Load();
        if (zones != null) for (int i = 0; i < zones.Length; i++) if (zones[i].name == name) return i;
        return -1;
    }

    /// The room a point is in, or -1. A point in a doorway (between two rooms' boxes) counts as the nearer room.
    public static int RoomAt(Vector3 p, float tolerance = 1.5f)
    {
        Load();
        if (zones == null) return -1;
        int best = -1; float bestD = tolerance * tolerance;
        for (int i = 0; i < zones.Length; i++)
        {
            var bs = zones[i].boxes;
            if (bs == null) continue;
            foreach (var b in bs)
            {
                float dx = Mathf.Max(b.min.x - p.x, 0f, p.x - b.max.x);
                float dy = Mathf.Max(b.min.y - p.y, 0f, p.y - b.max.y);
                float dz = Mathf.Max(b.min.z - p.z, 0f, p.z - b.max.z);
                float d = dx * dx + dy * dy + dz * dz;
                if (d <= 0f) return i;
                if (d < bestD) { bestD = d; best = i; }
            }
        }
        return best;
    }

    /// How many doorways apart two rooms are: 0 = the same room, 1 = next door. Doors count whether or not they are open.
    public static int Hops(int a, int b)
    {
        Load();
        if (hops == null || a < 0 || b < 0 || a >= zones.Length || b >= zones.Length) return Unknown;
        return hops[a, b];
    }

    static void Load()
    {
        if (tried) return;
        tried = true;
        var asset = Resources.Load<TextAsset>("AreaVisibility");
        if (asset == null) { Debug.LogWarning("[RoomMap] Assets/Resources/AreaVisibility.json is missing: zombies are not limited to nearby rooms."); return; }
        Table t = null;
        try { t = JsonUtility.FromJson<Table>(asset.text); } catch (System.Exception e) { Debug.LogWarning("[RoomMap] Could not read AreaVisibility.json: " + e.Message); }
        if (t == null || t.zones == null || t.zones.Length == 0) return;
        zones = t.zones;

        int n = zones.Length;
        var index = new Dictionary<string, int>();
        for (int i = 0; i < n; i++) index[zones[i].name] = i;
        var next = new List<int>[n];
        for (int i = 0; i < n; i++) next[i] = new List<int>();
        for (int i = 0; i < Doorways.GetLength(0); i++)
        {
            if (!index.TryGetValue(Doorways[i, 0], out int a) || !index.TryGetValue(Doorways[i, 1], out int b))
            {
                Debug.LogWarning($"[RoomMap] Doorway {Doorways[i, 0]} - {Doorways[i, 1]} names a room that isn't in AreaVisibility.json.");
                continue;
            }
            next[a].Add(b); next[b].Add(a);
        }
        // shortest number of doorways between every pair of rooms
        hops = new int[n, n];
        var queue = new Queue<int>();
        for (int s = 0; s < n; s++)
        {
            for (int i = 0; i < n; i++) hops[s, i] = Unknown;
            hops[s, s] = 0; queue.Clear(); queue.Enqueue(s);
            while (queue.Count > 0)
            {
                int c = queue.Dequeue();
                foreach (int m in next[c]) if (hops[s, m] == Unknown) { hops[s, m] = hops[s, c] + 1; queue.Enqueue(m); }
            }
        }
    }
}
