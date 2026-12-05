using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

// Lit playing cards.
// The team's CardProjectile draws a thrown card as a flat SpriteRenderer, and a sprite ignores the scene's lights: a card
// thrown into a dark room stayed bright white. This builds the same card (same artwork, same size) as a real lit mesh, with
// a printed back, so it picks up the light of the room it flies through. The same mesh is the card held in the first-person
// hand. The team's scripts are not edited: the new mesh is added to the thrown card after the team's script has made it.
public static class CardVisual
{
    static readonly Dictionary<Sprite, Mesh> fronts = new Dictionary<Sprite, Mesh>();
    static readonly Dictionary<Texture, Material> frontMats = new Dictionary<Texture, Material>();
    static Mesh backMesh;
    static Material backMat;
    static Mesh plainMesh;
    static Texture2D backTex;
    static FieldInfo artworkField;
    static bool looked;

    /// Never darker than this share of the card's own colour, so a card is still readable in a pitch-black corner.
    const float EmissionFloor = 0.05f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { fronts.Clear(); frontMats.Clear(); backMesh = null; backMat = null; plainMesh = null; backTex = null; looked = false; }

    /// The artwork of a card from the team's artwork library (null if it has none).
    public static Sprite SpriteFor(ThrowingCard weapon, ThrowingCard.Card card)
    {
        if (weapon == null) return null;
        if (!looked)
        {
            looked = true;
            artworkField = typeof(ThrowingCard).GetField("artworkLibrary", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }
        var lib = artworkField != null ? artworkField.GetValue(weapon) as CardArtworkLibrary : null;
        return lib != null ? lib.GetSprite(card.suit, card.rank) : null;
    }

    static Shader LitShader()
    {
        var s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        if (s == null) s = Shader.Find("Unlit/Texture");
        return s;
    }

    public static Material MakeMaterial(Color colour, Texture map, float smoothness, float metallic = 0f)
    {
        var m = new Material(LitShader());
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour); else m.color = colour;
        if (map != null)
        {
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", map);
            m.mainTexture = map;
        }
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_EmissionColor") && EmissionFloor > 0f)
        {
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", colour * EmissionFloor);
            if (map != null && m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", map);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }
        return m;
    }

    // ------------------------------------------------------------ meshes
    // A card-shaped rounded rectangle, 1 x 1 (scale it to the card's size). Corner radii are in unit space.
    static Mesh RoundedRect(Vector2 uvMin, Vector2 uvMax, bool back, float rx = 0.07f, float ry = 0.05f)
    {
        const int seg = 5;
        var verts = new List<Vector3> { Vector3.zero };
        var uvs = new List<Vector2>();
        var corners = new[] { new Vector2(0.5f - rx, 0.5f - ry), new Vector2(-0.5f + rx, 0.5f - ry), new Vector2(-0.5f + rx, -0.5f + ry), new Vector2(0.5f - rx, -0.5f + ry) };
        for (int c = 0; c < 4; c++)
            for (int i = 0; i <= seg; i++)
            {
                float a = (c * 90f + i * 90f / seg) * Mathf.Deg2Rad;                    // counter-clockwise from the top right
                verts.Add(new Vector3(corners[c].x + Mathf.Cos(a) * rx, corners[c].y + Mathf.Sin(a) * ry, 0f));
            }
        foreach (var v in verts)
        {
            float u = back ? 1f - (v.x + 0.5f) : v.x + 0.5f;                            // seen from behind the picture is mirrored
            uvs.Add(new Vector2(Mathf.Lerp(uvMin.x, uvMax.x, u), Mathf.Lerp(uvMin.y, uvMax.y, v.y + 0.5f)));
        }
        var tris = new List<int>();
        int n = verts.Count - 1;
        for (int i = 0; i < n; i++)
        {
            int a = 1 + i, b = 1 + (i + 1) % n;
            if (back) { tris.Add(0); tris.Add(a); tris.Add(b); }                        // a card's back faces +z
            else { tris.Add(0); tris.Add(b); tris.Add(a); }                             // its front faces -z, towards the thrower
        }
        var normals = new List<Vector3>();
        for (int i = 0; i < verts.Count; i++) normals.Add(back ? Vector3.forward : Vector3.back);
        var mesh = new Mesh { name = back ? "Card back" : "Card front" };
        mesh.SetVertices(verts); mesh.SetUVs(0, uvs); mesh.SetNormals(normals); mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh FrontMesh(Sprite sprite)
    {
        if (sprite == null) return null;
        if (fronts.TryGetValue(sprite, out var m) && m != null) return m;
        var tex = sprite.texture; var r = sprite.textureRect;
        float inset = 1.5f;                                                             // stay inside the card's edge so no transparent pixel is shown
        var min = new Vector2((r.xMin + inset) / tex.width, (r.yMin + inset) / tex.height);
        var max = new Vector2((r.xMax - inset) / tex.width, (r.yMax - inset) / tex.height);
        m = RoundedRect(min, max, false);
        fronts[sprite] = m;
        return m;
    }

    static Mesh BackMesh() { if (backMesh == null) backMesh = RoundedRect(Vector2.zero, Vector2.one, true); return backMesh; }

    // The printed back: white with a thin red border and slanted red lines, like the backs in the team's deck.
    static Texture2D BackTexture()
    {
        if (backTex != null) return backTex;
        const int w = 96, h = 136;
        var t = new Texture2D(w, h, TextureFormat.RGB24, true) { name = "Card back (made in code)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[w * h];
        var white = new Color(0.99f, 0.99f, 0.97f);
        var grey = new Color(0.93f, 0.93f, 0.94f);
        var red = new Color(0.72f, 0.12f, 0.2f);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color c = white;
                bool border = x >= 5 && x < w - 5 && y >= 5 && y < h - 5 && (x < 7 || x >= w - 7 || y < 7 || y >= h - 7);
                bool inner = x >= 12 && x < w - 12 && y >= 12 && y < h - 12;
                if (inner) c = grey;
                if (inner)
                {
                    float d = (x * 0.78f + y * 0.62f) % 9f;                              // slanted lines
                    if (d < 1.6f) c = red;
                }
                if (border) c = red;
                px[y * w + x] = c;
            }
        t.SetPixels(px); t.Apply(true);
        return backTex = t;
    }

    static Material FrontMaterial(Texture tex)
    {
        if (tex == null) return null;
        if (!frontMats.TryGetValue(tex, out var m) || m == null) frontMats[tex] = m = MakeMaterial(Color.white, tex, 0.35f);
        return m;
    }

    static Material BackMaterial() { if (backMat == null) backMat = MakeMaterial(Color.white, BackTexture(), 0.35f); return backMat; }

    // ------------------------------------------------------------ cards in the scene
    /// A lit card: face on the -z side, back on the +z side, 1 x 1 unit (scale the returned object to the card's size).
    /// With no sprite the face is the printed back on both sides. Returns the two renderers so the face can be swapped.
    public static GameObject Create(string name, Sprite face, Transform parent, out MeshRenderer frontRenderer)
    {
        var root = new GameObject(name);
        root.transform.SetParent(parent, false);
        frontRenderer = Face(root.transform, "Front", face);
        var back = new GameObject("Back");
        back.transform.SetParent(root.transform, false);
        back.transform.localPosition = new Vector3(0f, 0f, 0.002f);
        back.AddComponent<MeshFilter>().sharedMesh = BackMesh();
        Setup(back.AddComponent<MeshRenderer>(), BackMaterial());
        return root;
    }

    static MeshRenderer Face(Transform parent, string name, Sprite face)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>();
        var r = go.AddComponent<MeshRenderer>();
        SetFace(r, face);
        return r;
    }

    /// Puts a card's artwork on a face made by Create (null shows the printed back).
    public static void SetFace(MeshRenderer r, Sprite face)
    {
        if (r == null) return;
        var f = r.GetComponent<MeshFilter>();
        var mesh = FrontMesh(face);
        if (mesh == null)
        {
            // no artwork: show the printed back, mirrored so it is the right way round from the front
            if (plainMesh == null) plainMesh = RoundedRect(Vector2.zero, Vector2.one, false);
            f.sharedMesh = plainMesh;
            Setup(r, BackMaterial());
            return;
        }
        f.sharedMesh = mesh;
        Setup(r, FrontMaterial(face.texture));
    }

    /// One printed back on its own, 1 x 1, looking down its -z (scale it to the card's size). The tops of the cards being shuffled.
    public static MeshRenderer CreateBackFace(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        if (plainMesh == null) plainMesh = RoundedRect(Vector2.zero, Vector2.one, false);
        go.AddComponent<MeshFilter>().sharedMesh = plainMesh;
        var r = go.AddComponent<MeshRenderer>();
        Setup(r, BackMaterial());
        return r;
    }

    static void Setup(MeshRenderer r, Material m)
    {
        r.sharedMaterial = m;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = true;
    }

    /// Swaps the flat sprite on a card the team's CardProjectile just made for a lit mesh with the same artwork, flying flat
    /// like a frisbee (see FrisbeeCard). The team's card itself is left as it is: it still flies, spins and hits the same way,
    /// only what you see changes.
    public static void Relight(GameObject thrownCard, Sprite face)
    {
        if (thrownCard == null || face == null) return;
        if (FrisbeeCard.Has(thrownCard.transform)) return;
        var art = thrownCard.transform.Find("Card Artwork");
        if (art == null) return;                                // no artwork was used (a plain coloured card): leave it alone
        var sr = art.GetComponent<SpriteRenderer>();
        if (sr != null) sr.enabled = false;
        // not a child of the thrown card: that one is squashed to the card's shape and tumbles face-first, which would skew
        // and tumble this too. It follows the card instead and removes itself when the card is gone.
        var lit = Create("Lit Card (flat)", face, null, out _);
        lit.AddComponent<FrisbeeCard>().Follow(thrownCard.transform);
    }

    /// For the card the weapon has just thrown: finds it and relights it.
    public static void RelightLatest(ThrowingCard weapon, ThrowingCard.Card card)
    {
        var face = SpriteFor(weapon, card);
        if (face == null) return;
        var tags = ThrownCardTag.Active;
        for (int i = tags.Count - 1; i >= 0; i--)
            if (tags[i] != null && tags[i].name == card.CardName) { Relight(tags[i].gameObject, face); return; }
    }
}
