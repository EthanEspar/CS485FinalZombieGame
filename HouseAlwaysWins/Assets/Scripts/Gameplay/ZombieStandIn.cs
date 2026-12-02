using UnityEngine;
using UnityEngine.AI;

// The zombie's body and health. It matches the team's zombie prefabs (a capsule with an HP label:
// Walker 30 HP, Sprinter 45, Thrower 60 in round 1) and stands in until there is a real zombie model.
// It is an ICardDamageable, so the team's CardProjectile damages it exactly like the team's own ZombieHealth.
// On top of that it works out where the card hit (head or body) and adds the Deep Impact perk's extra damage.
public class ZombieStandIn : MonoBehaviour, ICardDamageable
{
    public string displayName = "Walker";
    public float maximumHealth = 30f;
    [Tooltip("A card that passes above this share of the zombie's height is a headshot (0.75 = the top quarter).")]
    [Range(0.5f, 0.95f)] public float headFrom = 0.75f;

    public bool IsBoss => false;
    public float CurrentHealth { get; private set; }
    TextMesh label;

    /// Round-1 health of each type, as in the team repo.
    public static float BaseHealth(CasinoZombie.Kind kind) =>
        kind == CasinoZombie.Kind.Walker ? 30f : kind == CasinoZombie.Kind.Sprinter ? 45f : 60f;

    /// size: 1 = the team's zombie size (capsule scale 1.3).
    public static GameObject Create(CasinoZombie.Kind kind, Vector3 position, float size, float health)
    {
        string n = kind.ToString();
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = $"{n} ({health:0} HP)";
        go.transform.localScale = Vector3.one * 1.3f * Mathf.Clamp(size, 0.4f, 2f);
        go.transform.position = position;                            // before the agent is added, so it starts on the NavMesh
        go.GetComponent<Renderer>().material.color = Tint(kind);

        var agent = go.AddComponent<NavMeshAgent>();                 // same numbers as the team's prefabs
        agent.radius = 0.5f; agent.height = 2f; agent.baseOffset = 1f;
        agent.speed = 3.5f; agent.acceleration = 8f; agent.angularSpeed = 120f;

        var z = go.AddComponent<ZombieStandIn>();
        z.displayName = n; z.maximumHealth = health; z.CurrentHealth = health;
        z.Refresh();
        return go;
    }

    /// Spawns a real zombie model instead of the capsule. The prefab's pivot should be at its feet.
    public static GameObject CreateFromPrefab(GameObject prefab, CasinoZombie.Kind kind, Vector3 floorPoint, float size, float health, float prefabScale = 1f)
    {
        var go = Object.Instantiate(prefab, floorPoint, Quaternion.identity);
        go.name = $"{kind} ({health:0} HP)";
        go.transform.localScale = Vector3.one * prefabScale * Mathf.Clamp(size, 0.4f, 2f);
        foreach (var rb in go.GetComponentsInChildren<Rigidbody>()) { rb.isKinematic = true; rb.useGravity = false; }   // the NavMeshAgent moves it, physics must not
        foreach (var a in go.GetComponentsInChildren<Animator>(true))
        {
            a.gameObject.SetActive(true);
            a.enabled = true;
            a.applyRootMotion = false;
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        if (go.GetComponentInChildren<Collider>() == null)
        {
            var col = go.AddComponent<CapsuleCollider>();
            col.center = Vector3.up; col.height = 2f; col.radius = 0.4f;
        }
        var agent = go.GetComponent<NavMeshAgent>();
        if (agent == null)
        {
            agent = go.AddComponent<NavMeshAgent>();
            agent.radius = 0.5f; agent.height = 2f; agent.baseOffset = 0f;
            agent.speed = 3.5f; agent.acceleration = 8f; agent.angularSpeed = 120f;
        }
        var z = go.AddComponent<ZombieStandIn>();
        z.displayName = kind.ToString(); z.maximumHealth = health; z.CurrentHealth = health;
        z.Refresh();
        return go;
    }

    public static Color Tint(CasinoZombie.Kind kind) =>
        kind == CasinoZombie.Kind.Walker ? new Color(0.36f, 0.44f, 0.32f)
        : kind == CasinoZombie.Kind.Sprinter ? new Color(0.55f, 0.22f, 0.18f)
        : new Color(0.38f, 0.33f, 0.52f);

    void Awake()
    {
        CurrentHealth = maximumHealth;
        var go = new GameObject("Health Label");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = Vector3.up * 1.35f;
        label = go.AddComponent<TextMesh>();
        label.anchor = TextAnchor.MiddleCenter; label.alignment = TextAlignment.Center;
        label.characterSize = 0.1f; label.fontSize = 60; label.color = new Color(0.9f, 0.85f, 0.8f);
        Refresh();
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam != null && label != null) label.transform.rotation = Quaternion.LookRotation(label.transform.position - cam.transform.position);
    }

    /// Called by the team's CardProjectile when a card hits (and by anything else that hurts zombies).
    public void TakeDamage(float amount)
    {
        if (CurrentHealth <= 0f) return;
        bool head = false;
        var card = ThrownCardTag.Nearest(transform.position, 3f);
        if (card != null)
        {
            head = HitHeight(card) >= headFrom;
            // A headshot multiplies the card's damage. Not a Joker's: that already takes half the zombie's health.
            if (head && ZombieDirector.Instance != null && card.name != "Joker") amount *= Mathf.Max(1f, ZombieDirector.Instance.headshotDamage);
            if (PlayerPerks.Has(Perk.DeepImpact)) amount += maximumHealth * PlayerPerks.Instance.deepImpactShare;
        }
        Apply(amount, head);
    }

    /// Kills the zombie outright (the editor's F2 test key).
    public void Kill() { Apply(CurrentHealth + 1f, false); }

    void Apply(float amount, bool head)
    {
        CurrentHealth = Mathf.Max(0f, CurrentHealth - amount);
        Refresh();
        if (CurrentHealth > 0f) return;
        var z = GetComponent<CasinoZombie>();
        if (z != null) z.killedByHeadshot = head;
        if (z != null && z.Die()) return;
        Destroy(gameObject);
    }

    // Where along the zombie's height the card's flight line passes it: 0 = feet, 1 = top of the head.
    float HitHeight(ThrownCardTag card)
    {
        float half = transform.lossyScale.y;                          // a Unity capsule is 2 units tall
        Vector3 p = card.transform.position, d = card.Direction;
        Vector3 to = transform.position - p;
        float flat = d.x * d.x + d.z * d.z;
        float t = flat > 1e-4f ? (to.x * d.x + to.z * d.z) / flat : 0f;   // where the line is closest to the zombie's centre line
        float y = p.y + d.y * t;
        return Mathf.Clamp01((y - (transform.position.y - half)) / (2f * half));
    }

    void Refresh()
    {
        if (label != null) label.text = $"{displayName}\n{CurrentHealth:0.#} / {maximumHealth:0.#} HP";
    }
}
