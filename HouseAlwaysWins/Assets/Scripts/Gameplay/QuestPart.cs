using UnityEngine;

// A slot machine part lying around the map (the lever, the reels, the fuse). Look at it and press F to pick it up.
// It reports to the SlotMachineQuest, which needs every part before the machine can be rebuilt.
public class QuestPart : MonoBehaviour, IInteractable
{
    [Tooltip("Name shown in prompts and on the parts list.")]
    public string partName = "part";
    public SlotMachineQuest quest;
    [Tooltip("A faint pulsing light so the part can be found in the dark.")]
    public bool glow = true;
    public Color glowColor = new Color(1f, 0.78f, 0.45f);
    public AudioClip pickupSound;

    public bool Collected { get; private set; }
    Light _light;

    void Start()
    {
        if (quest == null) quest = FindAnyObjectByType<SlotMachineQuest>();
        if (!glow) return;
        var go = new GameObject("Part Glow");
        go.transform.SetParent(transform, false);
        var r = GetComponentInChildren<Renderer>();
        go.transform.position = (r != null ? r.bounds.center : transform.position) + Vector3.up * 0.35f;
        _light = go.AddComponent<Light>();
        _light.type = LightType.Point; _light.color = glowColor; _light.range = 2.2f; _light.intensity = 0.8f;
        _light.shadows = LightShadows.None;
    }

    void Update()
    {
        if (_light != null) _light.intensity = 0.55f + 0.35f * Mathf.Sin(Time.time * 2.2f);
    }

    public string GetPrompt(PlayerInteractor who) => Collected ? null : $"Press F to pick up the {partName}";
    public bool CanInteract(PlayerInteractor who) => !Collected;

    public void Interact(PlayerInteractor who)
    {
        if (Collected) return;
        Collected = true;
        if (pickupSound != null) AudioSource.PlayClipAtPoint(pickupSound, transform.position);
        else GameSfx.Play("Pickup", GameSfx.PickupVolume);
        if (quest != null) quest.Collect(this);
        gameObject.SetActive(false);
    }
}
