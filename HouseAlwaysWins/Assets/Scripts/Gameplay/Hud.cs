using UnityEngine;

/* The HUD's shared pieces: its size, where the bottom-left pieces sit so the scripts that draw them line up, the font,
   and the few pictures it needs (made in code, so there are no image files to import).

   Size: every HUD script draws between Hud.Begin() and Hud.End(), in a space Hud.W wide and Hud.H tall, which is then
   scaled up to the screen. Hud.Size is the "slightly bigger" knob (1 = the old size on a 1080p screen); on screens taller
   than 1080 it grows with the screen so it never ends up tiny.

   Bottom left: the round number in the corner (ZombieDirector), and to its right, from the top down: perk icons
   (PlayerPerks), the health number and bar (PlayerHealth), the points (PlayerPoints).
   Bottom right: the deck dial (CardWeaponBridge): a poker chip ringed with one bulb per card left, the count in the
   middle, and the next card beside it.
   The look is the game's own: casino chips, marquee bulbs, brass and cream on black. */
public static class Hud
{
    /// How much bigger than the original HUD everything is drawn.
    public static float Size = 1.15f;
    public static float Scale
    {
        get
        {
            float s = Mathf.Max(1f, Screen.height / 1080f) * Size;
            // a narrow window (or a tall one): shrink until both bottom corners fit side by side
            if (Screen.width / s < MinWidth) s = Screen.width / MinWidth;
            return Mathf.Max(0.25f, s);
        }
    }
    const float MinWidth = 1150f;
    /// The HUD's own width and height (the screen's, divided by Scale). Use these instead of Screen.width / Screen.height.
    public static float W => Screen.width / Scale;
    public static float H => Screen.height / Scale;

    /// Start drawing HUD: everything until End is scaled. Returns what to hand back to End.
    public static Matrix4x4 Begin()
    {
        var old = GUI.matrix;
        float s = Scale;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
        return old;
    }
    public static void End(Matrix4x4 old) { GUI.matrix = old; }

    public const float Left = 28f;
    /// Width of the round number, set by ZombieDirector while it draws it. 0 before round 1.
    public static float RoundWidth;
    /// Left edge of the column beside the round number.
    public static float ColumnX => Left + (RoundWidth > 0f ? RoundWidth + 26f : 0f);
    public const float BarWidth = 250f;

    public static readonly Color Gold = new Color(1f, 0.82f, 0.38f), Cream = new Color(0.95f, 0.92f, 0.85f), Red = new Color(0.74f, 0.07f, 0.04f);

    static Font display; static bool looked;
    /// The tall display font (Anton, Assets/Resources/Fonts). Null if it isn't in the project: the default font is used then.
    public static Font Display
    {
        get
        {
            if (!looked) { looked = true; display = Resources.Load<Font>("Fonts/Anton-Regular"); }
            return display;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { looked = false; display = null; chip = null; dot = null; fadeRight = null; fadeLeft = null; RoundWidth = 0f; }

    /// Text with a soft dark shadow behind it.
    public static void Shadowed(Rect r, string text, GUIStyle style, Color color, float alpha = 1f)
    {
        var old = style.normal.textColor;
        style.normal.textColor = new Color(0f, 0f, 0f, 0.85f * alpha);
        GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, style);
        style.normal.textColor = new Color(color.r, color.g, color.b, color.a * alpha);
        GUI.Label(r, text, style);
        style.normal.textColor = old;
    }

    /// A filled rectangle.
    public static void Fill(Rect r, Color c)
    {
        var old = GUI.color; GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    // ------------------------------------------------------------------ pictures made in code
    static Texture2D chip, dot, fadeRight, fadeLeft;

    /// A round bulb (white, tint it with GUI.color).
    public static Texture2D Dot
    {
        get
        {
            if (dot != null) return dot;
            const int n = 32;
            dot = New(n, n, "HUD bulb");
            var px = new Color[n * n];
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float d = Mathf.Sqrt((x - 15.5f) * (x - 15.5f) + (y - 15.5f) * (y - 15.5f)) / 15.5f;
                float a = Mathf.Clamp01((1f - d) * 8f);
                float glow = Mathf.Lerp(1f, 0.82f, Mathf.Clamp01(d));               // a touch brighter in the middle
                px[y * n + x] = new Color(glow, glow, glow, a);
            }
            dot.SetPixels(px); dot.Apply(false, true);
            return dot;
        }
    }

    /// The deck dial's plate: a poker chip. Red rim with eight cream inserts, a brass line, a black felt middle.
    public static Texture2D Chip
    {
        get
        {
            if (chip != null) return chip;
            const int n = 256; const float c = (n - 1) * 0.5f;
            chip = New(n, n, "HUD chip");
            var px = new Color[n * n];
            Color rim = new Color(0.42f, 0.04f, 0.05f), insert = new Color(0.90f, 0.86f, 0.76f), brass = new Color(0.80f, 0.62f, 0.26f);
            Color felt = new Color(0.045f, 0.035f, 0.035f), track = new Color(0.085f, 0.06f, 0.055f);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
            {
                float dx = (x - c) / c, dy = (y - c) / c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg; if (ang < 0f) ang += 360f;
                Color col;
                if (r > 0.80f)
                {
                    float seg = Mathf.Repeat(ang + 11.25f, 45f);                      // eight inserts, each 22.5 degrees wide
                    float edge = Mathf.Min(seg, 22.5f - seg);
                    float k = seg < 22.5f ? Mathf.Clamp01(edge * 1.4f) : 0f;
                    col = Color.Lerp(rim, insert, k);
                    col *= Mathf.Lerp(0.78f, 1f, Mathf.Clamp01((1f - r) * 14f + 0.2f));  // the rim darkens to its edge
                    col.a = 1f;
                }
                else if (r > 0.765f) col = brass;
                else if (r > 0.745f) col = new Color(0.02f, 0.015f, 0.015f);
                else if (r > 0.585f) col = track;                                      // where the bulbs sit
                else if (r > 0.565f) col = Color.Lerp(brass, felt, 0.45f);
                else col = Color.Lerp(felt * 1.5f, felt, Mathf.Clamp01(r / 0.565f));
                float alpha = Mathf.Clamp01((1f - r) * c * 0.9f);                      // soft outer edge
                px[y * n + x] = new Color(col.r, col.g, col.b, alpha * (r > 0.80f ? 1f : 0.94f));
            }
            chip.SetPixels(px); chip.Apply(true, true);
            return chip;
        }
    }

    /// Black fading out to the right (the plate behind the bottom-left corner) and to the left (behind the deck dial).
    public static Texture2D FadeRight { get { if (fadeRight == null) fadeRight = Fade(false); return fadeRight; } }
    public static Texture2D FadeLeft { get { if (fadeLeft == null) fadeLeft = Fade(true); return fadeLeft; } }

    static Texture2D Fade(bool toLeft)
    {
        const int w = 128, h = 32;
        var t = New(w, h, "HUD fade");
        var px = new Color[w * h];
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            float u = x / (w - 1f); if (toLeft) u = 1f - u;
            float v = y / (h - 1f);
            float a = Mathf.SmoothStep(1f, 0f, u) * Mathf.SmoothStep(0f, 1f, Mathf.Min(v, 1f - v) * 5f);
            px[y * w + x] = new Color(0f, 0f, 0f, a);
        }
        t.SetPixels(px); t.Apply(false, true);
        return t;
    }

    static Texture2D New(int w, int h, string name) =>
        new Texture2D(w, h, TextureFormat.RGBA32, false) { name = name + " (made in code)", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.HideAndDontSave };

    // ------------------------------------------------------------------ the plates behind the corners (HudFrame.cs)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (Object.FindAnyObjectByType<HudFrame>() != null) return;
        var go = new GameObject("HUD frame (made at run time)");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<HudFrame>();
    }
}
