using System.Collections.Generic;
using UnityEngine;

// Brings the lava to life while the game runs:
//   lavaMaterial   - the tiling lava (furnace, showroom cracks, outside seams): slowly drifts and pulses
//   glowMaterials  - the painted lava floors: the glow pulses (the texture itself can't move)
// Added automatically by "House Always Wins > Build Lights + Hell FX" (on the GEN_HellVolume object).
// Works on runtime copies of the materials, so the assets on disk never change.
public class LavaAnimator : MonoBehaviour
{
    public Material lavaMaterial;
    public Material[] glowMaterials;
    public Vector2 flow = new Vector2(0.006f, 0.004f);
    [Range(0f, 1f)] public float pulse = 0.3f;
    public float pulseSpeed = 0.35f;

    class Item { public Material inst; public Color baseEmission; public bool scroll; public float phase; }
    readonly List<Item> _items = new List<Item>();

    void Start()
    {
        var map = new Dictionary<Material, Material>();
        void Add(Material src, bool scroll)
        {
            if (src == null || map.ContainsKey(src)) return;
            var inst = new Material(src) { name = src.name + " (Animated)" };
            map[src] = inst;
            _items.Add(new Item { inst = inst, baseEmission = inst.GetColor("_EmissionColor"), scroll = scroll, phase = Random.value * 10f });
        }
        Add(lavaMaterial, true);
        if (glowMaterials != null) foreach (var m in glowMaterials) Add(m, false);
        if (map.Count == 0) return;

        foreach (var r in FindObjectsByType<Renderer>())
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
                if (mats[i] != null && map.TryGetValue(mats[i], out var inst)) { mats[i] = inst; changed = true; }
            if (changed) r.sharedMaterials = mats;
        }
    }

    void Update()
    {
        float t = Time.time;
        foreach (var it in _items)
        {
            if (it.scroll) it.inst.SetTextureOffset("_BaseMap", flow * t);
            float wave = Mathf.Sin((t + it.phase) * pulseSpeed * Mathf.PI * 2f) * 0.5f + (Mathf.PerlinNoise((t + it.phase) * 0.6f, 0.37f) - 0.5f);
            it.inst.SetColor("_EmissionColor", it.baseEmission * (1f + pulse * wave));
        }
    }

    void OnDestroy()
    {
        foreach (var it in _items) if (it.inst != null) Destroy(it.inst);
    }
}
