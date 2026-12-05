using System.Collections.Generic;
using UnityEngine;

// What you see of a thrown card: the lit card mesh, lying flat and spinning about its middle like a frisbee.
// The team's CardProjectile is not touched. It still does the flying and the hitting (and still turns face-first the way it
// always did); this object simply sits on top of it every frame with its own flat rotation, and goes when the card goes.
//   - flat: the face looks up, the card spins about the upright axis
//   - the front edge is lifted a few degrees toward the way it is flying, as a real thrown card or disc sits in the air.
//     Without it a card thrown level at eye height would be seen exactly edge-on, as a line.
// Made by CardVisual.Relight (the weapon's own cards and the Twin Cards extras both go through it).
public class FrisbeeCard : MonoBehaviour
{
    public static float SpinDegreesPerSecond = 1080f;
    public static float NoseUpDegrees = 12f;

    static readonly List<FrisbeeCard> active = new List<FrisbeeCard>();

    Transform target;
    Rigidbody body;
    Vector3 heading = Vector3.forward;
    float spin;

    /// True if this thrown card already has its flat lit card.
    public static bool Has(Transform thrownCard)
    {
        for (int i = 0; i < active.Count; i++)
            if (active[i] != null && active[i].target == thrownCard) return true;
        return false;
    }

    public void Follow(Transform thrownCard)
    {
        target = thrownCard;
        body = thrownCard.GetComponent<Rigidbody>();
        heading = Flat(thrownCard.forward, Vector3.forward);     // the team's card is made facing the way it is thrown
        spin = Random.Range(0f, 360f);
        // the thrown card's own size (its box is 0.55 x 0.8, times whatever the prefab is scaled by)
        Vector3 s = thrownCard.lossyScale;
        transform.localScale = new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), 1f);
        Place();
    }

    void OnEnable() { active.Add(this); }
    void OnDisable() { active.Remove(this); }

    void LateUpdate()
    {
        if (target == null) { Destroy(gameObject); return; }
        spin = Mathf.Repeat(spin + SpinDegreesPerSecond * Time.deltaTime, 360f);
        Place();
    }

    void Place()
    {
        if (body != null)
        {
            Vector3 v = body.linearVelocity;
            if (v.x * v.x + v.z * v.z > 0.25f) heading = Flat(v, heading);
        }
        Vector3 right = Vector3.Cross(Vector3.up, heading);
        // face up (the card mesh's face looks down its -z), spun about the upright axis, then the front edge lifted
        transform.SetPositionAndRotation(
            target.position,
            Quaternion.AngleAxis(-NoseUpDegrees, right) * Quaternion.AngleAxis(spin, Vector3.up) * Quaternion.Euler(90f, 0f, 0f));
    }

    static Vector3 Flat(Vector3 v, Vector3 fallback)
    {
        v.y = 0f;
        return v.sqrMagnitude > 1e-6f ? v.normalized : fallback;
    }
}
