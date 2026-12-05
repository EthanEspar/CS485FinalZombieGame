using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ElevatorController : MonoBehaviour
{
    public static ElevatorController Instance { get; private set; }

    [Header("Car")]
    public Transform car;
    public Transform bottomStop;
    public Renderer carBody;

    [Header("Doors")]
    public Transform[] topDoors;
    public Transform[] bottomDoors;
    public Transform rearGate;
    public float doorSlide = 1.45f;
    public float gateLift = 2.45f;
    public float doorSeconds = 1.1f;

    [Header("Ride")]
    public float travelSeconds = 6f;
    public float pauseSeconds = 0.4f;

    [Header("Floor dial (optional)")]
    public Transform dialNeedle;
    public Renderer dialFace;
    public float dialTopAngle = 60f, dialBottomAngle = -60f;

    [Header("Sounds (optional)")]
    public AudioSource audioSource;
    public AudioClip doorSound, motorLoop, arriveDing;

    public bool IsAtTop { get; private set; } = true;
    public bool IsBusy { get; private set; }
    /// True only while the car is travelling between the floors, with its doors shut.
    public bool IsMoving { get; private set; }
    /// The floor the car is on, or the one it is on its way to.
    public bool HeadingTop { get; private set; } = true;
    /// Height of the car's floor right now.
    public float FloorY => car != null ? car.position.y + floorOffset : 0f;

    Vector3 topPos, bottomPos;
    Vector3 topDoorMid, bottomDoorMid, carCentreOffset;      // for DoorPoints
    bool hasTopDoorMid, hasBottomDoorMid;
    float floorOffset;                                       // the car's floor, measured from the car's pivot
    readonly Dictionary<Transform, Vector3> doorDir = new Dictionary<Transform, Vector3>();
    Vector3 dialCenter, dialAxis; float dialAngle;

    void Awake()
    {
        if (car == null) { Debug.LogWarning("[Elevator] No car assigned: run House Always Wins > Set Up Elevator And Debris."); enabled = false; return; }
        Instance = this;       // zombies and the spawner find the elevator through this (it was never set before 2026-12-03, so they ignored the car)
        topPos = car.position;
        bottomPos = bottomStop != null ? bottomStop.position : topPos + Vector3.down * 7f;
        hasTopDoorMid = SetupDoorPair(topDoors, out topDoorMid);
        hasBottomDoorMid = SetupDoorPair(bottomDoors, out bottomDoorMid);
        if (carBody != null) carCentreOffset = carBody.bounds.center - topPos;
        if (dialNeedle != null && dialFace != null)
        {
            dialCenter = dialFace.bounds.center;
            Vector3 toward = dialCenter - topPos; toward.y = 0f;
            dialAxis = toward.sqrMagnitude > 1e-4f ? toward.normalized : Vector3.forward;   // the dial faces away from the shaft
            RotateDial(dialTopAngle);
        }
        // start: parked at the top, top doors open, bottom doors closed. The rear gate is up whenever the car is parked
        // (on the top floor it uncovers the boarded doorway behind the car) and comes down for the ride.
        MoveDoors(topDoors, 1f);
        SetGate(1f);
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        // Where the car's floor is, measured from its pivot: look straight down from the middle of the car.
        // (Zombies inside the car stand at this height. The pivot itself is at floor level, so this is a small correction.)
        if (carBody == null) return;
        float nearest = float.MaxValue;
        foreach (var h in Physics.RaycastAll(carBody.bounds.center, Vector3.down, carBody.bounds.extents.y + 0.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (!h.collider.transform.IsChildOf(car) || h.distance >= nearest) continue;
            float off = h.point.y - car.position.y;
            if (off > -0.5f && off < 0.6f) { nearest = h.distance; floorOffset = off; }
        }
    }

    // Is a point inside the car? Zombie spawners can use this to never spawn in the elevator.
    public bool ContainsPoint(Vector3 p)
    {
        if (carBody == null) return false;
        var b = carBody.bounds; b.Expand(new Vector3(-0.1f, 0.2f, -0.1f));
        return b.Contains(p);
    }

    /// Where someone on foot gets in and out on a floor: a spot on the landing just outside the doorway and a spot
    /// just inside the car. Zombies use these, because there is no NavMesh inside the car.
    /// False if that floor's doors were never wired up.
    public bool DoorPoints(bool top, out Vector3 outside, out Vector3 inside)
    {
        outside = inside = Vector3.zero;
        if (car == null || !(top ? hasTopDoorMid : hasBottomDoorMid)) return false;
        Vector3 stop = top ? topPos : bottomPos;
        Vector3 mid = top ? topDoorMid : bottomDoorMid;
        Vector3 outward = mid - (stop + carCentreOffset); outward.y = 0f;      // from the middle of the car out through the doors
        if (outward.sqrMagnitude < 0.01f) return false;
        outward.Normalize();
        mid.y = stop.y + floorOffset;
        outside = mid + outward * 0.75f;
        inside = mid - outward * 1f;
        return true;
    }

    /// The nearest point that is still inside the car's walls.
    public Vector3 ClampToCar(Vector3 p, float margin)
    {
        if (carBody == null) return p;
        var b = carBody.bounds;
        if (b.size.x > margin * 2f) p.x = Mathf.Clamp(p.x, b.min.x + margin, b.max.x - margin);
        if (b.size.z > margin * 2f) p.z = Mathf.Clamp(p.z, b.min.z + margin, b.max.z - margin);
        return p;
    }

    public void SendToOtherFloor() { if (!IsBusy) StartCoroutine(Ride(!IsAtTop)); }

    public void Call(bool toTop)
    {
        if (IsBusy) return;
        if (toTop == IsAtTop) return; // already here
        StartCoroutine(Ride(toTop));
    }

    IEnumerator Ride(bool toTop)
    {
        IsBusy = true; HeadingTop = toTop;
        // 1) close the doors on this floor (and the rear gate if we're at the bottom)
        Play(doorSound);
        yield return AnimateDoors(IsAtTop ? topDoors : bottomDoors, 1f, 0f, -1);
        yield return new WaitForSeconds(pauseSeconds);

        // 2) travel, carrying the player if they're in the car
        var rider = FindRider();
        Vector3 from = car.position, to = toTop ? topPos : bottomPos;
        float a0 = dialAngle, a1 = toTop ? dialTopAngle : dialBottomAngle;
        if (audioSource != null && motorLoop != null) { audioSource.clip = motorLoop; audioSource.loop = true; audioSource.Play(); }
        IsMoving = true;
        for (float t = 0f; t < 1f;)
        {
            t = Mathf.Min(1f, t + Time.deltaTime / Mathf.Max(0.1f, travelSeconds));
            Vector3 next = Vector3.Lerp(from, to, Mathf.SmoothStep(0f, 1f, t));
            Vector3 delta = next - car.position;
            car.position = next;
            if (rider != null)
            {
                bool was = rider.enabled; rider.enabled = false; // CharacterController must be off to teleport
                rider.transform.position += delta;
                rider.enabled = was;
            }
            if (dialNeedle != null) RotateDial(Mathf.Lerp(a0, a1, t));
            yield return null;
        }
        if (audioSource != null && audioSource.loop) { audioSource.Stop(); audioSource.loop = false; }
        IsAtTop = toTop; IsMoving = false;
        Play(arriveDing);
        yield return new WaitForSeconds(pauseSeconds);

        // 3) open the doors on the new floor (the rear gate opens at the bottom)
        Play(doorSound);
        yield return AnimateDoors(toTop ? topDoors : bottomDoors, 0f, 1f, 1);
        IsBusy = false;
    }

    CharacterController FindRider()
    {
        var player = FindAnyObjectByType<PlayerInteractor>();
        if (player == null || player.Controller == null) return null;
        Vector3 p = player.transform.position + Vector3.up * 0.9f;
        return ContainsPoint(p) ? player.Controller : null;
    }

    // doors
    readonly Dictionary<Transform, float> openAmount = new Dictionary<Transform, float>();

    // Works out which way each door slides. Also gives the middle of the (closed) doorway.
    bool SetupDoorPair(Transform[] pair, out Vector3 mid)
    {
        mid = Vector3.zero;
        if (pair == null || pair.Length == 0) return false;
        int n = 0;
        foreach (var d in pair) if (d != null) { mid += Center(d); n++; }
        if (n == 0) return false;
        mid /= n;
        foreach (var d in pair)
        {
            if (d == null) continue;
            Vector3 dir = Center(d) - mid; dir.y = 0f;
            doorDir[d] = dir.sqrMagnitude > 1e-4f ? dir.normalized : d.right;
            openAmount[d] = 0f;
        }
        return true;
    }

    static Vector3 Center(Transform t)
    {
        var r = t.GetComponent<Renderer>();
        return r != null ? r.bounds.center : t.position;
    }

    // gateMode: 0 = leave the gate alone, 1 = open it with the doors, -1 = close it with the doors
    IEnumerator AnimateDoors(Transform[] pair, float from, float to, int gateMode)
    {
        float gFrom = gateMode == 1 ? 0f : 1f, gTo = gateMode == 1 ? 1f : 0f;
        for (float t = 0f; t < 1f;)
        {
            t = Mathf.Min(1f, t + Time.deltaTime / Mathf.Max(0.05f, doorSeconds));
            float k = Mathf.SmoothStep(0f, 1f, t);
            MoveDoors(pair, Mathf.Lerp(from, to, k));
            if (gateMode != 0) SetGate(Mathf.Lerp(gFrom, gTo, k));
            yield return null;
        }
    }

    void MoveDoors(Transform[] pair, float open)
    {
        if (pair == null) return;
        foreach (var d in pair)
        {
            if (d == null || !doorDir.ContainsKey(d)) continue;
            float was = openAmount[d];
            d.position += doorDir[d] * doorSlide * (open - was);
            openAmount[d] = open;
        }
    }

    float gateOpen;
    void SetGate(float open)
    {
        if (rearGate == null) return;
        rearGate.position += Vector3.up * gateLift * (open - gateOpen);
        gateOpen = open;
    }

    // dial + sound
    void RotateDial(float angle)
    {
        dialNeedle.RotateAround(dialCenter, dialAxis, angle - dialAngle);
        dialAngle = angle;
    }

    void Play(AudioClip clip)
    {
        if (clip == null) return;
        if (audioSource != null) audioSource.PlayOneShot(clip);
        else AudioSource.PlayClipAtPoint(clip, car.position);
    }
}
