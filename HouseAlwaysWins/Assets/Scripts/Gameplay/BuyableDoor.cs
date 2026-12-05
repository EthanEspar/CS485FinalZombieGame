using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

/* A double door the player pays to open (Zombies-style). The setup menu creates one object per door, in the middle of the
doorway, with a trigger box the player looks at. Its blue arrow (forward) points from the side with the buy point into
the room behind the door. The two leaves swing away from whoever opens it.
A locked door has no price: something else opens it (the Showroom door opens when the slot machine is rebuilt). */
public class BuyableDoor : MonoBehaviour, IInteractable, IBuyable
{
    public int cost = 1250;
    [Tooltip("Shown in the prompt: \"Press F to open the <doorName> door\".")]
    public string doorName = "";
    [Tooltip("Everything that moves with the left leaf (the leaf and its brass).")]
    public Transform[] leftLeaf;
    [Tooltip("Everything that moves with the right leaf.")]
    public Transform[] rightLeaf;
    public float openAngle = 100f;
    public float openSeconds = 0.9f;

    [Header("Rules")]
    [Tooltip("Locked doors can't be bought. Call Unlock() or Open() from something else (the slot machine quest).")]
    public bool locked;
    public string lockedPrompt = "This door is locked";
    [Tooltip("One-way door: it can only be bought from the side with the buy point (behind this object's blue arrow).")]
    public bool onlyFromBuySide;
    public string wrongSidePrompt = "This door only opens from the other side";

    [Header("Blocking")]
    [Tooltip("Colliders that block the doorway while it is shut. They switch off when it opens.")]
    public Collider[] blockers;

    public AudioClip openSound;
    [Tooltip("Runs once when the door opens.")]
    public UnityEvent onOpened;

    public bool IsOpen { get; private set; }
    bool opening;

    string Label => string.IsNullOrEmpty(doorName) ? "door" : doorName + " door";

    bool OnBuySide(PlayerInteractor who) =>
        who == null || Vector3.Dot(who.transform.position - transform.position, transform.forward) <= 0f;

    public string GetPrompt(PlayerInteractor who)
    {
        if (IsOpen || opening) return null;
        if (locked) return lockedPrompt;
        if (onlyFromBuySide && !OnBuySide(who)) return wrongSidePrompt;
        var pts = PlayerPoints.Instance;
        if (pts != null && !pts.CanAfford(cost)) return $"Not enough points to open the {Label} [Cost: {cost}]";
        return $"Press F to open the {Label} [Cost: {cost}]";
    }

    public bool CanInteract(PlayerInteractor who)
    {
        if (IsOpen || opening || locked) return false;
        if (onlyFromBuySide && !OnBuySide(who)) return false;
        return PlayerPoints.Instance == null || PlayerPoints.Instance.CanAfford(cost);
    }

    /// Everything else about the door would let it be bought, but the player hasn't the points.
    public bool TooExpensive(PlayerInteractor who)
    {
        if (IsOpen || opening || locked) return false;
        if (onlyFromBuySide && !OnBuySide(who)) return false;
        return PlayerPoints.Instance != null && !PlayerPoints.Instance.CanAfford(cost);
    }

    public void Interact(PlayerInteractor who)
    {
        if (!CanInteract(who)) return;
        if (PlayerPoints.Instance != null && !PlayerPoints.Instance.TrySpend(cost)) return;
        Open(who != null ? who.transform : null);
    }

    public void Unlock() { locked = false; }

    /// Opens the door for free (used by the quest). opener decides which way the leaves swing; null = into the room behind.
    public void Open(Transform opener = null)
    {
        if (IsOpen || opening) return;
        locked = false;
        GameSfx.PlayAt("DoorOpen", transform.position);
        Vector3 away = transform.forward;
        if (opener != null && Vector3.Dot(opener.position - transform.position, transform.forward) > 0f) away = -away;
        StartCoroutine(Swing(away));
    }

    IEnumerator Swing(Vector3 away)
    {
        opening = true;
        if (openSound != null) AudioSource.PlayClipAtPoint(openSound, transform.position);
        // let the player and the zombies through straight away
        if (blockers != null) foreach (var c in blockers) if (c != null) c.enabled = false;
        foreach (var obs in GetComponentsInChildren<NavMeshObstacle>()) obs.enabled = false;
        foreach (var c in GetComponents<Collider>()) c.enabled = false;

        Vector3 centre = transform.position;
        float aL = Hinge(leftLeaf, centre, away, out Vector3 hL);
        float aR = Hinge(rightLeaf, centre, away, out Vector3 hR);
        float done = 0f;
        while (done < 1f)
        {
            float next = Mathf.Min(1f, done + Time.deltaTime / Mathf.Max(0.05f, openSeconds));
            float step = Mathf.SmoothStep(0f, 1f, next) - Mathf.SmoothStep(0f, 1f, done);
            Turn(leftLeaf, hL, aL * step); Turn(rightLeaf, hR, aR * step);
            done = next;
            yield return null;
        }
        IsOpen = true; opening = false;
        onOpened?.Invoke();
    }

    // Finds the hinge (the leaf's outer edge) and the signed angle that swings the leaf towards 'away'.
    float Hinge(Transform[] leaf, Vector3 doorCentre, Vector3 away, out Vector3 hinge)
    {
        hinge = doorCentre;
        if (leaf == null || leaf.Length == 0 || leaf[0] == null) return 0f;
        var r = leaf[0].GetComponent<Renderer>();
        Vector3 c = r != null ? r.bounds.center : leaf[0].position;
        Vector3 outward = c - doorCentre; outward.y = 0f;
        float half = outward.magnitude;                     // the leaf's middle is half a leaf away from the door's middle
        if (half < 0.01f) return 0f;
        outward /= half;
        hinge = c + outward * half; hinge.y = c.y;
        Vector3 toFree = -outward;                           // from the hinge towards the leaf's free edge
        float sign = Mathf.Sign(Vector3.Dot(Vector3.Cross(Vector3.up, toFree), away));
        return openAngle * (sign == 0f ? 1f : sign);
    }

    static void Turn(Transform[] leaf, Vector3 hinge, float degrees)
    {
        if (leaf == null) return;
        foreach (var t in leaf) if (t != null) t.RotateAround(hinge, Vector3.up, degrees);
    }
}
