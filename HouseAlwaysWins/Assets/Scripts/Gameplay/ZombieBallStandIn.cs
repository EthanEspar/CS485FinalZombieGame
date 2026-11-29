using UnityEngine;

// The thrower zombie's ball. It hurts the player and disappears on the first solid thing it touches.
public class ZombieBallStandIn : MonoBehaviour
{
    public Transform owner;
    public float damage = 25f;
    void Start() { Destroy(gameObject, 6f); }
    void OnTriggerEnter(Collider other)
    {
        if (owner != null && (other.transform == owner || other.transform.IsChildOf(owner))) return;
        if (other.isTrigger) return;
        var player = other.GetComponentInParent<PlayerHealth>();
        if (player != null) player.TakeDamage(damage);
        Destroy(gameObject);
    }
}
