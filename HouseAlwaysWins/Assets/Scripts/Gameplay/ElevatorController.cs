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

    Vector3 topPos, bottomPos;
    readonly Dictionary<Transform, Vector3> doorDir = new Dictionary<Transform, Vector3>();
    Vector3 dialCenter, dialAxis; float dialAngle;

    void Awake()
    {
        if (car == null) { Debug.LogWarning("[Elevator] No car assigned: run House Always Wins > Set Up Elevator And Debris."); enabled = false; return; }
        topPos = car.position;
        bottomPos = bottomStop != null ? bottomStop.position : topPos + Vector3.down * 7f;
        SetupDoorPair(topDoors); SetupDoorPair(bottomDoors);
        if (dialNeedle != null && dialFace != null)
        {
            dialCenter = dialFace.bounds.center;
            Vector3 toward = dialCenter - topPos; toward.y = 0f;
            dialAxis = toward.sqrMagnitude > 1e-4f ? toward.normalized : Vector3.forward;   // the dial faces away from the shaft
            RotateDial(dialTopAngle);
        }
        // start: parked at the top, top doors open, bottom doors and the rear gate closed
        MoveDoors(topDoors, 1f);
    }

    // Is a point inside the car? Zombie spawners can use this to never spawn in the elevator.
    public bool ContainsPoint(Vector3 p)
    {
        if (carBody == null) return false;
        var b = carBody.bounds; b.Expand(new Vector3(-0.1f, 0.2f, -0.1f));
        return b.Contains(p);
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
        IsBusy = true;
        // 1) close the doors on this floor (and the rear gate if we're at the bottom)
        Play(doorSound);
        yield return AnimateDoors(IsAtTop ? topDoors : bottomDoors, 1f, 0f, !IsAtTop ? -1 : 0);
        yield return new WaitForSeconds(pauseSeconds);

        // 2) travel, carrying the player if they're in the car
        var rider = FindRider();
        Vector3 from = car.position, to = toTop ? topPos : bottomPos;
        float a0 = dialAngle, a1 = toTop ? dialTopAngle : dialBottomAngle;
        if (audioSource != null && motorLoop != null) { audioSource.clip = motorLoop; audioSource.loop = true; audioSource.Play(); }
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
        IsAtTop = toTop;
        Play(arriveDing);
        yield return new WaitForSeconds(pauseSeconds);

        // 3) open the doors on the new floor (the rear gate opens at the bottom)
        Play(doorSound);
        yield return AnimateDoors(toTop ? topDoors : bottomDoors, 0f, 1f, toTop ? 0 : 1);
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

    void SetupDoorPair(Transform[] pair)
    {
        if (pair == null || pair.Length == 0) return;
        Vector3 mid = Vector3.zero; int n = 0;
        foreach (var d in pair) if (d != null) { mid += Center(d); n++; }
        if (n == 0) return; mid /= n;
        foreach (var d in pair)
        {
            if (d == null) continue;
            Vector3 dir = Center(d) - mid; dir.y = 0f;
            doorDir[d] = dir.sqrMagnitude > 1e-4f ? dir.normalized : d.right;
            openAmount[d] = 0f;
        }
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
