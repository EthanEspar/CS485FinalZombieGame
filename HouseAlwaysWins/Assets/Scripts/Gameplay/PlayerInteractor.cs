using UnityEngine;
using UnityEngine.InputSystem;

// Put this on the player (next to FirstPersonController).
// The player doesn't have to look at anything: every frame this finds the usable thing (IInteractable, on a collider
// or one of its parents) that is right next to the player, shows its prompt, and calls Interact when F
// (or Square / X on a controller) is pressed. If several are in reach, the closest wins, with a small bonus for the one in front.
// Nothing is picked through a wall.
// For IHoldInteractable things, F has to stay held: a bar fills under the prompt and Interact is called when it is full.
public class PlayerInteractor : MonoBehaviour
{
    [Tooltip("Used for the 'in front of me' tie-break. Leave empty to use Camera.main.")]
    public Transform aimFrom;
    [Tooltip("How far from the edge of the player's body something can be and still be used, in metres.")]
    public float reach = 1.1f;
    [Tooltip("Layers that are never used or treated as walls (the player itself and the invisible PlayerClip blockers).")]
    public LayerMask ignoreLayers;

    public CharacterController Controller { get; private set; }
    public IInteractable Current { get; private set; }
    /// 0..1 while a hold is in progress.
    public float HoldProgress { get; private set; }

    GUIStyle style, shadow;
    IInteractable holdTarget;
    float held;
    readonly Collider[] found = new Collider[48];
    readonly RaycastHit[] wallHits = new RaycastHit[16];

    void Awake()
    {
        Controller = GetComponent<CharacterController>();
        if (ignoreLayers.value == 0)
        {
            int clip = LayerMask.NameToLayer("PlayerClip"), player = LayerMask.NameToLayer("Player"), card = LayerMask.NameToLayer("Projectile");
            if (clip >= 0) ignoreLayers |= 1 << clip;
            if (player >= 0) ignoreLayers |= 1 << player;
            if (card >= 0) ignoreLayers |= 1 << card;
            ignoreLayers |= 1 << LayerMask.NameToLayer("Ignore Raycast");
        }
    }

    void Update()
    {
        if (PlayerHealth.Instance != null && !PlayerHealth.Instance.CanAct) { Current = null; ResetHold(); return; }
        Current = FindTarget();
        if (GameSettings.MenuOpen) { ResetHold(); return; }      // paused in the settings menu
        // the Use key is F unless the player changed it in the settings menu; on a controller it is Square
        bool down = GameSettings.Held(GameAction.Interact);
        bool pressed = GameSettings.Pressed(GameAction.Interact);

        if (Current == null || !Current.CanInteract(this))
        {
            // F on a door or debris the player can't pay for yet: the "can't afford" sound
            if (pressed && Current is IBuyable buy && buy.TooExpensive(this)) PlayerPoints.Deny();
            ResetHold(); return;
        }

        if (Current is IHoldInteractable hold)
        {
            if (holdTarget != Current) { ResetHold(); holdTarget = Current; }
            if (!down) { held = 0f; HoldProgress = 0f; return; }
            float need = Mathf.Max(0.05f, hold.HoldSeconds);
            held += Time.deltaTime;
            HoldProgress = Mathf.Clamp01(held / need);
            if (held >= need)
            {
                held = 0f; HoldProgress = 0f;      // keeps going if F stays down and there is more to do (the next board)
                Current.Interact(this);
            }
            return;
        }

        ResetHold();
        if (pressed) Current.Interact(this);
    }

    void ResetHold() { held = 0f; HoldProgress = 0f; holdTarget = null; }

    // Hammering, for as long as a board is being nailed back onto a barrier. Asked for every frame; when the player lets go
    // or walks away it simply stops being asked for and GameSfx fades it out.
    void LateUpdate()
    {
        if (HoldProgress > 0f && holdTarget is ZombieBarrier) GameSfx.Loop("Hammer", true, 0.75f, 0.5f);
    }

    // The player's body as a vertical segment (feet to head) and a radius.
    void Body(out Vector3 feet, out Vector3 head, out float radius)
    {
        if (Controller != null)
        {
            Vector3 c = transform.TransformPoint(Controller.center);
            float half = Mathf.Max(Controller.height * 0.5f, Controller.radius);
            feet = c - Vector3.up * half; head = c + Vector3.up * half; radius = Controller.radius;
        }
        else { feet = transform.position; head = feet + Vector3.up * 1.8f; radius = 0.4f; }
    }

    IInteractable FindTarget()
    {
        Body(out var feet, out var head, out float radius);
        float r = radius + Mathf.Max(0.1f, reach);
        Vector3 chest = Vector3.Lerp(feet, head, 0.6f);
        Transform look = aimFrom != null ? aimFrom : (Camera.main != null ? Camera.main.transform : transform);
        Vector3 fwd = Vector3.ProjectOnPlane(look.forward, Vector3.up).normalized;

        int n = Physics.OverlapCapsuleNonAlloc(feet + Vector3.up * 0.1f, head + Vector3.up * 0.5f, r, found, ~ignoreLayers, QueryTriggerInteraction.Collide);
        IInteractable best = null; float bestScore = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var col = found[i];
            if (col == null || !col.enabled || col.transform.IsChildOf(transform)) continue;
            var it = col.GetComponentInParent<IInteractable>();
            if (it == null || (it is Behaviour b && !b.isActiveAndEnabled)) continue;
            if (string.IsNullOrEmpty(it.GetPrompt(this))) continue;   // nothing to do here right now

            Vector3 p = ClosestPoint(col, chest);
            Vector3 flat = p - chest; flat.y = 0f;
            float dist = Mathf.Max(0f, flat.magnitude - radius);
            if (dist > reach) continue;
            if (p.y < feet.y - 0.6f || p.y > head.y + 0.8f) continue;     // on another floor
            // a wall in the way from both the eyes and the chest (two rays, so things on counters and on the floor both work)
            if (Blocked(head - Vector3.up * 0.15f, p, it) && Blocked(chest, p, it)) continue;

            float facing = flat.sqrMagnitude > 1e-4f ? Vector3.Dot(fwd, flat.normalized) : 1f;
            float score = dist + 0.35f * (1f - facing);
            if (ReferenceEquals(it, Current)) score -= 0.15f;           // don't flick between two close things
            if (score < bestScore) { bestScore = score; best = it; }
        }
        return best;
    }

    static Vector3 ClosestPoint(Collider col, Vector3 from)
    {
        bool exact = col is BoxCollider || col is SphereCollider || col is CapsuleCollider || (col is MeshCollider mc && mc.convex);
        return exact ? col.ClosestPoint(from) : col.bounds.ClosestPoint(from);
    }

    // A wall (any solid collider that isn't part of the thing itself) between the player's chest and the thing.
    bool Blocked(Vector3 from, Vector3 to, IInteractable it)
    {
        Vector3 d = to - from; float len = d.magnitude;
        if (len < 0.3f) return false;
        int n = Physics.RaycastNonAlloc(from, d / len, wallHits, len - 0.25f, ~ignoreLayers, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            var h = wallHits[i];
            if (h.collider.transform.IsChildOf(transform)) continue;
            if (ReferenceEquals(h.collider.GetComponentInParent<IInteractable>(), it)) continue;
            if (h.collider.attachedRigidbody != null && !h.collider.attachedRigidbody.isKinematic) continue;  // loose props, zombies
            if (h.collider.GetComponentInParent<CasinoZombie>() != null) continue;
            return true;
        }
        return false;
    }

    void OnGUI()
    {
        var hudMatrix = Hud.Begin();          // the HUD's own size (see Hud)
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        if (Current == null) return;
        string text = GameSettings.PromptText(Current.GetPrompt(this));    // shows the player's own Use key
        if (string.IsNullOrEmpty(text)) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = 24, alignment = TextAnchor.MiddleCenter };
            style.normal.textColor = Color.white;
            shadow = new GUIStyle(style); shadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }
        var r = new Rect(0, Hud.H * 0.62f, Hud.W, 40);
        GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, shadow);
        GUI.Label(r, text, style);

        if (HoldProgress > 0f)
        {
            // the loading bar under the prompt
            float w = 260f, h = 12f, x = (Hud.W - w) * 0.5f, y = r.y + 48f;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f); GUI.DrawTexture(new Rect(x - 2, y - 2, w + 4, h + 4), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.25f); GUI.DrawTexture(new Rect(x, y, w, h), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 0.85f, 0.35f, 1f); GUI.DrawTexture(new Rect(x, y, w * HoldProgress, h), Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
