using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

// Sits on the thrown-card prefab (Assets/Prefabs/ThrownCard). Two jobs, neither of which changes the team's card scripts:
//
// 1. The team's CardProjectile only tells a zombie "take this much damage", so a zombie that gets hit looks up the card
//    that hit it here to see where it struck (head or body).
//
// 2. It decides what the card hits. The team's card is one big flat box (0.55 x 0.8 m) that is destroyed by the first
//    thing it touches. That is generous for hitting zombies, which is good, but the same big box also clipped table
//    tops, stool backs and door frames, so a card aimed over a blackjack table rarely got across; and being a thin
//    trigger moving half a metre a step, it could skip straight through a thin door. So the card's own box is switched
//    off and this checks the path flown each physics step instead:
//      - the world blocks the card on its centre line only (a thin ray), so it flies over anything it visibly clears,
//        and nothing thin can be skipped. Solid doors (the elevator's included) stop it; invisible player blockers
//        and trigger volumes don't.
//      - zombies are hit if they are within Hit Radius of the line, as generous as before.
//    Whatever is hit is handed to the team's own CardProjectile.OnTriggerEnter, so the damage, the Joker rule and the
//    card's removal are exactly the team's code. If that method is ever renamed, the card's own box is left on and
//    everything works the old way.
public class ThrownCardTag : MonoBehaviour
{
    public static readonly List<ThrownCardTag> Active = new List<ThrownCardTag>();

    [Tooltip("A zombie this close to the card's flight line is hit (metres). The team's card box was 0.55 x 0.8 m.")]
    public float hitRadius = 0.28f;

    Rigidbody body;
    CardProjectile card;
    Vector3 last;
    bool sweeping;
    int mask;

    static MethodInfo teamHit; static bool looked;
    static readonly RaycastHit[] hits = new RaycastHit[32];
    static readonly object[] arg = new object[1];

    void Awake()
    {
        body = GetComponent<Rigidbody>();
        card = GetComponent<CardProjectile>();
        if (!looked)
        {
            looked = true;
            teamHit = typeof(CardProjectile).GetMethod("OnTriggerEnter", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(Collider) }, null);
            if (teamHit == null) Debug.LogWarning("[ThrownCardTag] CardProjectile no longer has OnTriggerEnter(Collider): cards use their own box collider again.");
        }
        var box = GetComponent<Collider>();
        if (teamHit != null && card != null && body != null && box != null)
        {
            box.enabled = false;
            sweeping = true;
        }
        mask = ~0;
        foreach (var n in new[] { "Player", "PlayerClip", "Projectile", "Ignore Raycast", "TransparentFX", "UI" })
        {
            int layer = LayerMask.NameToLayer(n);
            if (layer >= 0) mask &= ~(1 << layer);
        }
    }

    void OnEnable() { Active.Add(this); last = transform.position; }
    void OnDisable() { Active.Remove(this); }

    /// The direction the card is flying in.
    public Vector3 Direction
    {
        get
        {
            Vector3 v = body != null ? body.linearVelocity : Vector3.zero;
            return v.sqrMagnitude > 0.01f ? v.normalized : transform.forward;
        }
    }

    /// The card closest to a point, or null if none is within reach.
    public static ThrownCardTag Nearest(Vector3 point, float within)
    {
        ThrownCardTag best = null; float bd = within * within;
        for (int i = 0; i < Active.Count; i++)
        {
            var c = Active[i];
            if (c == null) continue;
            float d = (c.transform.position - point).sqrMagnitude;
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    // Each physics step: first the stretch actually flown since the last one (in case something changed the card's
    // course), then the stretch it is about to fly. Looking ahead means the card is stopped before it is ever drawn on
    // the far side of a door or a zombie.
    void FixedUpdate()
    {
        if (!sweeping) return;
        Vector3 now = body.position, flown = now - last;
        float dist = flown.magnitude;
        if (dist > 1e-4f && Sweep(last, flown / dist, dist)) return;
        last = now;
        Vector3 v = body.linearVelocity;
        float ahead = v.magnitude * Time.fixedDeltaTime;
        if (ahead > 1e-4f && Sweep(now, v.normalized, ahead)) return;
        last = now + v * Time.fixedDeltaTime;
    }

    // What is on this stretch? True if the card hit something (and is being removed).
    bool Sweep(Vector3 from, Vector3 dir, float dist)
    {
        // the nearest solid thing on the centre line
        float wallAt = float.MaxValue; Collider wall = null;
        int n = Physics.RaycastNonAlloc(from, dir, hits, dist, mask, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c == null || c.attachedRigidbody == body || IsZombie(c)) continue;
            if (hits[i].distance < wallAt) { wallAt = hits[i].distance; wall = c; }
        }

        // the nearest zombie within reach of the line, measured to where the card touches it so a wall in front still counts
        float zombieAt = float.MaxValue; Collider zombie = null;
        n = Physics.SphereCastNonAlloc(from, hitRadius, dir, hits, dist, mask, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            var c = hits[i].collider;
            if (c == null || !IsZombie(c)) continue;
            float at = hits[i].distance <= 0f ? 0f : Mathf.Max(0f, Vector3.Dot(hits[i].point - from, dir));     // distance 0 = it already overlapped
            if (at < zombieAt) { zombieAt = at; zombie = c; }
        }

        if (zombie != null && zombieAt <= wallAt) { Hit(zombie, from + dir * Mathf.Min(zombieAt, dist)); return true; }
        if (wall != null) { Hit(wall, from + dir * wallAt); return true; }
        return false;
    }

    static bool IsZombie(Collider c)
    {
        foreach (var m in c.GetComponentsInParent<MonoBehaviour>())
            if (m is ICardDamageable) return true;
        return false;
    }

    // Hands the hit to the team's card script, which deals the damage (if it is a zombie) and removes the card.
    void Hit(Collider what, Vector3 at)
    {
        sweeping = false;
        transform.position = at;
        arg[0] = what;
        try { teamHit.Invoke(card, arg); }
        catch (System.Exception e) { Debug.LogWarning("[ThrownCardTag] The card's hit could not be passed on: " + e.Message); Destroy(gameObject); }
    }
}
