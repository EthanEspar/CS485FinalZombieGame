using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

/* The broken slot machine in the middle of the game floor.
   Collect every part (QuestPart), then hold F on the machine: a bar fills, the machine comes back to life
   and the Showroom door opens. The setup menu puts this on the machine and fills in the references. */
public class SlotMachineQuest : MonoBehaviour, IHoldInteractable
{
    public QuestPart[] parts;
    public GameObject[] brokenVisuals;
    public GameObject[] fixedVisuals;
    public float holdSeconds = 4f;
    public BuyableDoor doorToOpen;
    public string doneMessage = "The Showroom doors are open";
    public AudioClip rebuildSound;
    public UnityEvent onRebuilt;

    public bool IsBuilt { get; private set; }
    readonly HashSet<QuestPart> _have = new HashSet<QuestPart>();
    GUIStyle _style, _shadow;

    void Awake() { Show(false); }

    void Show(bool built)
    {
        if (brokenVisuals != null) foreach (var g in brokenVisuals) if (g != null) g.SetActive(!built);
        if (fixedVisuals != null) foreach (var g in fixedVisuals) if (g != null) g.SetActive(built);
    }

    int Total => parts != null ? parts.Length : 0;
    bool HasAll => _have.Count >= Total;
    /// Has this part been picked up? The scoreboard asks (Scoreboard.cs).
    public bool Has(QuestPart part) => part != null && _have.Contains(part);

    public void Collect(QuestPart part)
    {
        if (part == null || !_have.Add(part)) return;
        HudToast.Show(HasAll ? "All parts found. Rebuild the slot machine." : $"Picked up the {part.partName} ({_have.Count}/{Total})", 3.5f);
    }

    public float HoldSeconds => holdSeconds;

    public string GetPrompt(PlayerInteractor who)
    {
        if (IsBuilt) return null;
        if (HasAll) return "Hold F to rebuild the slot machine";
        var missing = new List<string>();
        if (parts != null) foreach (var p in parts) if (p != null && !_have.Contains(p)) missing.Add(p.partName);
        return $"The slot machine is broken. Missing: {string.Join(", ", missing)} ({_have.Count}/{Total} parts)";
    }

    public bool CanInteract(PlayerInteractor who) => !IsBuilt && HasAll;

    public void Interact(PlayerInteractor who)
    {
        if (!CanInteract(who)) return;
        IsBuilt = true;
        Show(true);
        if (rebuildSound != null) AudioSource.PlayClipAtPoint(rebuildSound, transform.position);
        else GameSfx.Play("Purchase", GameSfx.PurchaseVolume);
        if (doorToOpen != null) doorToOpen.Open();
        if (!string.IsNullOrEmpty(doneMessage)) HudToast.Show(doneMessage, 5f);
        onRebuilt?.Invoke();
    }

    // The parts list, top right, from the first pickup until the machine is rebuilt.
    void OnGUI()
    {
        if (IsBuilt || _have.Count == 0 || parts == null) return;
        if (_style == null)
        {
            _style = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.UpperRight };
            _shadow = new GUIStyle(_style); _shadow.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
        }
        float y = 20f;
        Line("Slot machine parts", new Color(1f, 0.85f, 0.35f), ref y);
        foreach (var p in parts)
        {
            if (p == null) continue;
            bool have = _have.Contains(p);
            Line((have ? "[x] " : "[  ] ") + p.partName, have ? Color.white : new Color(1f, 1f, 1f, 0.55f), ref y);
        }
    }

    void Line(string text, Color color, ref float y)
    {
        var r = new Rect(Screen.width - 340, y, 312, 28);
        GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, _shadow);
        _style.normal.textColor = color; GUI.Label(r, text, _style);
        y += 26f;
    }
}
