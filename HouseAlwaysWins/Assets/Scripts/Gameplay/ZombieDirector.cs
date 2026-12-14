using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/* Runs the rounds and spawns the zombies.
    - Zombies appear at a barrier's hidden spawn point, in the room behind the boards, never where the player can see.
    - Only barriers near the player are used: the ones in the player's room and in the rooms next door
      (Spawn Rooms Away), and only if their doorway has a walking route to the player through doors that are open.
      So buying a door "wakes up" the barriers beyond it, and walking on puts the ones behind you to sleep.
    - In the Showroom there are floor spawns instead of barriers (the map's own, plus one in each corner added by
      ShowroomExtras); those are only used while the player isn't looking at them.
    - A zombie left several rooms behind is taken away and comes out of a barrier near the player instead.
    - The elevator shaft has a barrier on each floor, behind the car. Those are used while the car is stopped on that
      floor and the player is in it or near the elevator's doors; their zombies climb into the car and come out of it.
    - While the player is in the elevator, "where the player is" means the elevator doorway on the floor the car
      is at (or is heading to), because the car itself has no NavMesh.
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
    [Tooltip("The Pit Boss's model. Empty = the walker model, bigger and stained red. The Skeleton Ghost S4 prefab is not used by anything else, if you want a different look.")]
    public GameObject bossPrefab;
    [Tooltip("Scales the zombie prefabs (on top of Zombie Size). Lower it if the models are too big. 0.15 suits the Skeleton Ghost (about 17 units tall): about 2.2 m with Zombie Size 0.86.")]
    public float prefabScale = 0.15f;
    [Tooltip("How tall the zombie models stand, in metres (the player is 1.8). Each model is measured and scaled to this, so it works whatever size the model was made at. 0 = use Prefab Scale instead.")]
    public float modelHeight = 1.8f;
    [Tooltip("How brightly the zombie models' eyes glow (amber walkers, red sprinters, blue throwers). 0 = no glow. Above about 1.2 they bloom.")]
    [Range(0f, 6f)] public float eyeGlow = 2.5f;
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

    [Header("Keeping zombies near the player")]
    [Tooltip("Zombies only come out of barriers in the player's room and in rooms this many doorways away. 0 = the player's room only, 1 = also the rooms next door.")]
    [Range(0, 3)] public int spawnRoomsAway = 1;
    [Tooltip("A zombie that is neither in the player's room nor next door, and has more than this many metres to walk, is taken away and comes out of a barrier near the player instead.")]
    public float farRouteLength = 30f;
    [Tooltip("How long a zombie has to stay that far behind before it is moved. It is only moved while the player can't see it.")]
    public float farSeconds = 4f;

    [Header("Live (changes while playing, for checking)")]
    public string playerRoomNow = "";
    public string spawningFromNow = "";

    [Header("Rounds")]
    public bool autoStart = true;
    [Tooltip("Round 1 starts this long into the game, and never before the opening fade (GameIntro) has finished.")]
    public float firstRoundDelay = 6f;
    [Tooltip("How high a zombie rises going over a barrier, as a share of the broken door's height. Lower = a lower hop (the legs may brush the door).")]
    [Range(0.2f, 1f)] public float climbHeight = 0.5f;
    [Tooltip("Played when a round starts. Empty = Assets/Resources/Audio/RoundStart, if it is there. It is one of the round start jingles: see Round Start Sounds.")]
    public AudioClip roundStartSound;
    [Tooltip("Played when the last zombie of a round dies. Empty = Assets/Resources/Audio/RoundEnd, if it is there. It is one of the round end jingles: see Round End Sounds.")]
    public AudioClip roundEndSound;
    [Tooltip("More round start jingles. Each round plays a different one, and none comes back until all have played. Every sound in Assets/Resources/Audio/RoundStarts is added by itself, so a new jingle only has to be dropped in that folder.")]
    public AudioClip[] roundStartSounds;
    [Tooltip("More round end jingles, picked the same way. Every sound in Assets/Resources/Audio/RoundEnds is added by itself.")]
    public AudioClip[] roundEndSounds;
    [Range(0f, 1f)] public float roundSoundVolume = 0.8f;
    [Tooltip("The new round's number (and \"Round 1\") starts to fade in this long after the round start jingle begins: on its first chime.")]
    public float numberAppearsAfter = 0.45f;
    public float betweenRounds = 8f;
    public int firstRoundZombies = 6;
    public float roundGrowth = 0.18f;
    public float spawnEvery = 1.6f;
    public float spawnFasterPerRound = 0.05f;
    public float fastestSpawnEvery = 0.4f;
    public int sprintersFromRound = 3;
    [Tooltip("After this round no more walkers come: only sprinters and throwers. 0 = walkers in every round.")]
    public int walkersUntilRound = 10;
    [Tooltip("Share of throwers once the walkers are gone (the rest are sprinters).")]
    [Range(0f, 1f)] public float lateThrowerShare = 0.3f;

    [Header("Pit Boss")]
    [Tooltip("A boss comes in every round that is a multiple of this (5, 10, 15...). 0 = no bosses.")]
    public int bossEvery = 5;
    [Tooltip("Share of that round's usual zombies that come along with the boss.")]
    [Range(0f, 1f)] public float bossRoundShare = 0.5f;
    [Tooltip("The first boss stands this tall, in metres (zombies are 1.8). Each later boss is a little taller.")]
    public float bossHeight = 2.8f;
    public float bossGrowth = 0.15f;
    public float maxBossHeight = 3.6f;
    [Tooltip("Points for killing a boss.")]
    public int bossPoints = 2500;
    [Tooltip("Played when the boss arrives. Empty = Assets/Resources/Audio/BossRoar if it is there, else a growl made in code.")]
    public AudioClip bossRoarSound;
    [Range(0f, 1f)] public float bossRoarVolume = 0.9f;

    [Header("Points")]
    public int pointsPerKill = 140;
    public int headshotBonus = 60;
    public float headshotDamage = 2f;

    public bool editorKillKey = true;
    [Tooltip("Editor only: F5 skips to the next round (the zombies left go without points, the rest of the round isn't spawned).")]
    public bool editorSkipRoundKey = true;

    // The setup menu raises this when it has brought the numbers above up to date, so that running it
    // again later doesn't undo your own tuning.
    [HideInInspector] public int tuningVersion;

    /// Raised when the last zombie of a round is dead (the round number).
    public event System.Action<int> RoundCleared;
    public int Round { get; private set; }
    /// Zombies the player has killed this game, and how many of those were headshots.
    public int Kills { get; private set; }
    public int Headshots { get; private set; }
    public int Alive => _alive.Count;
    /// Zombies of this round not spawned yet (including ones that were taken away and will come back).
    public int StillToSpawn => _toSpawn;
    /// How many stuck zombies have been spawned again this game.
    public int Respawned { get; private set; }
    /// How many zombies were moved up because the player left them behind.
    public int MovedUp { get; private set; }
    /// The room the player is in (a RoomMap number), or -1 if it isn't known.
    public int PlayerRoom { get; private set; } = -1;
    /// True while the player is standing in the elevator car.
    public bool PlayerInElevator { get; private set; }
    [Tooltip("The two barriers in the elevator shaft are used while the player is in the car, or within this walk (metres) of the elevator's doors on that floor.")]
    public float elevatorBarrierRange = 18f;
    public IReadOnlyList<CasinoZombie> Zombies => _alive;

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
    readonly List<float> _activeFloorLen = new List<float>();
    readonly List<int> _activeFloorHops = new List<int>();
    readonly List<float> _weights = new List<float>();
    readonly Dictionary<Object, int> _roomOf = new Dictionary<Object, int>();      // the room each barrier and floor spawn belongs to
    struct Spawn { public ZombieBarrier barrier; public Transform floor; public float len; public int hops; }
    readonly List<Spawn> _found = new List<Spawn>();
    Vector3 _navPoint; bool _hasNavPoint;       // where zombies are heading: the player's spot on the NavMesh
    int _spawnHops = 1;                         // how many rooms away spawns are being used right now
    const int WidestSpawnHops = 3;
    bool _bossPending; int _spawnedInRound, _bossAfter = 2, _bossesSoFar; float _bossBannerUntil;
    public bool IsBossRound(int round) => bossEvery > 0 && round >= bossEvery && round % bossEvery == 0;
    /// True while a boss is still on its way or alive.
    public bool BossActive { get { if (_bossPending) return true; foreach (var z in _alive) if (z != null && z.kind == CasinoZombie.Kind.Boss && !z.removedQuietly) return true; return false; } }
    int _toSpawn; float _nextSpawn, _nextRound = -1f, _nextScan, _bannerUntil;
    float _clearedAt = -1f, _roundShownAt = -99f;      // for the corner number: when the last round was cleared, when this one's number appeared
    // the corner number rests in a dark blood red; between rounds it turns white
    static readonly Color BloodRed = new Color(0.46f, 0.02f, 0.02f);
    static readonly Color BannerRed = new Color(0.74f, 0.07f, 0.04f);
    NavMeshPath _path;
    Camera _cam;
    GUIStyle _round, _roundShadow, _banner, _bannerShadow;
    int _clipMask = ~0;

    void Awake()
    {
        Instance = this;
        if (GetComponent<GameIntro>() == null && FindAnyObjectByType<GameIntro>() == null) gameObject.AddComponent<GameIntro>();   // the opening fade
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

        // the Showroom: a floor spawn in each corner, and links that let zombies climb the stage (see ShowroomExtras)
        var extra = ShowroomExtras.Build(transform, floorSpawns);
        if (extra.Count > 0)
        {
            var all = new List<Transform>();
            if (floorSpawns != null) all.AddRange(floorSpawns);
            all.AddRange(extra);
            floorSpawns = all.ToArray();
        }
    }

    void Update()
    {
        _alive.RemoveAll(z => z == null);
        if (player == null) return;
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.IsDead) return;        // game over: nothing more spawns
        if (GameEnding.Won) return;                                                       // the player got out

        if (Time.time >= _nextScan) { ScanSpawns(); RecycleLost(); _nextScan = Time.time + 1.5f; }

        if (_toSpawn > 0)
        {
            if (Time.time >= _nextSpawn && _alive.Count < maxAlive && SpawnOne())
            {
                _toSpawn--;
                _nextSpawn = Time.time + Mathf.Max(fastestSpawnEvery, spawnEvery - spawnFasterPerRound * Round);
            }
        }
        else if (_alive.Count == 0 && _nextRound < 0f && Round > 0) 
        {
            // round cleared. The pause is long enough for the end jingle to ring out before the next round's jingle.
            float jingle = PlaySting(NextJingle(ref _endJingles, roundEndSound, roundEndSounds, "Audio/RoundEnd"), null);
            _nextRound = Time.time + Mathf.Max(betweenRounds, jingle + 1.5f); _clearedAt = Time.time;
            RoundCleared?.Invoke(Round);
        }

        // round 1 waits for the opening fade to finish, so "Round 1" appears once the player can see
        if (_nextRound >= 0f && Time.time >= _nextRound && !(Round == 0 && GameIntro.Playing)) StartNextRound();

#if UNITY_EDITOR
        if (editorKillKey && Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame) KillNearest();
        if (editorSkipRoundKey && Keyboard.current != null && Keyboard.current.f5Key.wasPressedThisFrame) SkipRound();
#endif
    }

    public void StartNextRound()
    {
        Round++;
        _nextRound = -1f;
        _toSpawn = ZombiesInRound(Round);
        _spawnedInRound = 0; _bossPending = false; _bossAfter = 2;
        _returning.Clear(); _bossHealthLeft = -1f;
        if (IsBossRound(Round))
        {
            _toSpawn = Mathf.RoundToInt(_toSpawn * bossRoundShare) + 1;      // the boss is one of the spawns, and arrives after the first two
            _bossPending = true;
        }
        _nextSpawn = Time.time + 2f;
        _clearedAt = -1f; _roundShownAt = Time.time;
        _bannerUntil = Round == 1 ? Time.time + numberAppearsAfter + 3.5f : 0f;      // only round 1 is announced in the middle of the screen
        PlaySting(NextJingle(ref _startJingles, roundStartSound, roundStartSounds, "Audio/RoundStart"), null);
    }

    // The round jingles. Each kind is dealt like a deck of cards: shuffled, played through once, shuffled again, and the
    // first of a new shuffle is never the one that just played. So with several jingles no two rounds in a row sound the same.
    class JingleDeck { public readonly System.Collections.Generic.List<AudioClip> clips = new System.Collections.Generic.List<AudioClip>(); public int next; public AudioClip last; }
    JingleDeck _startJingles, _endJingles;

    // single: the one clip set in the Inspector (or Resources/<path>); extra: the Inspector's list; plus everything in Resources/<path>s.
    AudioClip NextJingle(ref JingleDeck deck, AudioClip single, AudioClip[] extra, string path)
    {
        if (deck == null)
        {
            var d = new JingleDeck();
            void Add(AudioClip c) { if (c != null && !d.clips.Contains(c)) d.clips.Add(c); }
            Add(single != null ? single : Resources.Load<AudioClip>(path));
            if (extra != null) foreach (var c in extra) Add(c);
            foreach (var c in Resources.LoadAll<AudioClip>(path + "s")) Add(c);
            d.next = d.clips.Count;                                         // shuffle before the first one
            deck = d;
        }
        int n = deck.clips.Count;
        if (n == 0) return null;
        if (deck.next >= n)
        {
            for (int i = n - 1; i > 0; i--) { int j = Random.Range(0, i + 1); (deck.clips[i], deck.clips[j]) = (deck.clips[j], deck.clips[i]); }
            if (n > 1 && deck.clips[0] == deck.last) (deck.clips[0], deck.clips[n - 1]) = (deck.clips[n - 1], deck.clips[0]);
            deck.next = 0;
        }
        return deck.last = deck.clips[deck.next++];
    }

    // Round jingles play flat (not from a place in the world), so they are the same volume wherever the player stands.
    AudioSource _stings;
    // Returns how long the clip is (0 if there is none).
    float PlaySting(AudioClip clip, string fallback)
    {
        if (clip == null && !string.IsNullOrEmpty(fallback)) clip = Resources.Load<AudioClip>(fallback);
        if (clip == null) return 0f;
        Stings().PlayOneShot(clip, roundSoundVolume);
        return clip.length;
    }

    AudioSource Stings()
    {
        if (_stings == null)
        {
            _stings = gameObject.AddComponent<AudioSource>();
            _stings.playOnAwake = false; _stings.spatialBlend = 0f; _stings.loop = false;
        }
        return _stings;
    }

    /// Called by a zombie when it is destroyed.
    public void NotifyGone(CasinoZombie z)
    {
        _alive.Remove(z);
        if (z.removedQuietly) return;
        Kills++; if (z.killedByHeadshot) Headshots++;          // for the scoreboard
        if (PlayerPoints.Instance == null) return;
        float rich = PowerUps.PointsMultiplier;                                   // High Roller
        if (z.kind == CasinoZombie.Kind.Boss) { PlayerPoints.Instance.Add(Mathf.RoundToInt(bossPoints * rich), "PIT BOSS"); return; }
        if (z.killedByHeadshot) PlayerPoints.Instance.Add(Mathf.RoundToInt((pointsPerKill + headshotBonus) * rich), "HEADSHOT");
        else PlayerPoints.Instance.Add(Mathf.RoundToInt(pointsPerKill * rich));
    }

    /// The player has bought the ending: every zombie goes, and nothing more comes.
    public void EndGame()
    {
        _toSpawn = 0; _bossPending = false; _nextRound = -1f; _returning.Clear();
        foreach (var z in _alive.ToArray())
        {
            if (z == null) continue;
            z.removedQuietly = true;
            Destroy(z.gameObject);
        }
        _alive.Clear();
    }

    /// Debug (F5 in the editor, or House Always Wins > Debug: Skip Round): ends this round at once and starts the next.
    /// The zombies still out are taken away without points, the ones not spawned yet never come, and there is no
    /// between-rounds pause. Zombies already playing their death stay until it ends.
    public void SkipRound()
    {
        if (PlayerHealth.Instance != null && PlayerHealth.Instance.IsDead) return;
        if (GameEnding.Won) return;
        _toSpawn = 0; _bossPending = false; _returning.Clear();
        foreach (var z in _alive.ToArray())
        {
            if (z == null || !z.enabled) continue;
            z.removedQuietly = true;                                    // (its OnDestroy lets go of its barrier)
            Destroy(z.gameObject);
        }
        _alive.Clear();
        Debug.Log($"[ZombieDirector] Round {Round} skipped (debug).");
        StartNextRound();
    }

    /// A zombie that is stuck: take it away without points and spawn it again from a barrier.
    public void Respawn(CasinoZombie z)
    {
        if (z == null || z.removedQuietly) return;
        z.removedQuietly = true; Requeue(z); Respawned++;
        Destroy(z.gameObject);
    }

    // A zombie taken away without a kill has to be spawned again. A boss comes back as the boss, at once.
    // It comes back as the same kind with the health it had left: leaving a wounded zombie behind doesn't heal it.
    struct Returning { public CasinoZombie.Kind kind; public float health; public ZombieGaitSet.Tier tier; public CasinoZombie.MoveState move; public float moveValue; }
    readonly List<Returning> _returning = new List<Returning>();
    float _bossHealthLeft = -1f;
    void Requeue(CasinoZombie z)
    {
        _toSpawn++;
        var body = z.GetComponent<ZombieStandIn>();
        float left = body != null ? body.CurrentHealth : -1f;
        if (z.kind == CasinoZombie.Kind.Boss) { _bossPending = true; _bossAfter = 0; _bossHealthLeft = left; }
        else if (left > 0f) _returning.Add(new Returning { kind = z.kind, health = left, tier = z.tier, move = z.moveState, moveValue = z.movementValue });
    }

    // The player's spot on the NavMesh. In the elevator car (which has no NavMesh) it is the doorway on the floor
    // the car is at, or is heading to, so zombies gather there and spawning carries on during the ride.
    bool PlayerNavPoint(out Vector3 point)
    {
        var lift = ElevatorController.Instance;
        PlayerInElevator = lift != null && lift.ContainsPoint(player.position + Vector3.up * 0.9f);
        if (PlayerInElevator && lift.DoorPoints(lift.HeadingTop, out var outside, out _)
            && NavMesh.SamplePosition(outside, out var dh, 2f, NavMesh.AllAreas)) { point = dh.position; return true; }
        if (NavMesh.SamplePosition(player.position, out var ph, 4f, NavMesh.AllAreas)) { point = ph.position; return true; }
        point = default;
        return false;
    }

    int RoomOf(ZombieBarrier b)
    {
        if (!_roomOf.TryGetValue(b, out int r))
            _roomOf[b] = r = RoomMap.RoomAt(b.PlayerSidePoint + b.Through * 0.5f + Vector3.up * 0.9f);     // the room its zombies climb into
        return r;
    }

    int RoomOf(Transform floorSpawn)
    {
        if (!_roomOf.TryGetValue(floorSpawn, out int r)) _roomOf[floorSpawn] = r = RoomMap.RoomAt(floorSpawn.position + Vector3.up * 0.9f);
        return r;
    }

    // How many doorways from the player's room. 0 when a room isn't known, so nothing is ever ruled out by mistake.
    int HopsFromPlayer(int room) => PlayerRoom < 0 || room < 0 ? 0 : RoomMap.Hops(PlayerRoom, room);

    // which spawns are near the player and can reach them
    void ScanSpawns()
    {
        _active.Clear(); _activeLen.Clear(); _activeFloor.Clear(); _activeFloorLen.Clear(); _activeFloorHops.Clear(); _found.Clear();
        // If the player is somewhere with no NavMesh nearby (up on a table, say), carry on from the last good spot.
        if (PlayerNavPoint(out var navPoint)) { _navPoint = navPoint; _hasNavPoint = true; }
        if (!_hasNavPoint) { spawningFromNow = "(the player isn't near the NavMesh)"; return; }

        int room = RoomMap.RoomAt(PlayerInElevator ? _navPoint + Vector3.up * 0.9f : player.position + Vector3.up * 0.9f);
        if (room >= 0 || !RoomMap.Ready) PlayerRoom = room;            // between two rooms: keep the last one
        playerRoomNow = PlayerRoom >= 0 ? RoomMap.Name(PlayerRoom) + (PlayerInElevator ? " (in the elevator)" : "") : "?";

        if (barriers != null)
            foreach (var b in barriers)
            {
                if (b == null || b.spawnPoint == null || b.sealedOff) continue;
                if (b.InElevator)
                {
                    float walk = ElevatorBarrierWalk(b);
                    if (walk >= 0f) _found.Add(new Spawn { barrier = b, len = walk, hops = 0 });
                    continue;
                }
                int hops = HopsFromPlayer(RoomOf(b));
                if (hops > WidestSpawnHops) continue;
                float len = RouteLength(b.PlayerSidePoint + b.Through * 0.5f, _navPoint);
                if (len >= 0f && len <= maxRouteLength) _found.Add(new Spawn { barrier = b, len = len, hops = hops });
            }
        if (floorSpawns != null)
            foreach (var f in floorSpawns)
            {
                if (f == null) continue;
                int hops = HopsFromPlayer(RoomOf(f));
                if (hops > WidestSpawnHops) continue;
                float len = RouteLength(f.position, _navPoint);
                if (len >= 8f && len <= maxRouteLength) _found.Add(new Spawn { floor = f, len = len, hops = hops });
            }

        // Normally only the player's room and the rooms next door. If nothing there can reach the player
        // (a dead-end room with no barrier), look one room further so the round never stalls.
        int reach = Mathf.Clamp(spawnRoomsAway, 0, WidestSpawnHops);
        for (; reach < WidestSpawnHops; reach++)
        {
            bool any = false;
            foreach (var s in _found) if (s.hops <= reach) { any = true; break; }
            if (any) break;
        }
        _spawnHops = reach;
        var names = new System.Text.StringBuilder();
        foreach (var s in _found)
        {
            if (s.hops > reach) continue;
            if (s.barrier != null) { _active.Add(s.barrier); _activeLen.Add(s.len); names.Append(names.Length > 0 ? ", " : "").Append(s.barrier.name); }
            else { _activeFloor.Add(s.floor); _activeFloorLen.Add(s.len); _activeFloorHops.Add(s.hops); }
        }
        if (_activeFloor.Count > 0) names.Append(names.Length > 0 ? ", " : "").Append(_activeFloor.Count).Append(" floor spawns");
        spawningFromNow = names.Length > 0 ? names.ToString() : "(nothing in reach)";
    }

    // The two barriers in the elevator shaft. They are in use while the car is stopped on their floor (the car is the
    // room they open into) and the player is in the car or near the elevator's doors on that floor: their zombies climb
    // into the car and walk out through its doors. Returns how far those zombies have to go, or -1 when not in use.
    BuyableDebris _liftDebris; bool _lookedForLiftDebris;
    float ElevatorBarrierWalk(ZombieBarrier b)
    {
        if (!b.CarHere) return -1f;
        if (PlayerInElevator) return 2f;
        // not while the rubble in front of the elevator is still there: the car is out of reach and out of sight
        if (!_lookedForLiftDebris)
        {
            _lookedForLiftDebris = true;
            foreach (var d in FindObjectsByType<BuyableDebris>(FindObjectsInactive.Include))
                if (d.name.Contains("Elevator")) { _liftDebris = d; break; }
        }
        if (_liftDebris != null && !_liftDebris.IsCleared) return -1f;
        var lift = ElevatorController.Instance;
        if (lift == null || lift.IsBusy || !_hasNavPoint) return -1f;
        if (!lift.DoorPoints(b.elevatorStop == ZombieBarrier.ElevatorStop.Top, out var outside, out _)) return -1f;
        if (!NavMesh.SamplePosition(outside, out var landing, 2f, NavMesh.AllAreas)) return -1f;
        float len = RouteLength(landing.position, _navPoint);
        return len >= 0f && len <= elevatorBarrierRange ? len + 4f : -1f;
    }

    // Zombies the player has left behind are taken away and spawned again near the player:
    //  - one that is several rooms back with a long walk ahead of it (or none at all), once the player can't see it
    //  - one still heading for, or tearing at, a barrier that is now several rooms from the player
    //  - one with no way to reach the player at all (another floor) for Recycle After Seconds
    void RecycleLost()
    {
        if (!_hasNavPoint) return;
        int nearHops = Mathf.Max(1, _spawnHops);
        foreach (var z in _alive)
        {
            if (z == null || z.removedQuietly || z.InElevator || z.state == CasinoZombie.State.Climbing || z.state == CasinoZombie.State.Hopping) continue;
            bool far, lost = false;
            if (z.state == CasinoZombie.State.Chasing)
            {
                float len = RouteLength(z.transform.position, _navPoint);
                lost = len < 0f;
                far = (lost || len > farRouteLength) && HopsFromPlayer(RoomMap.RoomAt(z.Feet + Vector3.up * 0.9f)) > nearHops;
            }
            else if (z.barrier != null && z.barrier.InElevator) far = ElevatorBarrierWalk(z.barrier) < 0f;     // the car left, or the player went away
            else far = z.barrier != null && HopsFromPlayer(RoomOf(z.barrier)) > nearHops;

            if (!lost) z.lostSince = 0f; else if (z.lostSince <= 0f) z.lostSince = Time.time;
            if (!far) z.farSince = 0f; else if (z.farSince <= 0f) z.farSince = Time.time;

            bool move = (lost && Time.time - z.lostSince >= recycleAfterSeconds)
                     || (far && Time.time - z.farSince >= farSeconds && !Seen(z.Feet));
            if (!move) continue;
            z.removedQuietly = true; Requeue(z); MovedUp++;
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
        // Nearer spawns are picked more often. A barrier that already has a queue is skipped, and so is any spawn the
        // player could see. Floor spawns are used in the player's own room, or when no barrier is free.
        ZombieBarrier pickB = null; Transform pickF = null; float total = 0f;
        _weights.Clear();
        for (int i = 0; i < _active.Count; i++)
        {
            var b = _active[i];
            float w = (b == null || Heading(b) >= maxPerBarrier || Seen(b.spawnPoint.position)) ? 0f : 1f / (_activeLen[i] + 8f);
            _weights.Add(w); total += w;
        }
        bool anyBarrier = total > 0f;
        for (int i = 0; i < _activeFloor.Count; i++)
        {
            var f = _activeFloor[i];
            bool use = f != null && (!anyBarrier || _activeFloorHops[i] == 0)
                && !Seen(f.position) && Vector3.Distance(f.position, player.position) > 7f;
            float w = use ? 1f / (_activeFloorLen[i] + 8f) : 0f;
            _weights.Add(w); total += w;
        }
        if (total > 0f)
        {
            float r = Random.value * total; int pick = -1;
            for (int i = 0; i < _weights.Count; i++)
            {
                if (_weights[i] <= 0f) continue;
                pick = i; r -= _weights[i];
                if (r <= 0f) break;
            }
            if (pick >= 0 && pick < _active.Count) pickB = _active[pick];
            else if (pick >= 0) pickF = _activeFloor[pick - _active.Count];
        }
        if (pickB == null && pickF == null) return false;

        Vector3 at = pickB != null ? pickB.spawnPoint.position : pickF.position;
        bool shaftRoom = pickB != null && pickB.InElevator;        // those little rooms may have no NavMesh: spawn exactly on the point
        if (!shaftRoom && NavMesh.SamplePosition(at, out var hit, 2.5f, NavMesh.AllAreas)) at = hit.position;

        bool bossNow = _bossPending && _spawnedInRound >= _bossAfter;
        // zombies that were taken away come back first, as they were
        float healthLeft = -1f;
        CasinoZombie.Kind kind; ZombieGaitSet.Tier? tier = null; CasinoZombie.MoveState? move = null; float moveValue = -1f;
        if (bossNow) { kind = CasinoZombie.Kind.Boss; healthLeft = _bossHealthLeft; _bossHealthLeft = -1f; }
        else if (_returning.Count > 0) { kind = _returning[0].kind; healthLeft = _returning[0].health; tier = _returning[0].tier; if (_returning[0].moveValue >= 0f) { move = _returning[0].move; moveValue = _returning[0].moveValue; } _returning.RemoveAt(0); }
        else kind = PickKind();
        var go = MakeZombie(kind, at);
        if (healthLeft > 0f) { var body = go.GetComponent<ZombieStandIn>(); if (body != null) body.RestoreHealth(healthLeft); }
        var z = go.GetComponent<CasinoZombie>();
        if (z == null) z = go.AddComponent<CasinoZombie>();
        z.Init(kind, pickB, player, playerSpeed, zombieSpeed, stuckSeconds);
        z.SetTier(tier ?? PickTier(kind));
        // movement state: Black Ops 1 style from the round (ZombieMovementAI), else from the speed tier as before
        if (ZombieMovementAI.Active && kind != CasinoZombie.Kind.Boss)
        {
            if (move == null) move = ZombieMovementAI.Instance.RollState(Round, out moveValue);
            z.movementValue = moveValue; z.SetMoveState(move.Value, true);
        }
        else z.SetMoveState(z.tier == ZombieGaitSet.Tier.Walk ? CasinoZombie.MoveState.Walking
                          : z.tier == ZombieGaitSet.Tier.Jog ? CasinoZombie.MoveState.Jogging : CasinoZombie.MoveState.Sprinting, true);
        _alive.Add(z);
        _spawnedInRound++;
        if (bossNow) BossArrives();
        return true;
    }

    // The boss has just come out of its spawn point: warn the player.
    void BossArrives()
    {
        _bossPending = false; _bossesSoFar++;
        _bossBannerUntil = Time.time + 4f;
        var clip = bossRoarSound != null ? bossRoarSound : BossAudio.Roar;
        if (clip == null) return;
        Stings().PlayOneShot(clip, bossRoarVolume);
    }

    int Heading(ZombieBarrier b)
    {
        int n = 0;
        foreach (var z in _alive) if (z != null && z.barrier == b && z.state != CasinoZombie.State.Chasing) n++;
        return n;
    }

    [Header("Speed tiers (Black Ops 3 style)")]
    [Tooltip("Walkers start jogging from this round (a jog: between the walk and the run).")]
    public int jogFromRound = 4;
    [Tooltip("Share of the walkers that jog in jogFromRound, growing to jogShareLate by the last round with walkers.")]
    [Range(0f, 1f)] public float jogShareEarly = 0.25f, jogShareLate = 0.75f;
    [Tooltip("Sprinters and throwers run until this round, then some sprint.")]
    public int sprintFromRound = 6;
    [Tooltip("From this round every sprinter and thrower sprints (or super sprints).")]
    public int allSprintFromRound = 12;
    [Tooltip("Super sprinters start appearing in this round...")]
    public int superSprintFromRound = 15;
    [Tooltip("...and make up this share of the fast zombies by round 25.")]
    [Range(0f, 1f)] public float superSprintShare = 0.3f;

    // Only once a jog animation exists (a Jog_ action exported from dealer_anim.blend) do walkers jog.
    static bool HasGaits(ZombieGaitSet.Tier t)
    {
        var set = ZombieGaitSet.Get(); if (set == null) return false;
        foreach (var g in set.gaits) if (g != null && g.clip != null && g.tier == t) return true;
        return false;
    }

    // Walkers walk, and from jogFromRound some jog. Sprinters and throwers run at first, sprint more and more, and late on some super sprint.
    ZombieGaitSet.Tier PickTier(CasinoZombie.Kind kind)
    {
        if (kind == CasinoZombie.Kind.Boss) return ZombieGaitSet.Tier.Walk;
        if (kind == CasinoZombie.Kind.Walker)
        {
            if (Round < jogFromRound || !HasGaits(ZombieGaitSet.Tier.Jog)) return ZombieGaitSet.Tier.Walk;
            float t = Mathf.Clamp01((Round - jogFromRound) / Mathf.Max(1f, walkersUntilRound - 1f - jogFromRound));
            return Random.value < Mathf.Lerp(jogShareEarly, jogShareLate, t) ? ZombieGaitSet.Tier.Jog : ZombieGaitSet.Tier.Walk;
        }
        if (Round >= superSprintFromRound)
        {
            float share = superSprintShare * Mathf.Clamp01((Round - superSprintFromRound + 1f) / Mathf.Max(1f, 25f - superSprintFromRound + 1f));
            if (Random.value < share) return ZombieGaitSet.Tier.SuperSprint;
        }
        if (Round >= allSprintFromRound) return ZombieGaitSet.Tier.Sprint;
        if (Round >= sprintFromRound)
        {
            float sprint = (Round - sprintFromRound + 1f) / (allSprintFromRound - sprintFromRound + 1f);
            return Random.value < sprint ? ZombieGaitSet.Tier.Sprint : ZombieGaitSet.Tier.Run;
        }
        return ZombieGaitSet.Tier.Run;
    }

    CasinoZombie.Kind PickKind()
    {
        // late rounds: no walkers at all
        if (walkersUntilRound > 0 && Round > walkersUntilRound)
            return Random.value < lateThrowerShare ? CasinoZombie.Kind.Thrower : CasinoZombie.Kind.Sprinter;
        float sprinter = Round >= sprintersFromRound ? Mathf.Min(0.5f, 0.2f + 0.05f * (Round - sprintersFromRound)) : 0f;
        float thrower = Round > sprintersFromRound ? Mathf.Min(0.25f, 0.1f + 0.03f * (Round - sprintersFromRound)) : 0f;
        float r = Random.value;
        if (r < thrower) return CasinoZombie.Kind.Thrower;
        if (r < thrower + sprinter) return CasinoZombie.Kind.Sprinter;
        return CasinoZombie.Kind.Walker;
    }

    GameObject MakeZombie(CasinoZombie.Kind kind, Vector3 floorPoint)
    {
        float health = Mathf.Round(ZombieStandIn.BaseHealth(kind) * HealthMultiplier(Round));      // the boss: eight walkers' worth
        GameObject prefab = kind == CasinoZombie.Kind.Boss ? (bossPrefab != null ? bossPrefab : walkerPrefab)
            : kind == CasinoZombie.Kind.Thrower ? throwerPrefab : kind == CasinoZombie.Kind.Sprinter ? sprinterPrefab : walkerPrefab;
        bool boss = kind == CasinoZombie.Kind.Boss;
        float height = boss ? Mathf.Min(maxBossHeight, bossHeight + bossGrowth * _bossesSoFar) : modelHeight;      // each boss is a little taller than the last
        float size = boss ? zombieSize * height / 1.8f : zombieSize;                                            // (the capsule stand-in scales with this)
        var go = prefab != null
            ? ZombieStandIn.CreateFromPrefab(prefab, kind, floorPoint, size, health, prefabScale, height, boss ? eyeGlow * 1.4f : eyeGlow)
            : ZombieStandIn.Create(kind, floorPoint + Vector3.up * 1.3f * size, size, health);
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
        var hudMatrix = Hud.Begin();          // the HUD's own size (see Hud)
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        if (Round <= 0) return;
        if (_round == null)
        {
            _round = new GUIStyle(GUI.skin.label) { fontSize = 92, alignment = TextAnchor.LowerLeft };
            if (Hud.Display != null) _round.font = Hud.Display; else _round.fontStyle = FontStyle.Bold;
            _round.normal.textColor = BannerRed;
            _roundShadow = new GUIStyle(_round); _roundShadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            _banner = new GUIStyle(_round) { fontSize = 64, alignment = TextAnchor.MiddleCenter };
            _bannerShadow = new GUIStyle(_banner); _bannerShadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }
        // The round number sits in the bottom-left corner in blood red.
        //   Round cleared: it turns white and fades all the way out and back in, over and over, ending faded out.
        //   Next round:    the new number fades in slowly, white, then darkens to blood red.
        string num = Round.ToString();
        float w = _round.CalcSize(new GUIContent(num)).x;
        Hud.RoundWidth = w;
        Color colour = BloodRed; float alpha = 1f;
        if (_nextRound >= 0f && _clearedAt >= 0f)
        {
            float t = Time.time - _clearedAt, total = Mathf.Max(2f, _nextRound - _clearedAt);
            colour = Color.Lerp(BloodRed, Color.white, Mathf.Clamp01(t / 0.6f));
            float pulse = 0.5f - 0.5f * Mathf.Cos((t - 0.6f) * Mathf.PI * 2f / 1.8f);       // 0 = fully there, 1 = gone, every 1.8 s
            if (t > 0.6f) alpha = 1f - pulse;
            alpha *= 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(total - 1.2f, total - 0.1f, t));
        }
        else
        {
            float t = Time.time - _roundShownAt - numberAppearsAfter;      // nothing until the jingle's first chime
            alpha = Mathf.SmoothStep(0f, 1f, t / 2.2f);
            colour = Color.Lerp(Color.white, BloodRed, Mathf.SmoothStep(0f, 1f, (t - 2.2f) / 2.8f));
        }
        if (alpha > 0.005f) Hud.Shadowed(new Rect(Hud.Left, Hud.H - 128f, w + 8f, 112f), num, _round, colour, alpha);
        if (Time.time < _bossBannerUntil)
        {
            float a = Mathf.Clamp01((_bossBannerUntil - Time.time) / 1f) * Mathf.Clamp01((Time.time - (_bossBannerUntil - 4f)) / 0.4f);
            var bb = new Rect(0, Hud.H * 0.22f, Hud.W, 90);
            Hud.Shadowed(bb, "THE PIT BOSS", _banner, new Color(0.8f, 0.07f, 0.04f), a);
        }
        if (Time.time < _bannerUntil && Time.time >= _roundShownAt + numberAppearsAfter)
        {
            var b = new Rect(0, Hud.H * 0.3f, Hud.W, 80);
            GUI.Label(new Rect(b.x + 3, b.y + 3, b.width, b.height), "Round " + Round, _bannerShadow);
            GUI.Label(b, "Round " + Round, _banner);
        }
    }
}
