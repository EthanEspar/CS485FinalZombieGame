using UnityEngine;

// Makes a light flicker. Added automatically by "House Always Wins > Build Lights + Hell FX".
//   Fire   - the constant restless wobble of flames and lava.
//   Faulty - a failing fixture: steady most of the time, then every so often a short stutter or a brief dropout.
// If glowRenderers is filled in (the fixture's own lit panel, a neon sign, a slot screen), their glow dims with the light.
// It also works without a Light, to flicker just the glow of a sign or a screen.
public class FlickerLight : MonoBehaviour
{
    public enum Mode { Fire, Faulty }
    public Mode mode = Mode.Fire;
    public float baseIntensity = 2.5f;
    [Range(0f, 1f)] public float amount = 0.35f;
    public float speed = 6f;

    [Header("Faulty")]
    [Tooltip("Seconds of steady light between stutters (random between the two).")]
    public Vector2 calmSeconds = new Vector2(5f, 16f);
    [Tooltip("How long one stutter lasts.")]
    public Vector2 stutterSeconds = new Vector2(0.25f, 1.1f);
    [Tooltip("Chance that a stutter ends with the light going out for a moment.")]
    [Range(0f, 1f)] public float dropoutChance = 0.25f;

    public Renderer[] glowRenderers;
    [Tooltip("Copy another FlickerLight instead of flickering on its own (a fixture's bounce light follows its main light).")]
    public FlickerLight follow;

    /// The current brightness factor, 0..1 and a little over.
    public float Current { get; private set; } = 1f;

    Light _light;
    float _seed, _nextEvent, _eventEnd, _dropEnd;
    MaterialPropertyBlock _block;
    Color[][] _baseGlow;
    float _last = -1f;
    static readonly int Emission = Shader.PropertyToID("_EmissionColor");

    void Awake()
    {
        _light = GetComponent<Light>();
        _seed = Random.value * 100f;
        _nextEvent = Time.time + Random.Range(1f, calmSeconds.y);
        if (glowRenderers == null || glowRenderers.Length == 0) return;
        _block = new MaterialPropertyBlock();
        _baseGlow = new Color[glowRenderers.Length][];
        for (int i = 0; i < glowRenderers.Length; i++)
        {
            if (glowRenderers[i] == null) continue;
            var mats = glowRenderers[i].sharedMaterials;
            _baseGlow[i] = new Color[mats.Length];
            for (int m = 0; m < mats.Length; m++)
                _baseGlow[i][m] = mats[m] != null && mats[m].HasProperty(Emission) && mats[m].IsKeywordEnabled("_EMISSION")
                    ? mats[m].GetColor(Emission) : Color.clear;
        }
    }

    void Update()
    {
        float k = follow != null ? follow.Current : (mode == Mode.Fire ? Fire() : Faulty());
        Current = k;
        if (_light != null) _light.intensity = baseIntensity * k;
        if (_baseGlow == null || Mathf.Abs(k - _last) < 0.01f) return;
        _last = k;
        for (int i = 0; i < glowRenderers.Length; i++)
        {
            if (glowRenderers[i] == null || _baseGlow[i] == null) continue;
            for (int m = 0; m < _baseGlow[i].Length; m++)
            {
                if (_baseGlow[i][m].maxColorComponent <= 0f) continue;
                glowRenderers[i].GetPropertyBlock(_block, m);
                _block.SetColor(Emission, _baseGlow[i][m] * k);
                glowRenderers[i].SetPropertyBlock(_block, m);
            }
        }
    }

    float Fire()
    {
        float n = Mathf.PerlinNoise(_seed, Time.time * speed);
        return 1f - amount + amount * 2f * n;
    }

    float Faulty()
    {
        float t = Time.time;
        if (t < _dropEnd) return 0.03f;                                    // out for a moment
        if (t >= _nextEvent && t >= _eventEnd)
        {
            _eventEnd = t + Random.Range(stutterSeconds.x, stutterSeconds.y);
            _nextEvent = _eventEnd + Random.Range(calmSeconds.x, calmSeconds.y);
            if (Random.value < dropoutChance) { _dropEnd = _eventEnd + Random.Range(0.4f, 1.6f); _nextEvent += _dropEnd - _eventEnd; }
        }
        if (t < _eventEnd)
        {
            // a quick, uneven stutter between dim and full
            float n = Mathf.PerlinNoise(_seed, t * 22f);
            return n > 0.55f ? 1f : Mathf.Lerp(0.08f, 0.6f, n * 1.8f);
        }
        return 1f - 0.03f * Mathf.PerlinNoise(_seed, t * 1.5f);            // a barely visible hum the rest of the time
    }
}
