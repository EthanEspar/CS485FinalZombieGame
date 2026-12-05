using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

// A pile of debris the player pays to clear (Zombies-style).
// On purchase the visuals sink into the floor and switch off, and every blocker collider is disabled.
public class BuyableDebris : MonoBehaviour, IInteractable, IBuyable
{
    public int cost = 1250;
    [Tooltip("What the player sees: the debris model(s). They sink and switch off when bought.")]
    public GameObject[] visuals;
    [Tooltip("Colliders that block the way until it's bought. Empty = the colliders on this object.")]
    public Collider[] blockers;
    public float clearSeconds = 1.2f;
    public float sinkDistance = 2.2f;
    public string label = "clear debris";
    public AudioClip clearSound;

    [Tooltip("Runs once when the debris has been bought (open doors, enable spawns in the next area, ...).")]
    public UnityEvent onCleared;

    public bool IsCleared { get; private set; }
    bool clearing;

    void Awake()
    {
        if (blockers == null || blockers.Length == 0) blockers = GetComponents<Collider>();
    }

    public string GetPrompt(PlayerInteractor who)
    {
        if (IsCleared || clearing) return null;
        var pts = PlayerPoints.Instance;
        if (pts != null && !pts.CanAfford(cost)) return $"Not enough points to {label} [Cost: {cost}]";
        return $"Press F to {label} [Cost: {cost}]";
    }

    public bool CanInteract(PlayerInteractor who) =>
        !IsCleared && !clearing && (PlayerPoints.Instance == null || PlayerPoints.Instance.CanAfford(cost));

    public bool TooExpensive(PlayerInteractor who) =>
        !IsCleared && !clearing && PlayerPoints.Instance != null && !PlayerPoints.Instance.CanAfford(cost);

    public void Interact(PlayerInteractor who)
    {
        if (!CanInteract(who)) return;
        if (PlayerPoints.Instance != null && !PlayerPoints.Instance.TrySpend(cost)) return;
        StartCoroutine(Clear());
    }

    IEnumerator Clear()
    {
        clearing = true;
        if (clearSound != null) AudioSource.PlayClipAtPoint(clearSound, transform.position);
        foreach (var c in blockers) if (c != null) c.enabled = false;
        foreach (var obs in GetComponentsInChildren<NavMeshObstacle>()) obs.enabled = false;

        var start = new Vector3[visuals.Length];
        for (int i = 0; i < visuals.Length; i++) if (visuals[i] != null) start[i] = visuals[i].transform.position;
        for (float t = 0f; t < 1f; t += Time.deltaTime / Mathf.Max(0.01f, clearSeconds))
        {
            float k = t * t;                                                    // speeds up as it drops
            for (int i = 0; i < visuals.Length; i++)
                if (visuals[i] != null) visuals[i].transform.position = start[i] + Vector3.down * sinkDistance * k
                                                                       + Random.insideUnitSphere * 0.03f * (1f - t);
            yield return null;
        }
        foreach (var v in visuals) if (v != null) v.SetActive(false);
        IsCleared = true; clearing = false;
        onCleared?.Invoke();
    }
}
