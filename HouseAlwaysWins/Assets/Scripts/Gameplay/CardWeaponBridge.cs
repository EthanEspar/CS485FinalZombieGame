using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;

// Connects the team's card weapon (ThrowingCard / CardProjectile, copied unchanged from the team repo) to this project.
//   - The team's script reads the mouse through the old Input Manager, which is switched off in this project,
//     so its own mouse and debug keys are turned off by the setup menu and this script presses "throw" for it.
//   - Thrown cards live on the Projectile layer so the invisible player blockers and the F-to-use trigger boxes
//     don't stop them.
//   - Double Tap: 2x card damage (the team's own damage multiplier) and 2x throw rate.
//   - The card appears a little way ahead of the camera instead of right in front of it, where it filled the
//     screen for a frame. It is pulled back if a wall or a zombie is closer than that, so it never starts behind one.
// All of the card logic itself (the 54-card deck, damage by rank, the Joker) stays in the team's scripts.
[RequireComponent(typeof(ThrowingCard))]
public class CardWeaponBridge : MonoBehaviour
{
    [Tooltip("Keep throwing while the mouse button is held, instead of one click per card.")]
    public bool holdToThrow = false;
    public bool showCrosshair = true;
    public bool showNextCard = true;
    [Tooltip("How far in front of the camera a thrown card appears, in metres. The card is big (0.55 x 0.8 m), so close up it fills the view.")]
    public float throwDistance = 1.8f;
    [Tooltip("How far below the centre of the view it appears.")]
    public float throwDrop = 0.18f;

    ThrowingCard weapon;
    FieldInfo cooldownField;
    Transform throwPoint, eye;
    int solidMask;
    float baseCooldown = 0.2f;
    GUIStyle cross, crossShadow, info, infoShadow;

    void Awake()
    {
        weapon = GetComponent<ThrowingCard>();
        cooldownField = typeof(ThrowingCard).GetField("throwCooldown", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (cooldownField != null) baseCooldown = (float)cooldownField.GetValue(weapon);
        else Debug.LogWarning("[CardWeaponBridge] ThrowingCard no longer has a 'throwCooldown' field, so Double Tap can't speed up throwing.");

        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        throwPoint = typeof(ThrowingCard).GetField("throwPoint", any)?.GetValue(weapon) as Transform;
        var cam = typeof(ThrowingCard).GetField("playerCamera", any)?.GetValue(weapon) as Camera;
        if (cam == null) cam = Camera.main;
        eye = cam != null ? cam.transform : (throwPoint != null ? throwPoint.parent : null);
        solidMask = ~0;
        foreach (var n in new[] { "Player", "PlayerClip", "Projectile", "Interact", "Ignore Raycast" })
        {
            int layer = LayerMask.NameToLayer(n);
            if (layer >= 0) solidMask &= ~(1 << layer);
        }

        int projectile = LayerMask.NameToLayer("Projectile");
        if (projectile >= 0)
        {
            Physics.IgnoreLayerCollision(projectile, projectile);
            foreach (var n in new[] { "PlayerClip", "Interact" })
            {
                int other = LayerMask.NameToLayer(n);
                if (other >= 0) Physics.IgnoreLayerCollision(projectile, other);
            }
        }
    }

    void Start()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed += ApplyPerks;
        ApplyPerks();
    }

    void OnDestroy()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed -= ApplyPerks;
    }

    void ApplyPerks()
    {
        bool dt = PlayerPerks.Has(Perk.DoubleTap);
        weapon.SetDamageMultiplier(dt ? PlayerPerks.Instance.doubleTapDamage : 1f);
        if (cooldownField != null)
            cooldownField.SetValue(weapon, baseCooldown / (dt ? Mathf.Max(1f, PlayerPerks.Instance.doubleTapThrowRate) : 1f));
    }

    void Update()
    {
        if (Cursor.lockState != CursorLockMode.Locked || GameSettings.MenuOpen) return;
        if (Time.frameCount == GameSettings.IgnoreClicksFrame) return;      // that click took the mouse back or closed the menu
        if (PlayerHealth.Instance != null && !PlayerHealth.Instance.CanAct) return;
        // Throw is the left mouse button unless the player changed it in the settings menu; on a controller it is R2
        bool fire = holdToThrow ? GameSettings.Held(GameAction.Throw) : GameSettings.Pressed(GameAction.Throw);
        if (fire)
        {
            PlaceThrowPoint();
            weapon.ThrowNextCard();                // the team's script handles the deck, the damage and the cooldown
        }
    }

    // Puts the team's Throw Point throwDistance ahead of the camera, or just short of whatever is nearer than that.
    void PlaceThrowPoint()
    {
        if (throwPoint == null || eye == null) return;
        float d = Mathf.Max(0.3f, throwDistance);
        if (Physics.SphereCast(eye.position, 0.15f, eye.forward, out var hit, d + 0.2f, solidMask, QueryTriggerInteraction.Ignore))
            d = Mathf.Clamp(hit.distance - 0.05f, 0.3f, d);
        throwPoint.position = eye.position + eye.forward * d - eye.up * throwDrop;
    }

    void OnGUI()
    {
        if (cross == null)
        {
            cross = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            cross.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            crossShadow = new GUIStyle(cross); crossShadow.normal.textColor = new Color(0f, 0f, 0f, 0.6f);
            info = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            info.normal.textColor = new Color(0.95f, 0.92f, 0.85f);
            infoShadow = new GUIStyle(info); infoShadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }
        if (showCrosshair)
        {
            var c = new Rect(Screen.width * 0.5f - 18f, Screen.height * 0.5f - 18f, 36f, 36f);
            GUI.Label(new Rect(c.x + 1, c.y + 1, c.width, c.height), "+", crossShadow);
            GUI.Label(c, "+", cross);
        }
        if (showNextCard)
        {
            string next = weapon.TryGetNextCard(out var card) ? card.CardName : "Shuffling";
            string text = next + "   " + weapon.CardsRemaining + " / 54";
            var r = new Rect(Screen.width - 468f, Screen.height - 66f, 440f, 40f);
            GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, infoShadow);
            GUI.Label(r, text, info);
        }
    }
}
