using UnityEngine;
using UnityEngine.Rendering;

// First-person hands for the card weapon, a card dealer's hands.
// The idea and the throw poses come from Ameen's FirstPersonHands (team repo, branch "test"). This version:
//   - builds proper hands: a palm, four fingers with three joints each and a thumb that turns in to meet the fingers, in
//     fingerless black leather gloves with a red band at the wrist (the card's red and black), a white shirt cuff with a
//     gold cufflink and a black pinstriped jacket sleeve running off the bottom of the screen
//   - pinches the next card between the right thumb and the side of the first finger (the same lit card mesh the thrown card
//     uses, so it matches). The pinch was worked out so that no part of the hand passes through the card: the card lies
//     against the side of the first finger and the thumb's pad presses on its face. It leaves the hand with the throw and
//     the following card grows out from between the fingers after
//   - shuffles for real when the deck runs out: a riffle shuffle. The deck comes up between the hands, is cut in two, the
//     thumbs lift the inner ends, the cards fall together one from each side in turn, the halves are pushed into one deck
//     and squared with a tap, and the left hand takes the deck away. CardWeaponBridge stops throwing until it is done
//   - uses the same lit shader as the rest of the map, so the hands get the light of the room (and its shadows) like anything
//     else; a very small glow keeps them from going completely black in a dark corner. The materials are matt (no mirror
//     reflections of the sky), so black leather stays black and skin stays skin
//   - moves with the player: the hands swing with each step (wider and lower at a sprint), and in a slide they are pulled
//     back toward the body and apart, as if bracing, then come forward again
//   - vanishes while the player is down or dead, and is pulled back when a wall is close, so the gloves never poke through
// Built at runtime under the player's camera, so nothing needs to be set up in the scene. The team's card scripts are not touched.
public class FirstPersonHands : MonoBehaviour
{
    [Header("Look")]
    public float handScale = 1.7f;
    public Color skinColour = new Color(0.74f, 0.52f, 0.40f);
    public Color gloveColour = new Color(0.045f, 0.045f, 0.05f);
    public Color bandColour = new Color(0.74f, 0.06f, 0.09f);        // the card's red
    public Color cuffColour = new Color(0.93f, 0.93f, 0.91f);         // the card's white
    public Color sleeveColour = new Color(0.05f, 0.05f, 0.06f);
    [Tooltip("A small glow so the hands never go fully black. 0 = lit only by the room.")]
    [Range(0f, 0.2f)] public float minimumLight = 0.05f;

    [Header("Rest poses (camera space)")]
    public Vector3 leftIdlePosition = new Vector3(-0.33f, -0.36f, 0.62f);
    public Vector3 rightIdlePosition = new Vector3(0.37f, -0.33f, 0.60f);
    public Vector3 leftIdleRotation = new Vector3(8f, 14f, 8f);
    [Tooltip("The right hand is rolled onto its side (thumb on top) and tipped up, so the pinched card lies flat with its face to the player.")]
    public Vector3 rightIdleRotation = new Vector3(-20f, -12f, -50f);

    [Header("Shuffle")]
    [Tooltip("Where the deck is shuffled, in camera space: the middle of the underside of the deck.")]
    public Vector3 shufflePoint = new Vector3(0f, -0.34f, 0.66f);

    [Header("Movement")]
    [Tooltip("How much the hands swing with the player's steps. 0 = they stay still on the screen.")]
    [Range(0f, 2f)] public float stepSway = 1f;
    [Tooltip("How far the hands are pulled back toward the body during a slide, in metres.")]
    public float slidePullBack = 0.13f;

    [Header("Walls")]
    [Tooltip("How far ahead of the camera the gloves reach, in metres. A wall closer than this pushes them back.")]
    public float reach = 0.95f;
    public LayerMask blockMask = ~0;

    class Finger { public Transform[] joint = new Transform[3]; public float[] relax, grip, cup; public float spread; }
    class Hand
    {
        public Transform root; public Finger[] fingers = new Finger[4]; public Finger thumb;
        public float side; public float[] baseGrip = new float[4];
        public float dyn, pinch;                       // open/close with the animations; closed on the card
        public float cup, thumbUp, cupThumbYaw = 46f;  // the shuffle grip: hand cupped over a half deck, thumb lifting its inner end
        public Transform cardMount; public MeshRenderer cardFace;
    }

    Transform eye, rig;
    FirstPersonController mover; bool lookedForMover;
    float slideK, runK; Vector3 moveOffset; Vector3 moveTilt;
    Hand left, right;
    Material skin, glove, band, cuff, sleeve, gold, paper;

    float throwT = -1f, throwDur = 0.25f;
    float shuffleT = -1f, shuffleDur = 1.5f, shuffleDelay;
    float retract, cardIn = 1f;
    Sprite cardSprite, shownSprite; bool haveCard;
    Vector3 lp, rp; Quaternion lq, rq; bool poseReady;

    // the cards being shuffled: seven thick "cards" a side (each stands for about four real ones)
    const int SlabsPerSide = 7;
    const float SlabThickness = 0.0025f, RiffleTilt = 10f, SplitDistance = 0.085f;
    Transform deckRoot;
    readonly Transform[] slabs = new Transform[SlabsPerSide * 2];

    /// True while the shuffle is playing (or waiting to start).
    public bool Shuffling => shuffleT >= 0f;

    // Finds or builds the hands under the camera and returns them.
    public static FirstPersonHands Attach(Transform eye, LayerMask blockMask)
    {
        if (eye == null) return null;
        var existing = eye.GetComponentInChildren<FirstPersonHands>(true);
        if (existing != null) { existing.blockMask = blockMask; return existing; }
        var go = new GameObject("First Person Hands");
        go.transform.SetParent(eye, false);
        var h = go.AddComponent<FirstPersonHands>();
        h.eye = eye; h.blockMask = blockMask;
        h.Build();
        return h;
    }

    public void PlayThrow(float duration) { throwDur = Mathf.Max(0.12f, duration); throwT = 0f; }

    /// Plays the riffle shuffle over this many seconds. delay: wait this long first (so the last throw can finish).
    public void PlayShuffle(float duration, float delay = 0f)
    {
        shuffleDur = Mathf.Max(0.6f, duration);
        shuffleDelay = Mathf.Max(0f, delay); shuffleT = 0f;
    }

    /// The artwork of the card in the right hand (null = its printed back). It grows out from between the fingers.
    public void SetCard(Sprite face)
    {
        if (!haveCard) cardIn = 0f;
        cardSprite = face; haveCard = true;
    }

    /// The right hand holds nothing (the deck has run out).
    public void SetEmpty() { haveCard = false; }

    // ------------------------------------------------------------------ building
    void Build()
    {
        if (rig != null) return;
        MakeMaterials();
        rig = new GameObject("Rig").transform;
        rig.SetParent(transform, false);
        left = BuildHand("Left Hand", true);
        right = BuildHand("Right Hand", false);
        right.baseGrip = new[] { 0.0f, 0.42f, 0.56f, 0.66f };         // the first finger pinches (see Pose); the other three curl in under the card
        left.baseGrip = new[] { 0.15f, 0.22f, 0.3f, 0.36f };
        right.pinch = 1f;
        SnapToIdle();
    }

    void MakeMaterials()
    {
        float f = minimumLight;
        skin = Mat(skinColour, null, 0.16f, 0f, f);
        glove = Mat(Color.white, GrainTexture(gloveColour), 0.22f, 0f, f); glove.mainTextureScale = new Vector2(2f, 2f);
        band = Mat(bandColour, null, 0.2f, 0f, f);
        cuff = Mat(cuffColour, null, 0.08f, 0f, f);
        sleeve = Mat(Color.white, StripeTexture(sleeveColour), 0.06f, 0f, f); sleeve.mainTextureScale = new Vector2(7f, 1f);
        gold = Mat(new Color(0.92f, 0.72f, 0.28f), null, 0.6f, 0.85f, 0f, true);
        paper = Mat(new Color(0.93f, 0.93f, 0.90f), null, 0.1f, 0f, f);          // the edges of the cards being shuffled
    }

    static Material Mat(Color c, Texture tex, float smooth, float metal, float floorLight, bool shiny = false)
    {
        var m = CardVisual.MakeMaterial(c, tex, smooth, metal);
        if (!shiny)
        {
            // matt: no mirror image of the sky or the room on the hands (that is what washed them out to a pale grey-pink)
            if (m.HasProperty("_EnvironmentReflections")) m.SetFloat("_EnvironmentReflections", 0f);
            m.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            if (m.HasProperty("_SpecularHighlights")) m.SetFloat("_SpecularHighlights", 0f);
            m.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
        }
        // CardVisual gives every material its own small glow; this sets it to the hands' own amount
        if (m.HasProperty("_EmissionColor"))
        {
            if (floorLight > 0f) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * floorLight); }
            else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", null);
        }
        return m;
    }

    // a fine leather grain: the colour with a little noise
    static Texture2D GrainTexture(Color c)
    {
        const int n = 64;
        var t = new Texture2D(n, n, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "Glove grain (made in code)" };
        var rng = new System.Random(5);
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            float k = 0.90f + 0.20f * (float)rng.NextDouble();
            float crease = ((x + y * 2) % 23 == 0) ? 0.9f : 1f;
            t.SetPixel(x, y, new Color(c.r * k * crease, c.g * k * crease, c.b * k * crease));
        }
        t.Apply(true);
        return t;
    }

    // a dark cloth with a faint light pinstripe, one stripe per tile
    static Texture2D StripeTexture(Color c)
    {
        const int n = 32;
        var t = new Texture2D(n, n, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear, name = "Sleeve pinstripe (made in code)" };
        var rng = new System.Random(9);
        for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
        {
            float k = 0.9f + 0.2f * (float)rng.NextDouble();
            var px = new Color(c.r * k, c.g * k, c.b * k);
            if (x == 4) px = new Color(0.30f, 0.30f, 0.33f);
            t.SetPixel(x, y, px);
        }
        t.Apply(true);
        return t;
    }

    // The hand's measurements, in metres before handScale. These, the pinch below and the shuffle were worked out together
    // (tools/hands in the Source folder holds the same hand in Python, used to solve the pinch and preview the poses),
    // so change them together or the card will no longer sit between the fingers.
    const float FingerSpacing = 0.0215f;
    static readonly float[] ProxLen = { 0.043f, 0.048f, 0.044f, 0.036f };
    static readonly float[] MidLen = { 0.026f, 0.029f, 0.027f, 0.022f };
    static readonly float[] DistLen = { 0.021f, 0.023f, 0.021f, 0.018f };
    static readonly float[] Radius = { 0.0108f, 0.0112f, 0.0106f, 0.0092f };
    static readonly float[] ThumbLen = { 0.042f, 0.032f, 0.026f };
    static readonly float[] ThumbRadius = { 0.0138f, 0.0124f, 0.0112f };

    // The pinch: the first finger's three bends, and the thumb's pitch, yaw, two bends and roll. The roll turns the thumb so
    // that it bends toward the first finger, as a real thumb does, and its pad lands on the face of the card.
    static readonly float[] PinchIndex = { 30f, 55f, 30f };
    static readonly float[] PinchThumb = { 26.59f, 25.87f, 14.94f, 9.83f, -69.38f };
    // Where that leaves the card in the right hand: the point between thumb and finger, the way the card's long edge runs
    // out of the fingers, and the way its face looks (toward the thumb, which is toward the player).
    static readonly Vector3 PinchPoint = new Vector3(-0.04681f, -0.05025f, 0.08713f);
    static readonly Vector3 PinchAlong = new Vector3(-0.10283f, -0.31601f, 0.94317f);
    static readonly Vector3 PinchNormal = new Vector3(-0.98073f, -0.12613f, -0.14918f);
    const float CardWidth = 0.078f, CardLength = 0.110f, GripFromEdge = 0.016f;

    // The shuffle grip: the first two fingers lie almost flat, the last two curl over the far edge of the cards.
    static readonly float[][] CupBend = { new[] { 10f, 22f, 14f }, new[] { 16f, 30f, 18f }, new[] { 30f, 40f, 22f }, new[] { 34f, 44f, 24f } };

    Hand BuildHand(string handName, bool isLeft)
    {
        var h = new Hand { side = isLeft ? 1f : -1f };
        var root = new GameObject(handName).transform;
        root.SetParent(rig, false);
        root.localScale = Vector3.one * handScale;
        h.root = root;

        // one full palm, the back of the hand, the heel running into the wrist and the pad at the base of the thumb.
        // The knuckles sit almost flush, so the hand reads as one shape and not a pile of balls.
        Shape(root, PrimitiveType.Sphere, "Palm", new Vector3(0f, -0.001f, 0.004f), Vector3.zero, new Vector3(0.098f, 0.046f, 0.108f), glove);
        Shape(root, PrimitiveType.Sphere, "Back of hand", new Vector3(0f, 0.006f, 0.012f), Vector3.zero, new Vector3(0.092f, 0.038f, 0.098f), glove);
        Shape(root, PrimitiveType.Sphere, "Heel", new Vector3(0f, -0.001f, -0.036f), Vector3.zero, new Vector3(0.080f, 0.044f, 0.066f), glove);
        Shape(root, PrimitiveType.Sphere, "Thumb pad", new Vector3(h.side * 0.029f, -0.008f, -0.004f), new Vector3(0f, h.side * 24f, 0f), new Vector3(0.042f, 0.034f, 0.066f), glove);

        for (int i = 0; i < 4; i++)
        {
            float x = h.side * (1.5f - i) * FingerSpacing;
            Shape(root, PrimitiveType.Sphere, "Knuckle " + (i + 1), new Vector3(x, 0.008f, 0.050f), Vector3.zero, new Vector3(0.022f, 0.016f, 0.026f), glove);
            var f = new Finger { relax = new[] { 12f + i * 3f, 24f + i * 3f, 14f }, grip = new[] { 42f, 58f, 32f }, cup = CupBend[i], spread = h.side * (1.5f - i) * 3.5f };
            f.joint[0] = Segment(root, new Vector3(x, 0.004f, 0.052f), ProxLen[i], Radius[i], glove);
            f.joint[1] = Segment(f.joint[0], new Vector3(0f, 0f, ProxLen[i]), MidLen[i], Radius[i] * 0.93f, skin);
            f.joint[2] = Segment(f.joint[1], new Vector3(0f, 0f, MidLen[i]), DistLen[i], Radius[i] * 0.85f, skin);
            // the glove's rolled edge at the middle knuckle, which also hides the seam between leather and skin
            Shape(f.joint[1], PrimitiveType.Sphere, "Glove edge", Vector3.zero, Vector3.zero, Vector3.one * Radius[i] * 2.12f, glove);
            h.fingers[i] = f;
        }

        var th = new Finger { relax = new[] { 8f, 12f, 10f }, grip = new[] { 18f, 28f, 22f } };
        th.joint[0] = Segment(root, new Vector3(h.side * 0.038f, -0.006f, 0.008f), ThumbLen[0], ThumbRadius[0], glove);
        th.joint[1] = Segment(th.joint[0], new Vector3(0f, 0f, ThumbLen[0]), ThumbLen[1], ThumbRadius[1], glove);
        th.joint[2] = Segment(th.joint[1], new Vector3(0f, 0f, ThumbLen[1]), ThumbLen[2], ThumbRadius[2], skin);
        Shape(th.joint[2], PrimitiveType.Sphere, "Glove edge", Vector3.zero, Vector3.zero, Vector3.one * ThumbRadius[2] * 2.3f, glove);
        h.thumb = th;

        // wrist strap with the red band, shirt cuff with a gold cufflink, and the jacket sleeve
        Shape(root, PrimitiveType.Cylinder, "Wrist strap", new Vector3(0f, 0f, -0.064f), new Vector3(90f, 0f, 0f), new Vector3(0.082f, 0.022f, 0.076f), glove);
        Shape(root, PrimitiveType.Cylinder, "Red band", new Vector3(0f, 0f, -0.052f), new Vector3(90f, 0f, 0f), new Vector3(0.085f, 0.005f, 0.079f), band);
        Shape(root, PrimitiveType.Cylinder, "Shirt cuff", new Vector3(0f, 0f, -0.102f), new Vector3(90f, 0f, 0f), new Vector3(0.096f, 0.026f, 0.090f), cuff);
        Shape(root, PrimitiveType.Sphere, "Cufflink", new Vector3(-h.side * 0.047f, 0.004f, -0.102f), Vector3.zero, new Vector3(0.012f, 0.012f, 0.012f), gold);
        Shape(root, PrimitiveType.Cylinder, "Sleeve", new Vector3(0f, 0f, -0.397f), new Vector3(90f, 0f, 0f), new Vector3(0.108f, 0.262f, 0.102f), sleeve);

        if (!isLeft)
        {
            // the card pinched between the thumb and the first finger (PlaceCard)
            var mount = new GameObject("Held card").transform;
            mount.SetParent(root, false);
            mount.localRotation = Quaternion.LookRotation(-PinchNormal, PinchAlong);     // the face (the card's -z) looks along PinchNormal
            var card = CardVisual.Create("Card", null, mount, out h.cardFace);
            card.transform.localPosition = Vector3.zero;
            var back = card.transform.Find("Back");
            if (back != null) back.localPosition = new Vector3(0f, 0f, 0.0004f);         // paper-thin here: the first finger is right behind it
            h.cardMount = mount;
        }
        return h;
    }

    // One finger bone: a joint object with a capsule along +Z from it. Returns the joint (rotate it about X to bend).
    Transform Segment(Transform parent, Vector3 pos, float length, float radius, Material mat)
    {
        var j = new GameObject("Joint").transform;
        j.SetParent(parent, false);
        j.localPosition = pos;
        Shape(j, PrimitiveType.Capsule, "Bone", new Vector3(0f, 0f, length * 0.5f), new Vector3(90f, 0f, 0f),
              new Vector3(radius * 2f, (length + radius) * 0.5f, radius * 2f), mat);
        return j;
    }

    static Transform Shape(Transform parent, PrimitiveType type, string shapeName, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = shapeName;
        var col = go.GetComponent<Collider>();
        if (col != null) { col.enabled = false; Destroy(col); }
        var t = go.transform;
        t.SetParent(parent, false);
        t.localPosition = pos; t.localRotation = Quaternion.Euler(euler); t.localScale = scale;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;           // the hands receive the room's shadows but don't throw their own
        r.receiveShadows = true;
        return t;
    }

    // The cards for the shuffle: thick white-edged cards with a printed back on top, made the first time they are needed.
    void BuildDeck()
    {
        deckRoot = new GameObject("Shuffle deck").transform;
        deckRoot.SetParent(rig, false);
        float length = CardLength * handScale, width = CardWidth * handScale;
        for (int i = 0; i < slabs.Length; i++)
        {
            var s = new GameObject("Card " + (i + 1)).transform;
            s.SetParent(deckRoot, false);
            Shape(s, PrimitiveType.Cube, "Edge", Vector3.zero, Vector3.zero, new Vector3(length, SlabThickness, width), paper);
            var top = CardVisual.CreateBackFace("Back", s).transform;
            top.localPosition = new Vector3(0f, SlabThickness * 0.5f + 0.0003f, 0f);
            top.localRotation = Quaternion.Euler(90f, 90f, 0f);                          // lying flat, face up, long edge left to right
            top.localScale = new Vector3(width * 0.985f, length * 0.985f, 1f);
            slabs[i] = s;
        }
        deckRoot.gameObject.SetActive(false);
    }

    void SnapToIdle()
    {
        lp = leftIdlePosition; rp = rightIdlePosition;
        lq = Quaternion.Euler(leftIdleRotation); rq = Quaternion.Euler(rightIdleRotation);
        left.root.localPosition = lp; left.root.localRotation = lq;
        right.root.localPosition = rp; right.root.localRotation = rq;
        Pose(left); Pose(right);
        poseReady = true;
        ShowCard();
        PlaceCard(1f);
    }

    // ------------------------------------------------------------------ the held card
    void ShowCard()
    {
        if (right == null || right.cardFace == null) return;
        if (!haveCard) { right.cardMount.gameObject.SetActive(false); return; }
        if (shownSprite != cardSprite || !right.cardMount.gameObject.activeSelf) CardVisual.SetFace(right.cardFace, cardSprite);
        shownSprite = cardSprite;
        right.cardMount.gameObject.SetActive(true);
    }

    // The card sits where the pinch was solved: against the side of the first finger, under the thumb's pad, held by its
    // near end. grow (0..1) grows it out from that point, so a new card appears from between the fingers and, being always
    // inside the space the full card takes, never passes through them.
    void PlaceCard(float grow)
    {
        var mount = right.cardMount;
        if (mount == null) return;
        mount.localPosition = PinchPoint + PinchAlong * ((CardLength * 0.5f - GripFromEdge) * grow);
        mount.localScale = new Vector3(CardWidth * grow, CardLength * grow, 1f);
    }

    // ------------------------------------------------------------------ fingers
    static float Smooth(float v) { v = Mathf.Clamp01(v); return v * v * (3f - 2f * v); }

    // Bends every finger: its relaxed curl plus its grip, the part that opens and closes the hand with the animations,
    // then the pinch (right hand) and the shuffle grip on top.
    void Pose(Hand h)
    {
        for (int i = 0; i < 4; i++)
        {
            var f = h.fingers[i];
            float g = Mathf.Clamp(h.baseGrip[i] + h.dyn, -0.45f, 1.1f);
            for (int j = 0; j < 3; j++)
            {
                float bend = f.relax[j] * (1f - Mathf.Max(0f, -g)) + f.grip[j] * g;
                if (i == 0 && h.pinch > 0f) bend = Mathf.Lerp(bend, PinchIndex[j], h.pinch);   // the first finger closes on the card
                if (h.cup > 0f) bend = Mathf.Lerp(bend, f.cup[j], h.cup);
                f.joint[j].localRotation = Quaternion.Euler(bend, j == 0 ? f.spread : 0f, 0f);
            }
        }
        float tg = Mathf.Clamp(0.25f + h.dyn * 0.8f, -0.2f, 1f);
        float p = Smooth(h.pinch), c = Smooth(h.cup);
        var t = h.thumb;
        // the thumb lies out and open; comes across and turns in to press the card against the first finger (pinch);
        // or lies flat along the near edge of a half deck (shuffle)
        float pitch = 18f + 24f * tg, yaw = 30f - 20f * Mathf.Max(0f, tg - 0.3f), b1 = t.relax[1] + t.grip[1] * tg, b2 = t.relax[2] + t.grip[2] * tg, roll = 0f;
        pitch = Mathf.Lerp(pitch, PinchThumb[0], p); yaw = Mathf.Lerp(yaw, PinchThumb[1], p);
        b1 = Mathf.Lerp(b1, PinchThumb[2], p); b2 = Mathf.Lerp(b2, PinchThumb[3], p); roll = Mathf.Lerp(roll, PinchThumb[4], p);
        pitch = Mathf.Lerp(pitch, 4f, c); yaw = Mathf.Lerp(yaw, h.cupThumbYaw, c);
        b1 = Mathf.Lerp(b1, 6f, c); b2 = Mathf.Lerp(b2, 6f, c); roll = Mathf.Lerp(roll, 0f, c);
        pitch -= h.thumbUp;
        t.joint[0].localRotation = Quaternion.Euler(pitch, h.side * yaw, h.side * roll);
        t.joint[1].localRotation = Quaternion.Euler(b1, 0f, 0f);
        t.joint[2].localRotation = Quaternion.Euler(b2, 0f, 0f);
    }

    // ------------------------------------------------------------------ the shuffle
    // One moment of the riffle shuffle, n from 0 to 1: places the cards and gives back where the hands should be.
    //   0.00-0.14  the deck comes up between the hands as they close on it
    //   0.16-0.28  the cut: the top half goes to the right hand, the bottom half to the left
    //   0.28-0.36  the thumbs lift the inner ends
    //   0.36-0.68  the riffle: the cards drop one at a time, left and right in turn
    //   0.70-0.82  the two halves are pushed into each other
    //   0.83-0.90  a tap to square the deck
    //   0.90-1.00  the left hand takes the deck away, the right hand goes back for the next card
    void ShuffleFrame(float n, ref Vector3 tlp, ref Vector3 trp, ref Quaternion tlq, ref Quaternion trq, out float cupL, out float cupR)
    {
        float arrive = Smooth(n / 0.14f), cut = Smooth((n - 0.16f) / 0.12f);
        float tilt = Smooth((n - 0.28f) / 0.08f) * (1f - Smooth((n - 0.68f) / 0.05f));
        float push = Smooth((n - 0.70f) / 0.12f), away = Smooth((n - 0.90f) / 0.10f);
        float tap = Mathf.Sin(Mathf.PI * Mathf.Clamp01((n - 0.83f) / 0.07f));
        float riffle = Smooth((n - 0.34f) / 0.04f) * (1f - Smooth((n - 0.64f) / 0.05f));
        float deckY = -0.25f * (1f - arrive) - 0.32f * away - 0.006f * tap;
        float length = CardLength * handScale;
        Vector3 centre = shufflePoint;

        for (int half = 0; half < 2; half++)
        {
            float s = half == 0 ? -1f : 1f;
            float fallenBelow = 0f;
            for (int i = 0; i < SlabsPerSide; i++)
            {
                int slot = 2 * i + half;                                                 // where it ends up in the shuffled deck
                float fallen = Smooth((n - (0.36f + 0.30f * slot / (2f * SlabsPerSide))) / 0.045f);
                // before it drops it rides on its own half (the right half starts as the top of the uncut deck)
                float before = i + fallenBelow + (half == 1 ? SlabsPerSide * (1f - cut) : 0f);
                float height = Mathf.Lerp(before, slot, fallen) * SlabThickness;
                var rot = Quaternion.Euler(0f, 0f, -s * RiffleTilt * tilt * (1f - fallen));   // inner end up until it drops
                float x = s * SplitDistance * cut * (1f - push);
                Vector3 outerEnd = centre + new Vector3(x + s * length * 0.5f, height + deckY, 0f);
                var card = slabs[half * SlabsPerSide + i];
                card.localRotation = rot;
                card.localPosition = outerEnd + rot * new Vector3(-s * length * 0.5f, SlabThickness * 0.5f, 0f);
                fallenBelow += fallen;
            }
        }

        // the hands: one over the outer end of each half, turned in, thumbs along the near edge meeting in the middle
        float shake = Mathf.Sin(n * shuffleDur * 70f) * riffle;
        Vector3 gripL = centre + new Vector3(-(0.250f - 0.03f * push), 0.070f - 0.008f * tap + 0.0015f * shake, -0.02f);
        Vector3 gripR = centre + new Vector3(0.250f - 0.03f * push, 0.070f - 0.008f * tap - 0.0015f * shake, -0.02f);
        float roll = 10f + RiffleTilt * tilt * 0.7f;
        Quaternion gripLq = Quaternion.Euler(-6f, 36f, roll), gripRq = Quaternion.Euler(-6f, -36f, -roll);

        Vector3 idleL = tlp, idleR = trp; Quaternion idleLq = tlq, idleRq = trq;
        tlp = Vector3.Lerp(idleL, gripL, arrive) + new Vector3(0f, -0.30f * away, -0.05f * away);   // down and out of sight with the deck
        tlq = Quaternion.Slerp(idleLq, gripLq, arrive);
        trp = Vector3.Lerp(Vector3.Lerp(idleR, gripR, arrive), idleR, away);
        trq = Quaternion.Slerp(Quaternion.Slerp(idleRq, gripRq, arrive), idleRq, away);
        cupL = arrive; cupR = arrive * (1f - away);
        left.thumbUp = right.thumbUp = 12f * riffle + 2f * shake;
        left.cupThumbYaw = right.cupThumbYaw = 46f - 25f * push;
    }

    void EndShuffle()
    {
        shuffleT = -1f;
        if (deckRoot != null) deckRoot.gameObject.SetActive(false);
        if (left != null) left.thumbUp = 0f;
        if (right != null) right.thumbUp = 0f;
    }

    // ------------------------------------------------------------------ every frame
    void LateUpdate()
    {
        if (rig == null) return;
        var hp = PlayerHealth.Instance;
        bool show = hp == null || (!hp.IsDown && !hp.IsDead);
        if (rig.gameObject.activeSelf != show) rig.gameObject.SetActive(show);
        if (!show) { throwT = -1f; if (shuffleT >= 0f) EndShuffle(); return; }
        if (!poseReady) SnapToIdle();

        float dt = Time.deltaTime;
        float breath = Mathf.Sin(Time.time * 1.7f) * 0.004f;
        Vector3 tlp = leftIdlePosition + Vector3.up * breath, trp = rightIdlePosition + Vector3.up * breath;
        Quaternion tlq = Quaternion.Euler(leftIdleRotation), trq = Quaternion.Euler(rightIdleRotation);
        float dynL = 0f, dynR = 0f, cupL = 0f, cupR = 0f;
        bool cardAway = false, shuffling = false;

        if (throwT >= 0f)
        {
            throwT += dt;
            float n = throwT / throwDur;
            if (n >= 1f) throwT = -1f;
            else
            {
                Vector3 wind = rightIdlePosition + new Vector3(0.12f, -0.05f, -0.10f);
                Vector3 rel = rightIdlePosition + new Vector3(-0.36f, 0.19f, 0.26f);
                Quaternion windQ = Quaternion.Euler(rightIdleRotation + new Vector3(6f, 20f, -14f));
                Quaternion relQ = Quaternion.Euler(rightIdleRotation + new Vector3(-8f, -20f, 46f));
                if (n < 0.3f) { float p = Smooth(n / 0.3f); trp = Vector3.Lerp(trp, wind, p); trq = Quaternion.Slerp(trq, windQ, p); dynR = 0.25f * p; }
                else if (n < 0.6f) { float p = Smooth((n - 0.3f) / 0.3f); trp = Vector3.Lerp(wind, rel, p); trq = Quaternion.Slerp(windQ, relQ, p); dynR = Mathf.Lerp(0.25f, -0.4f, p); }
                else { float p = Smooth((n - 0.6f) / 0.4f); trp = Vector3.Lerp(rel, rightIdlePosition, p); trq = Quaternion.Slerp(relQ, Quaternion.Euler(rightIdleRotation), p); dynR = Mathf.Lerp(-0.4f, 0f, p); }
                tlp += Vector3.up * Mathf.Sin(n * Mathf.PI) * 0.025f;
                cardAway = n < 0.78f;                                                    // the card has gone: the next one appears near the end
            }
        }

        if (shuffleT >= 0f)
        {
            if (shuffleDelay > 0f) shuffleDelay -= dt;                                   // the last throw is still finishing
            else
            {
                shuffleT += dt;
                if (shuffleT >= shuffleDur) EndShuffle();
                else
                {
                    if (deckRoot == null) BuildDeck();
                    if (!deckRoot.gameObject.activeSelf) deckRoot.gameObject.SetActive(true);
                    throwT = -1f; dynR = 0f; shuffling = true; cardAway = true;
                    tlp = leftIdlePosition; trp = rightIdlePosition; tlq = Quaternion.Euler(leftIdleRotation); trq = Quaternion.Euler(rightIdleRotation);
                    ShuffleFrame(shuffleT / shuffleDur, ref tlp, ref trp, ref tlq, ref trq, out cupL, out cupR);
                }
            }
        }

        if (!cardAway) cardIn = Mathf.MoveTowards(cardIn, 1f, dt * 8f);

        // sliding: both hands come back toward the body and apart, wrists turned up a little
        if (!lookedForMover) { lookedForMover = true; mover = GetComponentInParent<FirstPersonController>(); }
        bool sliding = mover != null && mover.IsSliding;
        slideK = Mathf.Lerp(slideK, sliding ? 1f : 0f, 1f - Mathf.Exp(-(sliding ? 14f : 7f) * dt));
        if (slideK > 0.001f && !shuffling)
        {
            tlp += new Vector3(-0.05f, 0.02f, 0f) * slideK; trp += new Vector3(0.05f, 0.02f, 0f) * slideK;
            tlq = tlq * Quaternion.Euler(-10f * slideK, 0f, 12f * slideK); trq = Quaternion.Euler(0f, 0f, -8f * slideK) * trq;
        }

        float k = 1f - Mathf.Exp(-(shuffling ? 40f : 24f) * dt);                 // a little slack, so the hands glide and never snap
        lp = Vector3.Lerp(lp, tlp, k); rp = Vector3.Lerp(rp, trp, k);
        lq = Quaternion.Slerp(lq, tlq, k); rq = Quaternion.Slerp(rq, trq, k);
        left.root.localPosition = lp; left.root.localRotation = lq;
        right.root.localPosition = rp; right.root.localRotation = rq;
        left.dyn = Mathf.Lerp(left.dyn, dynL, k); right.dyn = Mathf.Lerp(right.dyn, dynR, k);
        left.cup = Mathf.Lerp(left.cup, cupL, k); right.cup = Mathf.Lerp(right.cup, cupR, k);
        // the right hand closes into the pinch whenever it is not in the middle of a throw or a shuffle
        bool open = shuffling ? cupR > 0.5f : cardAway;
        right.pinch = Mathf.MoveTowards(right.pinch, open ? 0f : 1f, dt * 6f);
        Pose(left); Pose(right);

        if (right.cardMount != null)
        {
            if (cardAway || !haveCard) { cardIn = 0f; if (right.cardMount.gameObject.activeSelf) right.cardMount.gameObject.SetActive(false); }
            else
            {
                if (!right.cardMount.gameObject.activeSelf || shownSprite != cardSprite) ShowCard();
                PlaceCard(Mathf.Max(0.02f, Smooth(cardIn)));
            }
        }

        float push = 0f;
        if (eye != null && Physics.Raycast(eye.position, eye.forward, out var hit, reach, blockMask, QueryTriggerInteraction.Ignore))
            push = Mathf.Clamp(reach - hit.distance, 0f, 0.6f);
        retract = Mathf.Lerp(retract, push, 1f - Mathf.Exp(-14f * dt));

        // steps: the hands swing against the view's bob (so they seem to have weight), drop and tip forward at a sprint
        Vector3 wantOffset = Vector3.zero, wantTilt = Vector3.zero;
        if (mover != null)
        {
            Vector2 bob = mover.Bob; float strength = mover.BobStrength * (shuffling ? 0.35f : 1f) * stepSway;
            runK = Mathf.Lerp(runK, mover.IsSprinting ? 1f : 0f, 1f - Mathf.Exp(-8f * dt));
            wantOffset = new Vector3(bob.x * 1.6f * stepSway, -bob.y * 0.9f * stepSway - 0.035f * runK * stepSway, -0.02f * runK);
            wantTilt = new Vector3(5f * runK * stepSway, 0f, -bob.x * 55f * strength);
            wantOffset += new Vector3(0f, -0.035f, -slidePullBack) * slideK;
            wantTilt += new Vector3(-7f, 0f, 0f) * slideK;
        }
        float mk = 1f - Mathf.Exp(-16f * dt);
        moveOffset = Vector3.Lerp(moveOffset, wantOffset, mk); moveTilt = Vector3.Lerp(moveTilt, wantTilt, mk);
        rig.localPosition = new Vector3(0f, -retract * 0.35f, -retract) + moveOffset;
        rig.localRotation = Quaternion.Euler(moveTilt);
    }
}
