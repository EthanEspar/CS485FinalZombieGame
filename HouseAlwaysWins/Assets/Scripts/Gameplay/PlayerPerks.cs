using System;
using System.Collections.Generic;
using UnityEngine;

public enum Perk { Jugger, DeepImpact, DoubleTap, Medic }

/* The perks the player owns.
   How perks work: Jugger: gives +150 health to the player
   Double Tap: 2x damage and 2x throw rate
   Medic: a self-revive plus 2x health regen, and every perk is lost when the player goes down.
   Deep Impact: each card also takes a share of the zombie's full health, so it keeps up as rounds get harder. */
public class PlayerPerks : MonoBehaviour
{
    public static PlayerPerks Instance { get; private set; }

    [Header("Jugger")]
    public float juggerHealthBonus = 150f;
    [Header("Double Tap")]
    public float doubleTapDamage = 2f;
    public float doubleTapThrowRate = 2f;
    [Header("Deep Impact")]
    [Range(0f, 0.5f)] public float deepImpactShare = 0.08f;
    [Header("Medic")]
    public float medicRegen = 2f;

    readonly HashSet<Perk> owned = new HashSet<Perk>();
    public int SelfRevives { get; private set; }
    public event Action Changed;

    GUIStyle chip;
    Texture2D[] icons;

    void Awake() { Instance = this; }

    public static bool Has(Perk p) => Instance != null && Instance.owned.Contains(p);
    public bool Owns(Perk p) => owned.Contains(p);

    public void Give(Perk p)
    {
        owned.Add(p);
        if (p == Perk.Medic) SelfRevives = 1;
        Changed?.Invoke();
    }

    /// Uses up the self-revive. True if there was one.
    public bool UseSelfRevive()
    {
        if (SelfRevives <= 0) return false;
        SelfRevives--;
        return true;
    }

    public void LoseAll()
    {
        if (owned.Count == 0) return;
        owned.Clear();
        Changed?.Invoke();
    }

    public static string Name(Perk p) => p switch
    {
    Perk.Jugger     => "JUGGER",
    Perk.DeepImpact => "DEEP IMPACT",
    Perk.DoubleTap  => "DBL TAP",
    Perk.Medic      => "MEDIC",
    _               => p.ToString(),
    };

    public static string Effect(Perk p) =>
        p == Perk.Jugger ? "+150 health"
        : p == Perk.DeepImpact ? "cards hit harder the tougher the zombie"
        : p == Perk.DoubleTap ? "double damage, throw twice as fast"
        : "self-revive, heal twice as fast";

    public static Color Tint(Perk p) =>
        p == Perk.Jugger ? new Color(0.85f, 0.20f, 0.17f)
        : p == Perk.DeepImpact ? new Color(0.25f, 0.62f, 0.96f)
        : p == Perk.DoubleTap ? new Color(1f, 0.55f, 0.10f)
        : new Color(0.32f, 0.82f, 0.42f);

    // Owned perks as a row of icons above the health bar (Assets/Resources/PerkIcons/Perk_<Name>.png).
    // If an icon file is missing, that perk shows as a coloured tag with its name instead.
    void OnGUI()
    {
        var hudMatrix = Hud.Begin();          // the HUD's own size (see Hud)
        try { DrawHud(); } finally { Hud.End(hudMatrix); }
    }

    void DrawHud()
    {
        if (owned.Count == 0) return;
        var all = (Perk[])Enum.GetValues(typeof(Perk));
        if (icons == null || icons.Length != all.Length)          // (Unity can hand back an empty array after a reload)
        {
            icons = new Texture2D[all.Length];
            foreach (Perk p in all) icons[(int)p] = Resources.Load<Texture2D>("PerkIcons/Perk_" + p);
        }
        if (chip == null)
        {
            chip = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            chip.normal.textColor = new Color(0.06f, 0.05f, 0.05f);
        }
        const float size = 44f;
        float x = Hud.ColumnX, y = Hud.H - 148f;
        var old = GUI.color;
        foreach (Perk p in Enum.GetValues(typeof(Perk)))
        {
            if (!owned.Contains(p)) continue;
            var icon = icons[(int)p];
            if (icon != null)
            {
                GUI.color = Color.white;
                GUI.DrawTexture(new Rect(x, y, size, size), icon, ScaleMode.ScaleToFit, true);
                x += size + 8f;
                continue;
            }
            string n = Name(p);
            float w = 22f + n.Length * 9.5f;
            GUI.color = new Color(0f, 0f, 0f, 0.7f); GUI.DrawTexture(new Rect(x - 2, y + 7, w + 4, 30), Texture2D.whiteTexture);
            GUI.color = Tint(p); GUI.DrawTexture(new Rect(x, y + 9, w, 26), Texture2D.whiteTexture);
            GUI.color = Color.white; GUI.Label(new Rect(x, y + 9, w, 26), n, chip);
            x += w + 8f;
        }
        GUI.color = old;
    }
}
