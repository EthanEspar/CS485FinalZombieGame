using UnityEngine;

/// The dead dealer's eyes: two small glowing eyeballs set deep in the skull's sockets, each with a soft flare in front of
/// it (a bright core, a halo, a long horizontal streak and a few thin rays). The eyeballs are real spheres on the skull
/// bone. The flares are camera-facing quads drawn over everything (shader HouseAlwaysWins/EyeFlare), so this script
/// decides when they show: each fades out as its eye turns away from the camera, and both go out when something
/// (a wall, a door, another zombie) is between the camera and the head.
/// Added by ZombieStandIn. Materials come from Resources (made by House Always Wins -> Build Zombie Model).
public class ZombieEyes : MonoBehaviour
{
    // Eye centres in the zombie mesh's own space (exported from zombie.blend: Blender x, z, y), and which way the face looks.
    static readonly Vector3[] MeshEyes = { new Vector3(0.541f, 14.569f, -0.105f), new Vector3(0.051f, 14.569f, -0.105f) };
    static readonly Vector3 MeshForward = new Vector3(0f, 0f, -1f);
    const float EyeballDiameter = 0.10f;        // mesh units (the model is about 15.5 tall)
    const float FlareSize = 2.3f;               // mesh units across, at full strength
    const float SightEvery = 4;                 // frames between line-of-sight checks (staggered per zombie)

    static Mesh sphere, quad;
    static Material eyeBase, flareBase; static bool looked;
    static readonly System.Collections.Generic.Dictionary<CasinoZombie.Kind, Material[]> mats = new System.Collections.Generic.Dictionary<CasinoZombie.Kind, Material[]>();

    Transform head; Vector3 localForward; float unit;
    readonly Vector3[] localOut = new Vector3[2];      // per eye: the direction away from the nose, in skull bone space
    readonly Transform[] eyes = new Transform[2], flares = new Transform[2];
    Transform cam, owner; bool ownerLooked; float sight = 1f, sightTarget = 1f; int stagger;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { looked = false; eyeBase = flareBase = null; mats.Clear(); }

    /// Puts eyes on a freshly spawned model. Returns false if the model isn't the dealer (no skull bone) or the
    /// materials haven't been built: the caller can fall back to the painted glow.
    public static bool Attach(GameObject model, CasinoZombie.Kind kind, float strength)
    {
        if (!looked)
        {
            looked = true;
            eyeBase = Resources.Load<Material>("ZombieEye");
            flareBase = Resources.Load<Material>("ZombieEyeFlare");
            sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        }
        if (eyeBase == null || flareBase == null || sphere == null || quad == null) return false;
        SkinnedMeshRenderer smr = null; int bone = -1;
        foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (r.sharedMesh == null || r.sharedMesh.name != "Zombie_Model") continue;
            for (int i = 0; i < r.bones.Length; i++) if (r.bones[i] != null && r.bones[i].name == "Neck4") { smr = r; bone = i; break; }
            if (smr != null) break;
        }
        if (smr == null) return false;

        if (!mats.TryGetValue(kind, out var pair) || pair[0] == null || pair[1] == null)
        {
            var c = ZombieStandIn.EyeColor(kind);
            var hot = Color.Lerp(c, Color.white, 0.3f) * Mathf.Max(1f, strength * 0.6f);       // the eyeball: nearly white-hot
            var eye = new Material(eyeBase) { name = "ZombieEye (" + kind + ")" };
            eye.SetColor("_BaseColor", new Color(hot.r, hot.g, hot.b, 1f));
            var flare = new Material(flareBase) { name = "ZombieEyeFlare (" + kind + ")" };
            var fc = c * 1.25f;
            flare.SetColor("_BaseColor", new Color(fc.r, fc.g, fc.b, 1f));
            mats[kind] = pair = new[] { eye, flare };
        }

        var z = model.AddComponent<ZombieEyes>();
        z.head = smr.bones[bone];
        var bind = smr.sharedMesh.bindposes[bone];                  // mesh space -> skull bone space
        z.localForward = bind.MultiplyVector(MeshForward).normalized;
        Vector3 mid = bind.MultiplyPoint3x4((MeshEyes[0] + MeshEyes[1]) * 0.5f);
        for (int k = 0; k < 2; k++) z.localOut[k] = (bind.MultiplyPoint3x4(MeshEyes[k]) - mid).normalized;
        float perUnit = bind.MultiplyVector(Vector3.up).magnitude;   // bone-space length of one mesh unit
        for (int k = 0; k < 2; k++)
        {
            var e = new GameObject("Eye"); e.transform.SetParent(z.head, false);
            e.transform.localPosition = bind.MultiplyPoint3x4(MeshEyes[k]);
            e.transform.localScale = Vector3.one * (EyeballDiameter * perUnit);
            Setup(e, sphere, pair[0]);
            var f = new GameObject("EyeFlare"); f.transform.SetParent(model.transform, false);
            Setup(f, quad, pair[1]);
            z.eyes[k] = e.transform; z.flares[k] = f.transform;
        }
        z.stagger = Random.Range(0, 4);
        z.unit = z.head.TransformVector(bind.MultiplyVector(Vector3.up)).magnitude;   // world metres per mesh unit
        return true;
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
            if (flares[k] != null) flares[k].gameObject.SetActive(false);
        }
        enabled = false;
    }

    void LateUpdate()
    {
        if (head == null) return;
        if (cam == null) { var c = Camera.main; if (c == null) return; cam = c.transform; }
        if (!ownerLooked) { ownerLooked = true; var cz = GetComponentInParent<CasinoZombie>(); owner = cz != null ? cz.transform : transform; }
        // line of sight to the head, every few frames: anything but this zombie's own colliders hides the flares
        if ((Time.frameCount + stagger) % (int)SightEvery == 0)
        {
            Vector3 mid = (eyes[0].position + eyes[1].position) * 0.5f;
            sightTarget = Physics.Linecast(cam.position, mid, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore)
                          && !hit.transform.IsChildOf(owner) ? 0f : 1f;
        }
        sight = Mathf.MoveTowards(sight, sightTarget, Time.unscaledDeltaTime * 10f);
        Vector3 fwd = head.TransformDirection(localForward);
        for (int k = 0; k < 2; k++)
        {
            Vector3 p = eyes[k].position, to = cam.position - p; float dist = to.magnitude;
            if (dist < 0.001f) continue;
            to /= dist;
            // Each eye looks a little outwards, so from the side the far eye (hidden behind the nose) loses its flare first.
            // Full strength face-on, gone well before the head is side-on; a little bigger far away so it still reads.
            Vector3 look = (fwd + head.TransformDirection(localOut[k]) * 0.45f).normalized;
            float facing = Mathf.Clamp01((Vector3.Dot(look, to) - 0.30f) / 0.45f); facing = facing * facing * (3f - 2f * facing);
            float size = FlareSize * unit * facing * sight * Mathf.Lerp(1f, 1.8f, Mathf.Clamp01((dist - 3f) / 20f));
            var f = flares[k];
            if (size < 0.002f) { if (f.gameObject.activeSelf) f.gameObject.SetActive(false); continue; }
            if (!f.gameObject.activeSelf) f.gameObject.SetActive(true);
            f.position = p;
            f.rotation = cam.rotation;
            Vector3 ls = f.parent != null ? f.parent.lossyScale : Vector3.one;
            f.localScale = new Vector3(size / Mathf.Max(1e-4f, ls.x), size / Mathf.Max(1e-4f, ls.y), size / Mathf.Max(1e-4f, ls.z));
        }
    }
}
