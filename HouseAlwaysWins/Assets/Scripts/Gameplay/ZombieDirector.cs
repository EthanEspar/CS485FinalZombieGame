using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/* Runs the rounds and spawns the zombies.
    - Zombies appear at a barrier's hidden spawn point, in the room behind the boards, never where the player can see.
    - Only barriers that can actually reach the player are used: the ones whose doorway has a walking route to the
      player through doors that are open. So buying a door "wakes up" the barriers beyond it.
    - In the Showroom there are floor spawns instead of barriers; those are only used while the player isn't looking at them.
   Round sizes and zombie health: 6 zombies in round 1 and 18% more each round;
   health goes up by the round-1 amount every round until round 10, then by 10% a round. */
public class ZombieDirector : MonoBehaviour
{
    public static ZombieDirector Instance { get; private set; }

    [Header("Zombies")]
    public Transform player;
    [Header("Zombie prefabs (leave empty to use the capsule stand-in)")]
    public GameObject walkerPrefab;
    public GameObject sprinterPrefab;
    public GameObject throwerPrefab;
    [Tooltip("Scales the zombie prefabs (on top of Zombie Size). Lower it if the models are too big.")]
    public float prefabScale = 0.5f;
    public float playerSpeed = 4.5f;
    [Range(0.4f, 1.5f)] public float zombieSpeed = 0.88f;
    [Range(0.5f, 1.5f)] public float zombieSize = 0.86f;
    public float stuckSeconds = 30f;

    [Header("Zombie health (from David's Zombies-game)")]
    public float healthAddPerRound = 1f;
    public int healthAddUntilRound = 10;
    public float lateHealthMultiplier = 1.1f;

    [Header("Spawning")]
    public ZombieBarrier[] barriers;
    public Transform[] floorSpawns;
    public float maxRouteLength = 55f;
    public int maxAlive = 24;
    public int maxPerBarrier = 5;
    public float recycleAfterSeconds = 10f;

    [Header("Rounds")]
    public bool autoStart = true;
    public float firstRoundDelay = 6f;
    public float betweenRounds = 8f;
    public int firstRoundZombies = 6;
    public float roundGrowth = 0.18f;
    public float spawnEvery = 1.6f;
    public float spawnFasterPerRound = 0.05f;
    public float fastestSpawnEvery = 0.4f;
    public int sprintersFromRound = 3;

    [Header("Points")]
    public int pointsPerKill = 140;
    public int headshotBonus = 60;
    public float headshotDamage = 2f;

    public bool editorKillKey = true;

    // The setup menu raises this when it has brought the numbers above up to date, so that running it
    // again later doesn't undo your own tuning.
    [HideInInspector] public int tuningVersion;

    public int Round { get; private set; }
    public int Alive => _alive.Count;
    /// How many stuck zombies have been spawned again this game.
    public int Respawned { get; private set; }

    public int ZombiesInRound(int round) => Mathf.Max(1, Mathf.RoundToInt(firstRoundZombies * Mathf.Pow(1f + roundGrowth, round - 1)));

    /// What round-1 health is multiplied by in a given round.
    public float HealthMultiplier(int round)
    {
        float m = 1f;
        for (int i = 2; i <= round; i++) m = i <= healthAddUntilRound ? m + healthAddPerRound : m * lateHealthMultiplier;
        return m;
    }

    readonly List<CasinoZombie> _alive = new List<CasinoZombie>();
    readonly List<ZombieBarrier> _active = new List<ZombieBarrier>();
    readonly List<float> _activeLen = new List<float>();
    readonly List<Transform> _activeFloor = new List<Transform>();
    int _toSpawn; float _nextSpawn, _nextRound = -1f, _nextScan, _bannerUntil;
    NavMeshPath _path;
    Camera _cam;
    GUIStyle _round, _roundShadow, _banner, _bannerShadow;
    int _clipMask = ~0;

    void Awake()
    {
        Instance = this;
        _path = new NavMeshPath();
        int clip = LayerMask.NameToLayer("PlayerClip");
        if (clip >= 0) _clipMask &= ~(1 << clip);
    }

    void Start()
    {
        if (player == null)
        {
            var pi = FindAnyObjectByType<PlayerInteractor>();
            if (pi != null) player = pi.transform;
            else if (Camera.main != null) player = Camera.main.transform.root;
        }
        if (autoStart) _nextRound = Time.time + firstRoundDelay;
    }

    void Update()
    {
        _alive.RemoveAll(z => z == null);
        if (player == null) return;
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.IsDead) return;        // game over: nothing more spawns

        if (Time.time >= _nextScan) { ScanSpawns(); RecycleLost(); _nextScan = Time.time + 1.5f; }

        if (_toSpawn > 0)
        {
            if (Time.time >= _nextSpawn && _alive.Count < maxAlive && SpawnOne())
            {
                _toSpawn--;
                _nextSpawn = Time.time + Mathf.Max(fastestSpawnEvery, spawnEvery - spawnFasterPerRound * Round);
            }
        }
        else if (_alive.Count == 0 && _nextRound < 0f && Round > 0) _nextRound = Time.time + betweenRounds;      // round cleared

        if (_nextRound >= 0f && Time.time >= _nextRound) StartNextRound();

#if UNITY_EDITOR
        if (editorKillKey && Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame) KillNearest();
#endif
    }

    public void StartNextRound()
    {
        Round++;
        _nextRound = -1f;
        _toSpawn = ZombiesInRound(Round);
        _nextSpawn = Time.time + 2f;
        _bannerUntil = Time.time + 3.5f;
    }

    /// Called by a zombie when it is destroyed.
    public void NotifyGone(CasinoZombie z)
    {
        _alive.Remove(z);
        if (z.removedQuietly || PlayerPoints.Instance == null) return;
        if (z.killedByHeadshot) PlayerPoints.Instance.Add(pointsPerKill + headshotBonus, "HEADSHOT");
        else PlayerPoints.Instance.Add(pointsPerKill);
    }

    /// A zombie that is stuck: take it away without points and spawn it again from a barrier.
    public void Respawn(CasinoZombie z)
    {
        if (z == null || z.removedQuietly) return;
        z.removedQuietly = true; _toSpawn++; Respawned++;
        Destroy(z.gameObject);
    }

    // which spawns can reach the player
    void ScanSpawns()
    {
        _active.Clear(); _activeLen.Clear(); _activeFloor.Clear();
        if (!NavMesh.SamplePosition(player.position, out var ph, 4f, NavMesh.AllAreas)) return;
        if (barriers != null)
            foreach (var b in barriers)
            {
                if (b == null || b.spawnPoint == null) continue;
                float len = RouteLength(b.PlayerSidePoint + b.Through * 0.5f, ph.position);
                if (len >= 0f && len <= maxRouteLength) { _active.Add(b); _activeLen.Add(len); }
            }
        if (floorSpawns != null)
            foreach (var f in floorSpawns)
            {
                if (f == null) continue;
                float len = RouteLength(f.position, ph.position);
                if (len >= 8f && len <= maxRouteLength) _activeFloor.Add(f);
            }
    }

    // Zombies left behind where they can't reach the player (another floor) are removed and spawned again nearby.
    void RecycleLost()
    {
        if (!NavMesh.SamplePosition(player.position, out var ph, 4f, NavMesh.AllAreas)) return;      // player is in the elevator: wait
        foreach (var z in _alive)
        {
            if (z == null || z.state != CasinoZombie.State.Chasing) continue;
            bool canReach = RouteLength(z.transform.position, ph.position) >= 0f;
            if (canReach) { z.lostSince = 0f; continue; }
            if (z.lostSince <= 0f) { z.lostSince = Time.time; continue; }
            if (Time.time - z.lostSince < recycleAfterSeconds) continue;
            z.removedQuietly = true; _toSpawn++;
            Destroy(z.gameObject);
        }
    }

    // Length of the walk between two points, or -1 if there is no complete route (a closed door is in the way).
    float RouteLength(Vector3 from, Vector3 to)
    {
        if (!NavMesh.SamplePosition(from, out var fh, 2f, NavMesh.AllAreas)) return -1f;
        if (!NavMesh.CalculatePath(fh.position, to, NavMesh.AllAreas, _path) || _path.status != NavMeshPathStatus.PathComplete) return -1f;
        float len = 0f; var c = _path.corners;
        for (int i = 1; i < c.Length; i++) len += Vector3.Distance(c[i - 1], c[i]);
        return len;
    }

    // spawning
    bool SpawnOne()
    {
        // nearer barriers are picked more often; a barrier that already has a queue is skipped
        ZombieBarrier pickB = null; Transform pickF = null; float total = 0f;
        var weights = new List<float>();
        for (int i = 0; i < _active.Count; i++)
        {
            var b = _active[i];
            float w = (Heading(b) >= maxPerBarrier || Seen(b.spawnPoint.position)) ? 0f : 1f / (_activeLen[i] + 8f);
            weights.Add(w); total += w;
        }
        if (total > 0f)
        {
            float r = Random.value * total;
            for (int i = 0; i < weights.Count; i++) { r -= weights[i]; if (r <= 0f && weights[i] > 0f) { pickB = _active[i]; break; } }
            if (pickB == null) for (int i = 0; i < weights.Count; i++) if (weights[i] > 0f) pickB = _active[i];
        }
        else
        {
            var ok = new List<Transform>();
            foreach (var f in _activeFloor) if (!Seen(f.position) && Vector3.Distance(f.position, player.position) > 7f) ok.Add(f);
            if (ok.Count > 0) pickF = ok[Random.Range(0, ok.Count)];
        }
        if (pickB == null && pickF == null) return false;

        Vector3 at = pickB != null ? pickB.spawnPoint.position : pickF.position;
        if (NavMesh.SamplePosition(at, out var hit, 2.5f, NavMesh.AllAreas)) at = hit.position;

        var kind = PickKind();
        var go = MakeZombie(kind, at);
        var z = go.GetComponent<CasinoZombie>();
        if (z == null) z = go.AddComponent<CasinoZombie>();
        z.Init(kind, pickB, player, playerSpeed, zombieSpeed, stuckSeconds);
        _alive.Add(z);
        return true;
    }

    int Heading(ZombieBarrier b)
    {
        int n = 0;
        foreach (var z in _alive) if (z != null && z.barrier == b && z.state != CasinoZombie.State.Chasing) n++;
        return n;
    }

    CasinoZombie.Kind PickKind()
    {
        float sprinter = Round >= sprintersFromRound ? Mathf.Min(0.5f, 0.2f + 0.05f * (Round - sprintersFromRound)) : 0f;
        float thrower = Round > sprintersFromRound ? Mathf.Min(0.25f, 0.1f + 0.03f * (Round - sprintersFromRound)) : 0f;
        float r = Random.value;
        if (r < thrower) return CasinoZombie.Kind.Thrower;
        if (r < thrower + sprinter) return CasinoZombie.Kind.Sprinter;
        return CasinoZombie.Kind.Walker;
    }

    GameObject MakeZombie(CasinoZombie.Kind kind, Vector3 floorPoint)
    {
        float health = Mathf.Round(ZombieStandIn.BaseHealth(kind) * HealthMultiplier(Round));
        GameObject prefab = kind == CasinoZombie.Kind.Thrower ? throwerPrefab : kind == CasinoZombie.Kind.Sprinter ? sprinterPrefab : walkerPrefab;
        var go = prefab != null
            ? ZombieStandIn.CreateFromPrefab(prefab, kind, floorPoint, zombieSize, health, prefabScale)
            : ZombieStandIn.Create(kind, floorPoint + Vector3.up * 1.3f * zombieSize, zombieSize, health);
        var agent = go.GetComponent<NavMeshAgent>();
        if (agent != null) agent.Warp(floorPoint);
        return go;
    }

    // Could the player see a zombie standing at this point right now?
    bool Seen(Vector3 floorPoint)
    {
        if (_cam == null) _cam = Camera.main;
        if (_cam == null) return false;
        for (int i = 0; i < 3; i++)
        {
            Vector3 p = floorPoint + Vector3.up * (0.3f + 1.1f * i);
            Vector3 v = _cam.WorldToViewportPoint(p);
            if (v.z <= 0f || v.x < -0.05f || v.x > 1.05f || v.y < -0.05f || v.y > 1.05f) continue;     // off screen
            if (!Physics.Linecast(_cam.transform.position, p, _clipMask, QueryTriggerInteraction.Ignore)) return true;
        }
        return false;
    }

    void KillNearest()
    {
        CasinoZombie best = null; float bd = float.MaxValue;
        foreach (var z in _alive)
        {
            if (z == null) continue;
            float d = (z.transform.position - player.position).sqrMagnitude;
            if (d < bd) { bd = d; best = z; }
        }
        if (best == null) return;
        var body = best.GetComponent<ZombieStandIn>();
        if (body != null) body.Kill(); else Destroy(best.gameObject);
    }

    // round counter
    void OnGUI()
    {
        if (Round <= 0) return;
        if (_round == null)
        {
            _round = new GUIStyle(GUI.skin.label) { fontSize = 92, alignment = TextAnchor.LowerLeft };
            if (Hud.Display != null) _round.font = Hud.Display; else _round.fontStyle = FontStyle.Bold;
            _round.normal.textColor = new Color(0.74f, 0.07f, 0.04f);
            _roundShadow = new GUIStyle(_round); _roundShadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            _banner = new GUIStyle(_round) { fontSize = 64, alignment = TextAnchor.MiddleCenter };
            _bannerShadow = new GUIStyle(_banner); _bannerShadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }
        // the round number sits in the bottom-left corner, in red
        string num = Round.ToString();
        float w = _round.CalcSize(new GUIContent(num)).x;
        Hud.RoundWidth = w;
        Hud.Shadowed(new Rect(Hud.Left, Screen.height - 128f, w + 8f, 112f), num, _round, new Color(0.74f, 0.07f, 0.04f));
        if (Time.time < _bannerUntil)
        {
            var b = new Rect(0, Screen.height * 0.3f, Screen.width, 80);
            GUI.Label(new Rect(b.x + 3, b.y + 3, b.width, b.height), "Round " + Round, _bannerShadow);
            GUI.Label(b, "Round " + Round, _banner);
        }
    }
}
