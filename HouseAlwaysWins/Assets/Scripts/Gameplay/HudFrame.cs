using UnityEngine;

// Drawn first, behind everything else on the HUD: a soft dark plate in each bottom corner so the numbers read against
// fire and lava, and a brass hairline above the points.
public class HudFrame : MonoBehaviour
{
    void OnGUI()
    {
        GUI.depth = 20;                                     // behind the other HUD scripts
        if (Event.current.type != EventType.Repaint || GameIntro.Playing) return;
        if (ZombieDirector.Instance == null || PlayerPoints.Instance == null) return;      // not in the game (a menu scene)
        var m = Hud.Begin();
        var old = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.62f);
        GUI.DrawTexture(new Rect(0f, Hud.H - 176f, 560f, 176f), Hud.FadeRight);
        GUI.DrawTexture(new Rect(Hud.W - 520f, Hud.H - 196f, 520f, 196f), Hud.FadeLeft);
        // brass hairline under the health bar, fading out to the right
        GUI.color = new Color(Hud.Gold.r, Hud.Gold.g, Hud.Gold.b, 0.55f);
        GUI.DrawTexture(new Rect(Hud.ColumnX, Hud.H - 49f, Hud.BarWidth, 1.5f), Texture2D.whiteTexture);
        GUI.color = old;
        Hud.End(m);
    }
}
