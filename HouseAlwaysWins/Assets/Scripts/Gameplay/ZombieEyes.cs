using UnityEngine;

/// The dead dealer's eyes: two small glowing eyeballs set in the sockets, each throwing a soft beam of light forward like
/// a flashlight, brightest at the eye and fading out a short way in front of the head (shader HouseAlwaysWins/EyeBeam).
/// The beams are depth-tested, so walls, boards and the head itself hide them on their own: no line-of-sight checks.
/// Added by ZombieStandIn. Materials come from Resources (ZombieEye, ZombieEyeBeam).
public class ZombieEyes : MonoBehaviour
{
    // Eye centres in the zombie mesh's own space (exported from zombie.blend: Blender x, z, y), and which way the face looks.
    static readonly Vector3[] MeshEyes = { new Vector3(0.541f, 14.569f, -0.105f), new Vector3(0.051f, 14.569f, -0.105f) };
    static readonly Vector3 MeshForward = new Vector3(0f, 0f, -1f);
    const float EyeballDiameter = 0.10f;        // mesh units (the model is about 15.5 tall)
    [Tooltip("How far the beams reach in front of the eyes before they have faded out (metres).")]
    public static float BeamLength = 0.23f;
    [Tooltip("Half the angle of each beam's cone (degrees).")]
    public static float BeamSpread = 9f;
    [Tooltip("How much each beam turns outwards from straight ahead (degrees), and down.")]
    public static float BeamOut = 4f, BeamDown = 6f;

    static Mesh sphere, cone;
    static Material eyeBase, beamBase; static bool looked;
    static readonly System.Collections.Generic.Dictionary<CasinoZombie.Kind, Material[]> mats = new System.Collections.Generic.Dictionary<CasinoZombie.Kind, Material[]>();

    readonly Transform[] eyes = new Transform[2], beams = new Transform[2];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { looked = false; eyeBase = beamBase = null; cone = null; mats.Clear(); }

    /// Puts eyes on a freshly spawned model. Returns false if the model isn't the dealer (no skull bone) or the
    /// materials haven't been built: the caller can fall back to the painted glow.
    public static bool Attach(GameObject model, CasinoZombie.Kind kind, float strength)
    {
        if (!looked)
        {
            looked = true;
            eyeBase = Resources.Load<Material>("ZombieEye");
            beamBase = Resources.Load<Material>("ZombieEyeBeam");
            sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        }
        if (cone == null) cone = MakeCone();
        if (eyeBase == null || sphere == null) return false;
        SkinnedMeshRenderer smr = null; int bone = -1;
        foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.sharedMesh == null || !r.sharedMesh.name.StartsWith("Zombie_Model")) continue;
            for (int i = 0; i < r.bones.Length; i++) if (r.bones[i] != null && r.bones[i].name == "Neck4") { smr = r; bone = i; break; }
            if (smr != null) break;
        }
        if (smr == null) return false;
        // a model with its own proportions (ZombieProportions) says where its eyes are
        var prop = model.GetComponentInChildren<ZombieProportions>(true);
        bool own = prop != null && prop.meshEyes != null && prop.meshEyes.Length == 2;
        Vector3[] meshEyes = own ? prop.meshEyes : MeshEyes;
        float eyeballDiameter = own ? prop.eyeDiameter : EyeballDiameter;

        if (!mats.TryGetValue(kind, out var pair) || pair[0] == null)
        {
            var c = ZombieStandIn.EyeColor(kind);
            var hot = Color.Lerp(c, Color.white, 0.3f) * Mathf.Max(1f, strength * 0.6f);       // the eyeball: nearly white-hot
            var eye = new Material(eyeBase) { name = "ZombieEye (" + kind + ")" };
            eye.SetColor("_BaseColor", new Color(hot.r, hot.g, hot.b, 1f));
            Material beam = null;
            if (beamBase != null)
            {
                beam = new Material(beamBase) { name = "ZombieEyeBeam (" + kind + ")" };
                var bc = c;                                                    // the type's own colour, not washed out
                beam.SetColor("_BaseColor", new Color(bc.r, bc.g, bc.b, beamBase.GetColor("_BaseColor").a));
            }
            mats[kind] = pair = new[] { eye, beam };
        }

        var z = model.AddComponent<ZombieEyes>();
        var head = smr.bones[bone];
        var bind = smr.sharedMesh.bindposes[bone];                  // mesh space -> skull bone space
        Vector3 fwd = bind.MultiplyVector(MeshForward).normalized, up = bind.MultiplyVector(Vector3.up).normalized;
        Vector3 mid = bind.MultiplyPoint3x4((meshEyes[0] + meshEyes[1]) * 0.5f);
        float perUnit = bind.MultiplyVector(Vector3.up).magnitude;   // bone-space length of one mesh unit
        float headScale = Mathf.Max(1e-5f, head.lossyScale.x);       // world metres per bone-space unit
        for (int k = 0; k < 2; k++)
        {
            Vector3 at = bind.MultiplyPoint3x4(meshEyes[k]);
            var e = new GameObject("Eye"); e.transform.SetParent(head, false);
            e.transform.localPosition = at;
            e.transform.localScale = Vector3.one * (eyeballDiameter * perUnit);
            Setup(e, sphere, pair[0]);
            z.eyes[k] = e.transform;
            if (pair[1] == null) continue;
            Vector3 outward = (at - mid).normalized;
            Vector3 dir = Quaternion.AngleAxis(-BeamDown, Vector3.Cross(fwd, up)) * fwd;     // a little down, like a gaze
            dir = (dir + outward * Mathf.Tan(BeamOut * Mathf.Deg2Rad)).normalized;
            var b = new GameObject("EyeBeam"); b.transform.SetParent(head, false);
            b.transform.localPosition = at + fwd * (eyeballDiameter * perUnit * 0.3f);
            b.transform.localRotation = Quaternion.LookRotation(dir, up);
            float len = BeamLength / headScale, wide = len * Mathf.Tan(BeamSpread * Mathf.Deg2Rad);
            b.transform.localScale = new Vector3(wide, wide, len);
            Setup(b, cone, pair[1]);
            z.beams[k] = b.transform;
        }
        return true;
    }

    // A cone along +Z from the tip (z = 0) to a unit-radius ring at z = 1, open at both ends; uv.y runs 0 -> 1 along it.
    static Mesh MakeCone()
    {
        const int seg = 20, rings = 8;
        var v = new System.Collections.Generic.List<Vector3>(); var n = new System.Collections.Generic.List<Vector3>(); var uv = new System.Collections.Generic.List<Vector2>(); var tri = new System.Collections.Generic.List<int>();
        float slope = 1f;                                              // radius grows 1 per unit length (scaled by the transform)
        for (int r = 0; r <= rings; r++)
        {
            float t = r / (float)rings, rad = Mathf.Lerp(0.08f, 1f, t);   // a small round mouth at the eye, not a point
            for (int s = 0; s <= seg; s++)
            {
                float a = s / (float)seg * Mathf.PI * 2f; float x = Mathf.Cos(a), y = Mathf.Sin(a);
                v.Add(new Vector3(x * rad, y * rad, t)); n.Add(new Vector3(x, y, -slope * 0.15f).normalized); uv.Add(new Vector2(s / (float)seg, t));
            }
        }
        for (int r = 0; r < rings; r++) for (int s = 0; s < seg; s++)
        {
            int a = r * (seg + 1) + s, b = a + seg + 1;
            tri.Add(a); tri.Add(b); tri.Add(a + 1); tri.Add(a + 1); tri.Add(b); tri.Add(b + 1);
        }
        var m = new Mesh { name = "EyeBeamCone" };
        m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(tri, 0); m.RecalculateBounds();
        return m;
    }

    static void Setup(GameObject go, Mesh mesh, Material mat)
    {
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
        r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
        r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
    }

    /// Puts the eyes out (the zombie died).
    public void Off()
    {
        for (int k = 0; k < 2; k++)
        {
            if (eyes[k] != null) eyes[k].gameObject.SetActive(false);
            if (beams[k] != null) beams[k].gameObject.SetActive(false);
        }
        enabled = false;
    }
}
