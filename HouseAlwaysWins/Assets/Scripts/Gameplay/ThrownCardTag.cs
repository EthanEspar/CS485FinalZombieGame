using System.Collections.Generic;
using UnityEngine;

// Sits on the thrown-card prefab (Assets/Prefabs/ThrownCard). The team's CardProjectile only tells a zombie
// "take this much damage", so a zombie that gets hit looks up the card that hit it here to see where it struck
// (head or body) without the team's card scripts having to change.
public class ThrownCardTag : MonoBehaviour
{
    public static readonly List<ThrownCardTag> Active = new List<ThrownCardTag>();

    Rigidbody body;

    void Awake() { body = GetComponent<Rigidbody>(); }
    void OnEnable() { Active.Add(this); }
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
}
