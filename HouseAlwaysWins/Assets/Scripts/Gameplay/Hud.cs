using UnityEngine;

/* Fix Later
   Where the pieces of the bottom-left HUD sit, so the scripts that draw them line up:
   the round number in the corner (ZombieDirector), and to its right, from the top down:
   perk icons (PlayerPerks), the health number and bar (PlayerHealth), the points (PlayerPoints). */
public static class Hud
{
    public const float Left = 28f;
    /// Width of the round number, set by ZombieDirector while it draws it. 0 before round 1.
    public static float RoundWidth;
    /// Left edge of the column beside the round number.
    public static float ColumnX => Left + (RoundWidth > 0f ? RoundWidth + 26f : 0f);
    public const float BarWidth = 250f;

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
}
