using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// House Always Wins -> Test Full-Body Dealer / Restore Skeleton Dealer   (2026-12-12, a test David asked for)
//
// Puts the full-body dealer from dealer_anim.blend (rotting human in a torn tuxedo, the new proportions) on the three
// zombie prefabs. Its skeleton has the Skeleton Ghost rig's bones and rotations, with the joints moved to the new
// proportions, so every existing animation plays on it; ZombieProportions keeps the joints in place while they play.
// Input:  HouseAlwaysWins_Source/zombie/dealer_fullbody_unity.json and Assets/Art/ZombieTest/Textures (text
//         "export_fullbody_unity" in dealer_anim.blend writes both).
// Restore Skeleton Dealer copies back the prefabs saved in HouseAlwaysWins_Source/tools/zombie_test_backup.
//
// AI was used for this part
public static class ZombieFullBodyTest
{
    const string Folder = "Assets/Art/ZombieTest";
    const string MeshPath = Folder + "/Zombie_Model_FullBody.asset";
    static readonly string[] Prefabs = { "Assets/Prefabs/S3 (1).prefab", "Assets/Prefabs/S1 (1).prefab", "Assets/Prefabs/S2 (1).prefab" };
    static string Source => Path.GetFullPath(Path.Combine(Application.dataPath, "../../HouseAlwaysWins_Source"));

#pragma warning disable 0649
    [System.Serializable] class Part { public string name; public float smoothness; public float[] v, n, uv, ww; public int[] wb, tri; }
    [System.Serializable] class Joint { public string name; public float[] oldPos, newPos; }
    [System.Serializable] class Data { public string[] bones; public Part[] parts; public float[] eyes; public float eyeDiameter; public Joint[] joints; }
#pragma warning restore 0649

    static Vector3 V(float[] a) => new Vector3(a[0], a[1], a[2]);

    [MenuItem("House Always Wins/Test Full-Body Dealer")]
    public static void Build()
    {
        string json = Path.Combine(Source, "zombie/dealer_fullbody_unity.json");
        if (!File.Exists(json)) { Debug.LogError("[ZombieFullBodyTest] Missing " + json); return; }
        string backup = Path.Combine(Source, "tools/zombie_test_backup");
        Directory.CreateDirectory(backup);
        foreach (var p in Prefabs)            // keep the skeleton dealer's prefabs (only the first time)
        {
            string dst = Path.Combine(backup, Path.GetFileName(p));
            if (!File.Exists(dst)) File.Copy(Path.GetFullPath(p), dst);
        }
        var d = JsonUtility.FromJson<Data>(File.ReadAllText(json));

        var proto = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs[0]).GetComponentInChildren<SkinnedMeshRenderer>(true);
        var oldMesh = proto.sharedMesh;
        if (oldMesh.name.StartsWith("Zombie_Model_FullBody") || oldMesh.bindposes.Length != proto.bones.Length)
        {   // already on the full body: work from the Skeleton Ghost's own bind poses
            foreach (var a in AssetDatabase.LoadAllAssetsAtPath("Assets/Skeleton_Ghost/Meshes/Skeleton_Ghost_v2.fbx")) if (a is Mesh m && m.bindposes.Length == 54) oldMesh = m;
        }
        var index = new Dictionary<string, int>();
        for (int i = 0; i < proto.bones.Length; i++) index[proto.bones[i].name] = i;
        int nb = proto.bones.Length;
        var mOld = new Matrix4x4[nb]; var mNew = new Matrix4x4[nb]; var bindNew = new Matrix4x4[nb]; var newPos = new Vector3[nb];
        for (int i = 0; i < nb; i++) { mOld[i] = oldMesh.bindposes[i].inverse; mNew[i] = mOld[i]; newPos[i] = mOld[i].GetColumn(3); }
        float worst = 0f; int matched = 0;
        foreach (var j in d.joints)
        {
            if (!index.TryGetValue(j.name, out int i)) continue;
            worst = Mathf.Max(worst, (V(j.oldPos) - (Vector3)mOld[i].GetColumn(3)).magnitude);
            newPos[i] = V(j.newPos); mNew[i].SetColumn(3, new Vector4(newPos[i].x, newPos[i].y, newPos[i].z, 1f)); matched++;
        }
        for (int i = 0; i < nb; i++) bindNew[i] = mNew[i].inverse;

        // ---- one mesh, one submesh per part
        var verts = new List<Vector3>(); var norms = new List<Vector3>(); var uvs = new List<Vector2>(); var bw = new List<BoneWeight>(); var subs = new List<int[]>();
        foreach (var p in d.parts)
        {
            int baseV = verts.Count, n = p.v.Length / 3;
            for (int i = 0; i < n; i++)
            {
                verts.Add(new Vector3(p.v[3 * i], p.v[3 * i + 1], p.v[3 * i + 2]));
                norms.Add(new Vector3(p.n[3 * i], p.n[3 * i + 1], p.n[3 * i + 2]).normalized);
                uvs.Add(new Vector2(p.uv[2 * i], p.uv[2 * i + 1]));
                int B(int k) => index.TryGetValue(d.bones[p.wb[4 * i + k]], out int bi) ? bi : 0;
                bw.Add(new BoneWeight { boneIndex0 = B(0), weight0 = p.ww[4 * i], boneIndex1 = B(1), weight1 = p.ww[4 * i + 1],
                                        boneIndex2 = B(2), weight2 = p.ww[4 * i + 2], boneIndex3 = B(3), weight3 = p.ww[4 * i + 3] });
            }
            var t = new int[p.tri.Length]; for (int i = 0; i < t.Length; i++) t[i] = p.tri[i] + baseV; subs.Add(t);
        }
        Directory.CreateDirectory(Folder);
        var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath); bool fresh = mesh == null;
        if (fresh) mesh = new Mesh();
        mesh.Clear();
        mesh.indexFormat = verts.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
        mesh.SetVertices(verts); mesh.SetNormals(norms); mesh.SetUVs(0, uvs);
        mesh.subMeshCount = subs.Count; for (int k = 0; k < subs.Count; k++) mesh.SetTriangles(subs[k], k);
        mesh.boneWeights = bw.ToArray(); mesh.bindposes = bindNew;
        mesh.RecalculateTangents(); mesh.RecalculateBounds();
        if (fresh) AssetDatabase.CreateAsset(mesh, MeshPath);
        mesh.name = "Zombie_Model_FullBody";
        EditorUtility.SetDirty(mesh);

        var mats = new Material[d.parts.Length];
        for (int k = 0; k < d.parts.Length; k++)
        {
            var p = d.parts[k]; string texPath = $"{Folder}/Textures/DealerFB_{p.name}.png";
            var imp = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (imp != null && imp.maxTextureSize != 2048) { imp.maxTextureSize = 2048; imp.SaveAndReimport(); }
            string mp = $"{Folder}/M_ZombieFB_{p.name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(mp); var sh = Shader.Find("Universal Render Pipeline/Lit");
            if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, mp); }
            mat.shader = sh; mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(texPath)); mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Metallic", 0f); mat.SetFloat("_Smoothness", p.smoothness); mat.SetFloat("_Cull", 0f);      // two-sided: torn cloth shows its inside
            mat.enableInstancing = true; EditorUtility.SetDirty(mat); mats[k] = mat;
        }
        var eyes = new[] { new Vector3(d.eyes[0], d.eyes[1], d.eyes[2]), new Vector3(d.eyes[3], d.eyes[4], d.eyes[5]) };

        // ---- the prefabs
        float worstLocal = 0f; int done = 0;
        foreach (var path in Prefabs)
        {
            var root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var smr = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var bones = smr.bones; var at = new Dictionary<Transform, int>();
                for (int i = 0; i < bones.Length; i++) at[bones[i]] = i;
                var prop = root.GetComponent<ZombieProportions>();
                bool first = prop == null;
                // the old rest pose: from the backup values if this prefab is already converted
                var oldLocal = new Vector3[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = bones[i];
                    if (b.parent != null && at.TryGetValue(b.parent, out int pi)) oldLocal[i] = mOld[pi].inverse.MultiplyPoint3x4(mOld[i].GetColumn(3));
                    else oldLocal[i] = first ? b.localPosition : prop.hips == b ? prop.hipsOldRest : b.localPosition;
                    if (first && b.parent != null && at.ContainsKey(b.parent)) worstLocal = Mathf.Max(worstLocal, (oldLocal[i] - b.localPosition).magnitude);
                }
                var restLocal = new Vector3[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = bones[i];
                    Matrix4x4 parentNew;
                    if (b.parent != null && at.TryGetValue(b.parent, out int pi)) parentNew = mNew[pi];
                    else parentNew = mOld[i] * Matrix4x4.TRS(oldLocal[i], b.localRotation, b.localScale).inverse;
                    restLocal[i] = parentNew.inverse.MultiplyPoint3x4(newPos[i]);
                }
                if (prop == null) prop = root.AddComponent<ZombieProportions>();
                prop.bones = bones; prop.restLocal = restLocal; prop.meshEyes = eyes; prop.eyeDiameter = d.eyeDiameter;
                for (int i = 0; i < bones.Length; i++)
                    if (bones[i].name == "Main_Joint") { prop.hips = bones[i]; prop.hipsOldRest = oldLocal[i]; prop.hipsNewRest = restLocal[i]; }
                for (int i = 0; i < bones.Length; i++) bones[i].localPosition = restLocal[i];
                smr.sharedMesh = mesh; smr.sharedMaterials = mats; smr.localBounds = mesh.bounds;
                PrefabUtility.SaveAsPrefabAsset(root, path); done++;
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets();
        Debug.Log($"[ZombieFullBodyTest] Full-body dealer on {done} prefabs: {verts.Count} vertices, {subs.Count} materials, {matched} joints moved. " +
                  $"Check: old joints vs the skeleton's bind poses {worst:F4}, hierarchy vs bind poses {worstLocal:F4} (both should be near 0).");
    }

    [MenuItem("House Always Wins/Restore Skeleton Dealer")]
    public static void Restore()
    {
        string backup = Path.Combine(Source, "tools/zombie_test_backup"); int n = 0;
        foreach (var p in Prefabs)
        {
            string src = Path.Combine(backup, Path.GetFileName(p));
            if (!File.Exists(src)) { Debug.LogError("[ZombieFullBodyTest] No backup of " + p + " in " + backup); continue; }
            File.Copy(src, Path.GetFullPath(p), true); AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate); n++;
        }
        Debug.Log($"[ZombieFullBodyTest] Skeleton dealer back on {n} prefabs.");
    }
}
