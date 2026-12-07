using System.IO;
using UnityEditor;
using UnityEngine;

// House Always Wins -> Build Zombie Model
//
// Puts the dead dealer (built in Blender: HouseAlwaysWins_Source/zombie.blend; a real-proportioned skeleton with torn
// patches of dried flesh, in a ripped tuxedo: jacket, dress shirt, pinstripe waistcoat, bow tie and trousers; the skull and
// the flesh come from a MakeHuman body, CC0) on the three zombie prefabs. The mesh is skinned to the SAME 54 bones and bind poses as the original Skeleton_Ghost body, so
// every animation clip (walk, run, attacks, hits, death, tearing boards, climbing) and all the gameplay code keep working.
//
// Input:  HouseAlwaysWins_Source/zombie/zombie_mesh_unity.json (exported from zombie.blend, already in this mesh space)
//         Assets/Art/Zombie/Textures/Dealer_<Bone|Shirt|Vest|Pants|Jacket|Flesh>_<BaseColor|Normal|MetallicSmoothness>.png
// Output: Assets/Art/Zombie/Zombie_Model.asset, Assets/Art/Zombie/M_Zombie_*.mat, and the prefabs S1/S2/S3 updated.
// The JSON is only needed to rebuild the mesh; the generated assets are what the game uses.
public static class ZombieModelBuilder
{
    const string Folder = "Assets/Art/Zombie";
    const string MeshPath = Folder + "/Zombie_Model.asset";
    const string OldMeshFbx = "Assets/Skeleton_Ghost/Meshes/Skeleton_Ghost_v2.fbx";

#pragma warning disable 0649   // filled by JsonUtility
    [System.Serializable]
    class Data
    {
        public string[] bones;
        public float[] v, n, uv, ww;
        public int[] wb, tri0, tri1, tri2, tri3, tri4, tri5;
    }
#pragma warning restore 0649

    // All three types wear the same black tuxedo: the eye colour (ZombieStandIn.EyeColor) is what tells them apart.
    // The waistcoat and bow tie texture is a neutral grey pinstripe, so Vest is the one colour to change if the types
    // should differ again.
    static readonly Color Vest = new Color(0.11f, 0.11f, 0.12f);
    static readonly (string prefab, string tag, Color vest)[] Looks =
    {
        ("Assets/Prefabs/S3 (1).prefab", "Walker",   Vest),
        ("Assets/Prefabs/S1 (1).prefab", "Sprinter", Vest),
        ("Assets/Prefabs/S2 (1).prefab", "Thrower",  Vest),
    };
    static readonly string[] Parts = { "Bone", "Shirt", "Vest", "Pants", "Jacket", "Flesh" };

    [MenuItem("House Always Wins/Build Zombie Model")]
    public static void Build()
    {
        string json = Path.GetFullPath(Path.Combine(Application.dataPath, "../../HouseAlwaysWins_Source/zombie/zombie_mesh_unity.json"));
        Mesh mesh;
        if (File.Exists(json)) mesh = BuildMesh(JsonUtility.FromJson<Data>(File.ReadAllText(json)));
        else mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (mesh == null) { Debug.LogError("[ZombieModelBuilder] No zombie mesh: " + json + " is missing and " + MeshPath + " was never built."); return; }

        var tex = new System.Collections.Generic.Dictionary<string, Texture2D>();
        foreach (var part in Parts)
            foreach (var kind in new[] { "BaseColor", "Normal", "MetallicSmoothness" })
                tex[part + kind] = ImportTexture($"{Folder}/Textures/Dealer_{part}_{kind}.png", kind);

        BuildEyeMaterials();

        int done = 0;
        foreach (var look in Looks)
        {
            var mats = new Material[Parts.Length];
            for (int k = 0; k < Parts.Length; k++)
                mats[k] = MakeMaterial($"M_Zombie_{Parts[k]}_{look.tag}", tex[Parts[k] + "BaseColor"], tex[Parts[k] + "Normal"], tex[Parts[k] + "MetallicSmoothness"],
                                       Parts[k] == "Vest" ? look.vest : Color.white, Parts[k] == "Bone" ? 0.8f : 0.6f);
            var root = PrefabUtility.LoadPrefabContents(look.prefab);
            try
            {
                var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (smr == null) { Debug.LogError("[ZombieModelBuilder] No SkinnedMeshRenderer in " + look.prefab); continue; }
                smr.sharedMesh = mesh;
                smr.sharedMaterials = mats;
                smr.localBounds = mesh.bounds;
                smr.updateWhenOffscreen = false;
                smr.skinnedMotionVectors = true;
                // the cartoon skull on the neck bone would sit over the new head: switch it off (kept, so it can come back)
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (t.name == "Head_01") t.gameObject.SetActive(false);
                // the walker prefab's mesh holder was squashed flat; with the new body it must be normal size
                if (smr.transform.parent != null && smr.transform.parent.localScale != Vector3.one) smr.transform.parent.localScale = Vector3.one;
                PrefabUtility.SaveAsPrefabAsset(root, look.prefab);
                done++;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        // the first version (a rotting human) left textures and materials behind: remove them
        foreach (var guid in AssetDatabase.FindAssets("", new[] { Folder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid), file = Path.GetFileName(path);
            if (file.StartsWith("Zombie_Skin_") || file.StartsWith("Zombie_Shirt_") || file.StartsWith("Zombie_Pants_") || file.StartsWith("M_Zombie_Skin_")
                || (file.StartsWith("M_Zombie_") && System.Array.TrueForAll(Looks, l => !file.EndsWith("_" + l.tag + ".mat"))))
                AssetDatabase.DeleteAsset(path);
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[ZombieModelBuilder] Zombie model ({mesh.vertexCount} vertices, {mesh.subMeshCount} materials) on {done} prefabs.");
    }

    static Mesh BuildMesh(Data d)
    {
        var old = FindOldMesh();
        if (old == null) { Debug.LogError("[ZombieModelBuilder] Original body mesh not found in " + OldMeshFbx); return null; }
        var proto = AssetDatabase.LoadAssetAtPath<GameObject>(Looks[0].prefab).GetComponentInChildren<SkinnedMeshRenderer>(true);
        for (int i = 0; i < d.bones.Length; i++)
            if (i >= proto.bones.Length || proto.bones[i].name != d.bones[i])
            { Debug.LogError($"[ZombieModelBuilder] Bone {i} is {d.bones[i]} in the export but {(i < proto.bones.Length ? proto.bones[i].name : "missing")} on the prefab."); return null; }

        int n = d.v.Length / 3;
        var verts = new Vector3[n]; var norms = new Vector3[n]; var uvs = new Vector2[n]; var bw = new BoneWeight[n];
        for (int i = 0; i < n; i++)
        {
            verts[i] = new Vector3(d.v[3 * i], d.v[3 * i + 1], d.v[3 * i + 2]);
            norms[i] = new Vector3(d.n[3 * i], d.n[3 * i + 1], d.n[3 * i + 2]).normalized;
            uvs[i] = new Vector2(d.uv[2 * i], d.uv[2 * i + 1]);
            bw[i] = new BoneWeight
            {
                boneIndex0 = d.wb[4 * i], weight0 = d.ww[4 * i],
                boneIndex1 = d.wb[4 * i + 1], weight1 = d.ww[4 * i + 1],
                boneIndex2 = d.wb[4 * i + 2], weight2 = d.ww[4 * i + 2],
                boneIndex3 = d.wb[4 * i + 3], weight3 = d.ww[4 * i + 3],
            };
        }
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        bool fresh = mesh == null;
        if (fresh) mesh = new Mesh();
        mesh.Clear();
        mesh.name = "Zombie_Model";
        mesh.indexFormat = n > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.vertices = verts; mesh.normals = norms; mesh.uv = uvs;
        var tris = new[] { d.tri0, d.tri1, d.tri2, d.tri3, d.tri4, d.tri5 };
        if (tris[4] == null || tris[5] == null) { Debug.LogError("[ZombieModelBuilder] The export has no jacket or flesh part: re-export from zombie.blend (dealer_bake_export)."); return null; }
        mesh.subMeshCount = tris.Length;
        for (int k = 0; k < tris.Length; k++) mesh.SetTriangles(tris[k], k);
        mesh.boneWeights = bw;
        mesh.bindposes = old.bindposes;              // the original skeleton's bind poses: same bones, same rest pose
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        if (fresh) { Directory.CreateDirectory(Folder); AssetDatabase.CreateAsset(mesh, MeshPath); }
        EditorUtility.SetDirty(mesh);
        return mesh;
    }

    // The eyeball and its flare (ZombieEyes loads these from Resources and tints a copy per zombie type).
    static void BuildEyeMaterials()
    {
        Directory.CreateDirectory("Assets/Resources");
        const string eyePath = "Assets/Resources/ZombieEye.mat", flarePath = "Assets/Resources/ZombieEyeFlare.mat", flareTex = "Assets/Resources/ZombieEyeFlare.png";
        var eye = AssetDatabase.LoadAssetAtPath<Material>(eyePath);
        if (eye == null) { eye = new Material(Shader.Find("Universal Render Pipeline/Unlit")); AssetDatabase.CreateAsset(eye, eyePath); }
        eye.shader = Shader.Find("Universal Render Pipeline/Unlit");
        eye.SetColor("_BaseColor", Color.white);
        eye.enableInstancing = true;
        EditorUtility.SetDirty(eye);

        var imp = AssetImporter.GetAtPath(flareTex) as TextureImporter;
        if (imp == null) { Debug.LogWarning("[ZombieModelBuilder] " + flareTex + " is missing: the eyes will have no flare."); return; }
        if (!imp.alphaIsTransparency || imp.wrapMode != TextureWrapMode.Clamp || imp.maxTextureSize != 256)
        { imp.alphaIsTransparency = true; imp.wrapMode = TextureWrapMode.Clamp; imp.maxTextureSize = 256; imp.mipmapEnabled = true; imp.SaveAndReimport(); }
        var shader = Shader.Find("HouseAlwaysWins/EyeFlare");        // Assets/Shaders/EyeFlare.shader: additive, no depth test
        if (shader == null) { Debug.LogWarning("[ZombieModelBuilder] Shader HouseAlwaysWins/EyeFlare is missing: the eyes will have no flare."); return; }
        var flare = AssetDatabase.LoadAssetAtPath<Material>(flarePath);
        if (flare == null) { flare = new Material(shader); AssetDatabase.CreateAsset(flare, flarePath); }
        flare.shader = shader;
        flare.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(flareTex));
        flare.SetColor("_BaseColor", Color.white);
        flare.renderQueue = -1;
        EditorUtility.SetDirty(flare);
    }

    static Mesh FindOldMesh()
    {
        foreach (var a in AssetDatabase.LoadAllAssetsAtPath(OldMeshFbx))
            if (a is Mesh m && m.bindposes.Length == 54) return m;
        return null;
    }

    static Texture2D ImportTexture(string path, string kind)
    {
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return null;
        bool dirty = false;
        if (kind == "Normal" && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
        if (kind == "MetallicSmoothness" && imp.sRGBTexture) { imp.sRGBTexture = false; dirty = true; }
        if (kind == "MetallicSmoothness" && imp.alphaSource != TextureImporterAlphaSource.FromInput) { imp.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
        if (imp.maxTextureSize != 2048) { imp.maxTextureSize = 2048; dirty = true; }
        if (dirty) imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material MakeMaterial(string name, Texture2D baseMap, Texture2D normal, Texture2D ms, Color tint, float smoothness)
    {
        string path = Folder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = shader;
        mat.SetTexture("_BaseMap", baseMap); mat.SetColor("_BaseColor", tint);
        if (normal != null) { mat.SetTexture("_BumpMap", normal); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP"); }
        if (ms != null) { mat.SetTexture("_MetallicGlossMap", ms); mat.EnableKeyword("_METALLICSPECGLOSSMAP"); }
        mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetFloat("_SmoothnessTextureChannel", 0f);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
