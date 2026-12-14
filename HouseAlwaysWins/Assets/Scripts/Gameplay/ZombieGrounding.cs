using UnityEngine;

// House Always Wins (2026-12-13): keeps a zombie's planted foot on the floor.
// Measured in Play mode before this: on flat floor the lowest point of the feet stayed 12 to 18 cm above the ground, even
// while a foot was planted. Two causes: the NavMeshAgent carries the zombie's root 4 to 8 cm above the real floor (the
// NavMesh surface is approximate), and the dealer's walk keeps its feet about 11 cm above the root.
// Every frame this finds the floor under the zombie and the lowest foot joint (toe / ball), remembers the lowest the feet
// went over the last moment (so a run's airborne phase is kept, only the planted foot is matched), and moves the model up
// or down so that the sole of that foot (2.9 cm under the joint, measured on the model) meets the floor. It is smoothed, so
// stairs and the barrier step don't make it jump, and it lets go while the zombie climbs, hops a ledge or is dead.
[DefaultExecutionOrder(1000)]          // after the Animator and ZombieProportions have posed the feet
public class ZombieGrounding : MonoBehaviour
{
    [Tooltip("How far the sole of the shoe is below the lowest foot joint, in metres.")]
    public float soleBelowJoint = 0.029f;
    [Tooltip("How fast the remembered lowest foot point may rise (m/s). Lower keeps more of a run's bounce.")]
    public float lowRise = 0.3f;
    [Tooltip("How fast the model may move up or down to meet the floor (m/s).")]
    public float follow = 0.8f;
    [Tooltip("The most the model may be moved down / up, in metres.")]
    public float maxDown = 0.35f, maxUp = 0.12f;

    Transform model; Transform[] feet; CasinoZombie zombie;
    float low = float.NaN, offset;
    int mask;
    readonly RaycastHit[] hits = new RaycastHit[8];

    /// How far the model is moved from the zombie's root right now (negative = down).
    public float Offset => offset;

    void Start()
    {
        model = transform.Find("Model");
        zombie = GetComponent<CasinoZombie>();
        var list = new System.Collections.Generic.List<Transform>();
        if (model != null)
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
            {
                string n = t.name.ToLowerInvariant();
                if (n.Contains("toe") || n.Contains("ball")) list.Add(t);
            }
        if (list.Count == 0 && model != null)
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.ToLowerInvariant().Contains("foot")) list.Add(t);
        feet = list.ToArray();
        mask = ~0;
        foreach (var n in new[] { "PlayerClip", "Interact", "Projectile", "Ignore Raycast", "Player" }) { int l = LayerMask.NameToLayer(n); if (l >= 0) mask &= ~(1 << l); }
        if (model != null) offset = model.localPosition.y;
    }

    void LateUpdate()
    {
        if (model == null || feet.Length == 0) return;
        if (zombie != null && !zombie.enabled) return;                       // dead: the death animation keeps where it is
        float dt = Time.deltaTime;
        float target = 0f;
        bool free = zombie == null || zombie.state == CasinoZombie.State.Climbing || zombie.state == CasinoZombie.State.Hopping;
        if (!free && FloorBelow(out float floor))
        {
            float foot = float.MaxValue;
            foreach (var f in feet) if (f != null && f.position.y < foot) foot = f.position.y;
            float rel = foot - offset - transform.position.y;                   // where the lowest foot joint would be with no correction
            low = float.IsNaN(low) ? rel : Mathf.Min(low + lowRise * dt, rel);
            target = (floor - transform.position.y) - (low - soleBelowJoint);
            target = Mathf.Clamp(target, -maxDown, maxUp);
        }
        offset = Mathf.MoveTowards(offset, target, follow * dt);
        var p = model.localPosition; p.y = offset; model.localPosition = p;
    }

    bool FloorBelow(out float y)
    {
        y = 0f;
        Vector3 from = transform.position + Vector3.up * 0.5f;
        int n = Physics.RaycastNonAlloc(from, Vector3.down, hits, 1.3f, mask, QueryTriggerInteraction.Ignore);
        bool found = false;
        for (int i = 0; i < n; i++)
        {
            var h = hits[i];
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (h.collider.attachedRigidbody != null && h.collider.attachedRigidbody.GetComponent<CasinoZombie>() != null) continue;
            if (h.collider.GetComponentInParent<CasinoZombie>() != null) continue;   // another zombie
            if (!found || h.point.y > y) { y = h.point.y; found = true; }
        }
        return found;
    }
}
