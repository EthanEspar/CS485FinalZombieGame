using System;
using UnityEngine;
using UnityEngine.InputSystem;

// The player's points. Put it on the player.
public class PlayerPoints : MonoBehaviour
{
    public static PlayerPoints Instance { get; private set; }

    [Tooltip("Points the player starts the game with.")]
    public int startingPoints = 500;

    [Tooltip("Editor only: press F1 in Play mode to get 1000 points, for testing purchases before zombies give points.")]
    public bool editorCheatKey = true;

    public int Points { get; private set; }
    /// Every point earned this game, spent or not. This is the Score on the scoreboard (Scoreboard.cs).
    public int TotalEarned { get; private set; }
    public event Action<int> Changed;

    GUIStyle style, gain;
    string lastGain; float gainAt = -9f;

    void Awake()
    {
        Instance = this;
        Points = startingPoints; TotalEarned = startingPoints;
    }

    public void Add(int amount, string note = null)
    {
        if (amount <= 0) return;
        Points += amount; TotalEarned += amount;
        lastGain = "+" + amount + (string.IsNullOrEmpty(note) ? "" : "  " + note); gainAt = Time.time;
        Changed?.Invoke(Points);
    }

    public bool CanAfford(int amount) => Points >= amount;

    static float lastDeny = -9f;
    /// The "can't afford" sound (Resources/Audio/Sfx/Deny). Mashing F plays it at most four times a second.
    public static void Deny()
    {
        if (Time.unscaledTime - lastDeny < 0.25f) return;
        lastDeny = Time.unscaledTime;
        GameSfx.Play("Deny", GameSfx.DenyVolume);
    }

    public bool TrySpend(int amount)
    {
        if (amount < 0) return false;
        if (Points < amount) { Deny(); return false; }                        // the perk machines and anything else that asks to be paid
        Points -= amount;
        Changed?.Invoke(Points);
        if (amount > 0) GameSfx.Play("Purchase", GameSfx.PurchaseVolume);       // the cha-ching: every purchase in the game goes through here
        return true;
    }

#if UNITY_EDITOR
    void Update()
    {
        if (editorCheatKey && Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame) Add(1000);
    }
#endif

    void OnGUI()
    {
        var hudMatrix = Hud.Begin();          // the HUD's own size (see Hud)
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        if (style == null)
        {
            style = new GUIStyle(GUI.skin.label) { fontSize = 26, alignment = TextAnchor.MiddleLeft };
            if (Hud.Display != null) style.font = Hud.Display; else style.fontStyle = FontStyle.Bold;
            gain = new GUIStyle(style) { fontSize = 20 };
        }
        // under the health bar, beside the round number
        string text = "$" + Points;
        var r = new Rect(Hud.ColumnX, Hud.H - 50f, 300f, 34f);
        Hud.Shadowed(r, text, style, new Color(1f, 0.85f, 0.35f));

        // what was just earned, fading out beside the total
        float age = Time.time - gainAt;
        if (lastGain != null && age < 1.4f)
        {
            float x = r.x + style.CalcSize(new GUIContent(text)).x + 16f;
            Hud.Shadowed(new Rect(x, r.y + 2f - age * 8f, 320f, 30f), lastGain, gain, new Color(1f, 0.95f, 0.7f), Mathf.Clamp01(1.4f - age));
        }
    }
}
