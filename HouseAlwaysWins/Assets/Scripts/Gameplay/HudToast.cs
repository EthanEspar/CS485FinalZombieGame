using UnityEngine;

// A short message near the top of the screen ("The Showroom doors are open").
public class HudToast : MonoBehaviour
{
    static HudToast instance;
    string text; float until, shownAt;
    GUIStyle style, shadow;

    public static void Show(string message, float seconds = 4f)
    {
        if (!Application.isPlaying) return;
        if (instance == null)
        {
            var go = new GameObject("HudToast");
            instance = go.AddComponent<HudToast>();
        }
        instance.text = message; instance.shownAt = Time.time; instance.until = Time.time + seconds;
    }

    void OnGUI()
    {
        var hudMatrix = Hud.Begin();          // the HUD's own size (see Hud)
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        if (string.IsNullOrEmpty(text) || Time.time > until) return;
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            shadow = new GUIStyle(style);
        }
        float a = Mathf.Clamp01(Mathf.Min((Time.time - shownAt) / 0.3f, (until - Time.time) / 0.6f));
        style.normal.textColor = new Color(1f, 0.9f, 0.75f, a); shadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f * a);
        var r = new Rect(0, Hud.H * 0.2f, Hud.W, 50);
        GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, shadow);
        GUI.Label(r, text, style);
    }
}
