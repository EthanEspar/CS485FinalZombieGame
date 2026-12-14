using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/* A boarded-up doorway between a hidden zombie spawn room and the map (Zombies-style window).
   Zombies walk up to it on their side, pull the boards off one at a time, and only then climb through.
   The player can hold F on it to nail boards back, one at a time, and earns a few points per board.
   The setup menu makes one of these per barrier and fills in every reference.

   Two barriers are in the elevator shaft, one on each floor, in the wall opposite that floor's door (Elevator Stop).
   They only count while the car is stopped on their floor: the car is the room they open into. Zombies come out of
   them while the player is in the car or near the elevator on that floor, climb into the car and walk out through its
   doors; the player can only repair them from the car. */
public class ZombieBarrier : MonoBehaviour, IHoldInteractable
{
    public Transform[] boards;
    public Transform zombieSide;
    public Transform playerSide;
    public Transform spawnPoint;
    [Tooltip("While on, no zombie comes out of this barrier, wherever the player stands. The stage curtain keeps the two stage barriers like this until the slot machine is rebuilt.")]
    public bool sealedOff;

    public enum ElevatorStop { None, Top, Bottom }
    [Tooltip("For the two barriers in the elevator shaft: the floor this one is on. None = an ordinary barrier. Left on None, it is worked out from the object's name (Barrier_ElevatorTop / Barrier_ElevatorBottom).")]
    public ElevatorStop elevatorStop;
    /// True for the two barriers in the elevator shaft.
    public bool InElevator => elevatorStop != ElevatorStop.None;
    /// For an elevator barrier: is the car stopped on this barrier's floor right now? (Always true for ordinary barriers.)
    public bool CarHere
    {
        get
        {
            if (!InElevator) return true;
            var lift = ElevatorController.Instance;
            return lift != null && !lift.IsMoving && lift.IsAtTop == (elevatorStop == ElevatorStop.Top);
        }
    }

    [Header("Zombies")]
    public float sillHeight = 1.45f;
    public int maxAttackers = 3;
    public float boardFlySeconds = 0.55f;

    [Header("Repair")]
    public float repairSecondsPerBoard = 1.1f;
    public int pointsPerBoard = 10;
    public int maxRepairPointsPerRound = 60;

    public AudioClip tearSound, repairSound;

    class Board { public Transform t; public Vector3 pos; public Quaternion rot; public Vector3 pivot; public bool up = true; public bool moving; }
    readonly List<Board> _boards = new List<Board>();
    readonly List<CasinoZombie> _attackers = new List<CasinoZombie>();
    CasinoZombie _climber;
    int _paidRound = -1, _paidThisRound;

    public int BoardCount => _boards.Count;
    public int BoardsUp { get { int n = 0; foreach (var b in _boards) if (b.up) n++; return n; } }
    public bool Busy { get { foreach (var b in _boards) if (b.moving) return true; return false; } }
    public int Attackers => _attackers.Count;
    public Vector3 ZombieSidePoint => zombieSide != null ? zombieSide.position : transform.position;
    public Vector3 PlayerSidePoint => playerSide != null ? playerSide.position : transform.position;
    /// Unit vector from the spawn room through the doorway into the map.
    public Vector3 Through { get { var d = PlayerSidePoint - ZombieSidePoint; d.y = 0f; return d.sqrMagnitude > 1e-4f ? d.normalized : transform.forward; } }

    void Awake()
    {
        if (elevatorStop == ElevatorStop.None)
        {
            if (name.Contains("ElevatorTop")) elevatorStop = ElevatorStop.Top;
            else if (name.Contains("ElevatorBottom")) elevatorStop = ElevatorStop.Bottom;
        }
        if (boards == null) return;
        foreach (var t in boards)
        {
            if (t == null) continue;
            var r = t.GetComponent<Renderer>();
            _boards.Add(new Board { t = t, pos = t.position, rot = t.rotation, pivot = r != null ? r.bounds.center : t.position });
        }
    }

    // zombies
    /// A zombie asks for a place at the boards. offset = where to stand, sideways along the doorway.
    public bool TryStartAttack(CasinoZombie z, out Vector3 standAt)
    {
        _attackers.RemoveAll(a => a == null);
        standAt = ZombieSidePoint;
        int i = _attackers.IndexOf(z);
        if (i < 0)
        {
            if (_attackers.Count >= Mathf.Max(1, maxAttackers)) return false;
            _attackers.Add(z); i = _attackers.Count - 1;
        }
        Vector3 side = Vector3.Cross(Vector3.up, Through);
        float[] lanes = { 0f, -0.75f, 0.75f, -1.4f, 1.4f };
        standAt += side * lanes[Mathf.Min(i, lanes.Length - 1)];
        return true;
    }

    public void Leave(CasinoZombie z)
    {
        _attackers.Remove(z);
        if (_climber == z) _climber = null;
    }

    /// Pulls one board off. False if there was nothing to pull.
    public bool TearBoard()
    {
        Board pick = null;
        foreach (var b in _boards) if (b.up && !b.moving) { pick = b; if (Random.value < 0.4f) break; }
        if (pick == null) return false;
        pick.up = false;
        StartCoroutine(Fly(pick, false));
        if (tearSound != null) AudioSource.PlayClipAtPoint(tearSound, pick.pivot);
        else GameSfx.PlayAnyAt("BoardTear", pick.pivot, 1f);
        return true;
    }

    /// One zombie at a time may climb through, and only when every board is off.
    public bool TryStartClimb(CasinoZombie z)
    {
        if (_climber != null && _climber != z) return false;
        if (BoardsUp > 0 || Busy) return false;
        if (!CarHere) return false;                     // nothing to climb into: the car is on the other floor or moving
        _climber = z; return true;
    }

    // the player
    public float HoldSeconds => repairSecondsPerBoard;

    public string GetPrompt(PlayerInteractor who)
    {
        if (BoardsUp >= BoardCount || BoardCount == 0) return null;
        if (_climber != null || !CarHere) return null;
        return $"Hold F to repair the barrier ({BoardsUp}/{BoardCount} boards)";
    }

    public bool CanInteract(PlayerInteractor who)
    {
        if (_climber != null || !CarHere) return false;
        foreach (var b in _boards) if (!b.up && !b.moving) return true;
        return false;
    }

    public void Interact(PlayerInteractor who)
    {
        Board pick = null;
        foreach (var b in _boards) if (!b.up && !b.moving) { pick = b; break; }
        if (pick == null || _climber != null) return;
        pick.up = true;                          // counts as back up straight away, so zombies have to pull it again
        StartCoroutine(Fly(pick, true));
        if (repairSound != null) AudioSource.PlayClipAtPoint(repairSound, pick.pivot);
        else GameSfx.Play("Repair", 0.8f);          // the last blow as the board goes home (the hammering before it is PlayerInteractor's)

        int round = ZombieDirector.Instance != null ? ZombieDirector.Instance.Round : 0;
        if (round != _paidRound) { _paidRound = round; _paidThisRound = 0; }
        if (PlayerPoints.Instance != null && _paidThisRound + pointsPerBoard <= maxRepairPointsPerRound)
        {
            PlayerPoints.Instance.Add(pointsPerBoard); _paidThisRound += pointsPerBoard;
            GameSfx.Play("Purchase", GameSfx.PurchaseVolume, 0.18f);      // the points: a cha-ching just after the blow
        }
    }

    // board animation
    // Tearing: the plank is yanked into the spawn room, tumbles and drops. Repairing: it swings up from the map side into place.
    IEnumerator Fly(Board b, bool repair)
    {
        b.moving = true;
        Vector3 through = Through;
        Vector3 axis = Vector3.Cross(Vector3.up, through) * (Random.value < 0.5f ? 1f : -1f) + Vector3.up * Random.Range(-0.4f, 0.4f);
        float spin = Random.Range(110f, 200f);
        if (repair) b.t.gameObject.SetActive(true);
        float dur = Mathf.Max(0.05f, repair ? boardFlySeconds * 0.8f : boardFlySeconds);
        for (float t = 0f; t < 1f; t += Time.deltaTime / dur)
        {
            float k = repair ? 1f - Mathf.SmoothStep(0f, 1f, t) : t; // k: 0 = nailed in place, 1 = fully off
            Vector3 offset = repair
                ? through * (0.55f * k) + Vector3.down * (0.35f * k) // comes in from the player's side
                : -through * (1.1f * k) + Vector3.down * (1.5f * k * k); // goes out towards the zombies
            Place(b, offset, Quaternion.AngleAxis((repair ? 35f : spin) * k, axis));
            yield return null;
        }
        if (repair) Place(b, Vector3.zero, Quaternion.identity);
        else { b.t.gameObject.SetActive(false); Place(b, Vector3.zero, Quaternion.identity); }
        b.moving = false;
    }

    // The planks' meshes sit in world space with their origin far away, so turn them about the plank's own middle.
    static void Place(Board b, Vector3 offset, Quaternion turn)
    {
        b.t.rotation = turn * b.rot;
        b.t.position = b.pivot + turn * (b.pos - b.pivot) + offset;
    }
}
