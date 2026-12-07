using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;

// Connects the team's card weapon (ThrowingCard / CardProjectile, copied unchanged from the team repo) to this project.
//   - The team's script reads the mouse through the old Input Manager, which is switched off in this project,
//     so its own mouse and debug keys are turned off by the setup menu and this script presses "throw" for it.
//   - Thrown cards live on the Projectile layer so the invisible player blockers and the F-to-use trigger boxes
//     don't stop them.
//   - Double Tap: 2x card damage (the team's own damage multiplier) and 2x throw rate.
//   - First-person hands (FirstPersonHands, from Ameen's idea) throw with each card.
//   - Shuffling takes time: when the last card of the deck has been thrown the hands riffle-shuffle a new deck, and no
//     card can be thrown until that is finished (Shuffle Seconds). The team's script on its own reshuffles instantly, in
//     the middle of the next throw; here its deck is refilled at the end of the shuffle instead (its own shuffle code is
//     what runs, it is only called at a different moment), so the team's script is still not edited.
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

    [Tooltip("Show the first-person gloved hands (built at runtime under the camera).")]
    public bool showHands = true;

    [Header("Shuffle")]
    [Tooltip("How long the shuffle takes when the deck runs out. No card can be thrown until it is done.")]
    public float shuffleSeconds = 1.5f;
    [Range(0f, 1f)] public float shuffleVolume = 0.55f;

    /// True from the moment the deck runs out until the shuffle is finished. Nothing can be thrown meanwhile.
    public bool Shuffling => shuffling;

    ThrowingCard weapon;
    FirstPersonHands hands;
    int throwFrame = -1;
    bool shuffling, refilling, shuffledAhead;
    float shuffleDoneAt, shuffleLength = 1.5f;
    MethodInfo refillDeck;
    FieldInfo cooldownField;
    Transform throwPoint, eye;
    int solidMask;
    float baseCooldown = 0.2f;
    GUIStyle cross, crossShadow;

    void Awake()
    {
        weapon = GetComponent<ThrowingCard>();
        cooldownField = typeof(ThrowingCard).GetField("throwCooldown", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (cooldownField != null) baseCooldown = (float)cooldownField.GetValue(weapon);
        else Debug.LogWarning("[CardWeaponBridge] ThrowingCard no longer has a 'throwCooldown' field, so Double Tap can't speed up throwing.");

        const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        refillDeck = typeof(ThrowingCard).GetMethod("CreateAndShuffleDeck", any, null, System.Type.EmptyTypes, null);
        throwPoint = typeof(ThrowingCard).GetField("throwPoint", any)?.GetValue(weapon) as Transform;
        var cam = typeof(ThrowingCard).GetField("playerCamera", any)?.GetValue(weapon) as Camera;
        if (cam == null) cam = Camera.main;
        eye = cam != null ? cam.transform : (throwPoint != null ? throwPoint.parent : null);
        solidMask = ~0;
        // (Interact stays in: the only solid things on it are doors, and the checks that use this mask ignore triggers)
        foreach (var n in new[] { "Player", "PlayerClip", "Projectile", "Ignore Raycast" })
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
        PowerUps.Changed += ApplyPerks;

        // First-person hands: they throw when a card is thrown and shuffle when the deck is reshuffled.
        if (showHands && eye != null) { hands = FirstPersonHands.Attach(eye, solidMask); ShowNextCardInHand(); }
        weapon.OnCardThrown += OnCardThrown;                      // the hands and the power-ups both listen
        weapon.OnDeckReshuffled += OnDeckReshuffled;
    }

    void OnDestroy()
    {
        if (PlayerPerks.Instance != null) PlayerPerks.Instance.Changed -= ApplyPerks;
        PowerUps.Changed -= ApplyPerks;
        if (weapon != null)
        {
            weapon.OnCardThrown -= OnCardThrown;
            weapon.OnDeckReshuffled -= OnDeckReshuffled;
        }
    }

    [Range(0f, 1f)] public float throwVolume = 0.5f;

    void OnCardThrown(ThrowingCard.Card card, int remaining)
    {
        GameSfx.PlayAny("CardThrow", throwVolume);
        CardVisual.RelightLatest(weapon, card);                 // the thrown card is a lit mesh, so it takes the light of the room it flies through
        PowerUps.CardThrown(weapon, card, eye);                 // Twin Cards, Heat Seeker
        float cooldown = cooldownField != null ? (float)cooldownField.GetValue(weapon) : baseCooldown;
        float throwTime = Mathf.Clamp(cooldown * 1.5f, 0.2f, 0.35f);       // a bit longer than the cooldown so quick throws flow into each other
        if (hands != null) { ShowNextCardInHand(); hands.PlayThrow(throwTime); }
        if (remaining <= 0) BeginShuffle(throwTime * 0.85f);               // that was the last card: shuffle as soon as the throw is over
    }

    // The right hand holds the next card of the deck, or nothing when the deck has run out.
    void ShowNextCardInHand()
    {
        if (hands == null || weapon == null) return;
        if (weapon.TryGetNextCard(out var next)) hands.SetCard(CardVisual.SpriteFor(weapon, next));
        else hands.SetEmpty();
    }

    // Starts the shuffle. Nothing can be thrown until FinishShuffle. delay: let the throw that emptied the deck finish first.
    void BeginShuffle(float delay)
    {
        if (shuffling) return;
        shuffling = true;
        float seconds = Mathf.Max(0.6f, shuffleSeconds);
        shuffleDoneAt = Time.time + delay + seconds; shuffleLength = seconds;
        if (hands != null) { hands.SetEmpty(); hands.PlayShuffle(seconds, delay); }
        // Resources/Audio/Sfx/Shuffle (tools/audio/shuffle_sfx.py): timed to a 1.5 second shuffle, starting just before the cut
        GameSfx.Play("Shuffle", shuffleVolume, delay + seconds * 0.133f);
    }

    // The shuffle is over: the new deck is ready and the first card is in the hand.
    void FinishShuffle()
    {
        shuffling = false;
        if (weapon.CardsRemaining <= 0)
        {
            bool done = false;
            if (refillDeck != null)
            {
                refilling = true;
                try { refillDeck.Invoke(weapon, null); done = weapon.CardsRemaining > 0; }
                catch (System.Exception e) { Debug.LogWarning("[CardWeaponBridge] Could not refill the deck at the end of the shuffle: " + e.Message); }
                refilling = false;
            }
            // if the team's script no longer has that method, it still refills the deck itself on the next throw
            if (!done) shuffledAhead = true;
        }
        ShowNextCardInHand();
    }

    void OnDeckReshuffled()
    {
        // our own refill at the end of the shuffle, or the team's refill on the first throw after a shuffle that already played
        if (refilling) return;
        if (shuffledAhead) { shuffledAhead = false; return; }
        // the team's script refilled the deck by itself in the middle of a throw: play the shuffle now, after that throw
        BeginShuffle(throwFrame == Time.frameCount ? 0.3f : 0f);
        shuffledAhead = false;
    }

    void ApplyPerks()
    {
        bool dt = PlayerPerks.Has(Perk.DoubleTap);
        // Double Tap and the power-ups (Sharp Edges, Quick Hands) multiply together
        weapon.SetDamageMultiplier((dt ? PlayerPerks.Instance.doubleTapDamage : 1f) * PowerUps.DamageMultiplier);
        if (cooldownField != null)
            cooldownField.SetValue(weapon, baseCooldown / ((dt ? Mathf.Max(1f, PlayerPerks.Instance.doubleTapThrowRate) : 1f) * PowerUps.ThrowRate));
    }

    void Update()
    {
        if (shuffling && Time.time >= shuffleDoneAt) FinishShuffle();
        if (Cursor.lockState != CursorLockMode.Locked || GameSettings.MenuOpen) return;
        if (Time.frameCount == GameSettings.IgnoreClicksFrame) return;      // that click took the mouse back or closed the menu
        if (PlayerHealth.Instance != null && !PlayerHealth.Instance.CanAct) return;
        // Throw is the left mouse button unless the player changed it in the settings menu; on a controller it is R2
        bool fire = holdToThrow ? GameSettings.Held(GameAction.Throw) : GameSettings.Pressed(GameAction.Throw);
        if (fire)
        {
            if (shuffling) return;                 // not until the shuffle is finished
            if (weapon.CardsRemaining <= 0 && !shuffledAhead) { BeginShuffle(0f); return; }    // an empty deck is shuffled first
            PlaceThrowPoint();
            throwFrame = Time.frameCount;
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

    /// 0..1 through the shuffle (0 when not shuffling).
    public float ShuffleProgress => shuffling ? Mathf.Clamp01(1f - (shuffleDoneAt - Time.time) / Mathf.Max(0.1f, shuffleLength)) : 0f;

    // The crosshair, and the deck dial in the bottom-right corner: a poker chip ringed with one bulb for every card of the
    // deck (lit = still to throw), the number left in the middle, and the next card with its name beside it.
    // During a shuffle the bulbs light back up one by one. An original design for this game (see Hud).
    GUIStyle count, countSmall, cardName, cardLabel;
    const int DeckSize = 54;
    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        var hudMatrix = Hud.Begin();
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        if (cross == null)
        {
            cross = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            cross.normal.textColor = new Color(1f, 1f, 1f, 0.85f);
            crossShadow = new GUIStyle(cross); crossShadow.normal.textColor = new Color(0f, 0f, 0f, 0.6f);
            count = new GUIStyle(GUI.skin.label) { fontSize = 60, alignment = TextAnchor.MiddleCenter };
            countSmall = new GUIStyle(count) { fontSize = 15 };
            cardName = new GUIStyle(count) { fontSize = 26, alignment = TextAnchor.LowerRight };
            cardLabel = new GUIStyle(count) { fontSize = 14, alignment = TextAnchor.UpperRight };
            if (Hud.Display != null) { count.font = countSmall.font = cardName.font = cardLabel.font = Hud.Display; }
            else { count.fontStyle = countSmall.fontStyle = cardName.fontStyle = cardLabel.fontStyle = FontStyle.Bold; }
        }
        if (showCrosshair)
        {
            var c = new Rect(Hud.W * 0.5f - 18f, Hud.H * 0.5f - 18f, 36f, 36f);
            GUI.Label(new Rect(c.x + 1, c.y + 1, c.width, c.height), "+", crossShadow);
            GUI.Label(c, "+", cross);
        }
        if (!showNextCard || GameIntro.Playing) return;

        const float R = 86f;                                         // the chip's radius
        float cx = Hud.W - 34f - R, cy = Hud.H - 30f - R;
        int left = Mathf.Clamp(weapon.CardsRemaining, 0, DeckSize);
        bool haveNext = weapon.TryGetNextCard(out var next) && !shuffling;
        var old = GUI.color;

        // the next card and its name, on a plate that tucks in behind the chip
        float plateRight = cx - R * 0.55f, nameRight = cx - R - 14f;
        if (haveNext)
        {
            var art = CardVisual.SpriteFor(weapon, next);
            float cardH = 62f, cardW = 44f;
            if (art != null)
            {
                var tr = art.textureRect; var tex = art.texture;
                var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
                cardW = cardH * tr.width / Mathf.Max(1f, tr.height);
                var cr = new Rect(nameRight - cardW, cy - cardH * 0.5f + 4f, cardW, cardH);
                Hud.Fill(new Rect(cr.x + 2f, cr.y + 3f, cr.width, cr.height), new Color(0f, 0f, 0f, 0.55f));
                GUI.color = Color.white;
                GUI.DrawTextureWithTexCoords(cr, tex, uv, true);
                GUI.color = old;
            }
            float textRight = nameRight - cardW - 12f;
            Hud.Shadowed(new Rect(textRight - 330f, cy - 30f, 330f, 34f), next.CardName.ToUpperInvariant(), cardName, Hud.Cream);
            Hud.Shadowed(new Rect(textRight - 330f, cy + 11f, 330f, 20f), "NEXT CARD", cardLabel, Hud.Gold);
            Hud.Fill(new Rect(textRight - 150f, cy + 8f, 150f, 1.5f), new Color(Hud.Gold.r, Hud.Gold.g, Hud.Gold.b, 0.5f));
        }
        else
        {
            float pulse = 0.65f + 0.35f * Mathf.Sin(Time.time * 9f);
            Hud.Shadowed(new Rect(nameRight - 330f, cy - 30f, 330f, 34f), "SHUFFLING", cardName, Hud.Cream, pulse);
            Hud.Shadowed(new Rect(nameRight - 330f, cy + 11f, 330f, 20f), "NEW DECK", cardLabel, Hud.Gold);
            Hud.Fill(new Rect(nameRight - 150f, cy + 8f, 150f, 1.5f), new Color(Hud.Gold.r, Hud.Gold.g, Hud.Gold.b, 0.5f));
        }

        // the chip
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(cx - R, cy - R, R * 2f, R * 2f), Hud.Chip, ScaleMode.StretchToFill, true);

        // one bulb per card, clockwise from the top. Lit = still in the deck. In a shuffle they come back on in turn.
        int lit = shuffling ? Mathf.RoundToInt(ShuffleProgress * DeckSize) : left;
        float ring = R * 0.665f;
        bool low = !shuffling && left > 0 && left <= 8;
        float warn = low ? 0.6f + 0.4f * Mathf.Sin(Time.time * 7f) : 1f;
        var dotTex = Hud.Dot;
        for (int i = 0; i < DeckSize; i++)
        {
            float a = (i + 0.5f) / DeckSize * Mathf.PI * 2f;
            float x = cx + Mathf.Sin(a) * ring, y = cy - Mathf.Cos(a) * ring;
            bool on = i < lit;
            float size = on ? 6.2f : 4.2f;
            GUI.color = on ? (low ? new Color(1f, 0.32f, 0.22f, warn) : new Color(1f, 0.84f, 0.42f, 1f)) : new Color(0.36f, 0.27f, 0.2f, 0.85f);
            GUI.DrawTexture(new Rect(x - size * 0.5f, y - size * 0.5f, size, size), dotTex, ScaleMode.StretchToFill, true);
        }
        GUI.color = old;

        // the number left
        string num = shuffling ? lit.ToString() : left.ToString();
        Hud.Shadowed(new Rect(cx - 60f, cy - 44f, 120f, 70f), num, count, low ? new Color(1f, 0.4f, 0.3f) : Hud.Cream);
        Hud.Shadowed(new Rect(cx - 60f, cy + 20f, 120f, 20f), shuffling ? "SHUFFLE" : "CARDS", countSmall, Hud.Gold);
    }
}
