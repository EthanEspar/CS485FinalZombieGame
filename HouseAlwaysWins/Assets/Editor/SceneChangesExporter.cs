using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

// House Always Wins > Export Scene Changes For Blender
// Lists what was changed in the open scene on top of the imported FBX models: objects that were deleted,
// switched off, moved, rotated or scaled. Writes HouseAlwaysWins_Source/unity_changes.json next to the
// Unity project, so Claude can make the same changes in casino_layouts.blend (and fix the player clips).
public static class SceneChangesExporter
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [MenuItem("House Always Wins/Export Scene Changes For Blender")]
    public static void Export()
    {
        var sb = new StringBuilder();
        sb.Append("{\n\"scene\": ").Append(Q(SceneManager.GetActiveScene().path)).Append(",\n\"instances\": [\n");
        bool firstInst = true;
        int removedCount = 0, movedCount = 0, offCount = 0;

        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var go = t.gameObject;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                string asset = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go);
                if (string.IsNullOrEmpty(asset) || !asset.ToLowerInvariant().EndsWith(".fbx")) continue;

                if (!firstInst) sb.Append(",\n");
                firstInst = false;
                sb.Append("{ \"asset\": ").Append(Q(asset)).Append(", \"root\": ").Append(Q(go.name));
                sb.Append(", \"rootPos\": ").Append(V(t.position)).Append(", \"rootRot\": ").Append(R(t.rotation));

                // reference objects (unchanged) so Blender <-> Unity axes can be calibrated
                sb.Append(",\n  \"reference\": [");
                bool firstRef = true; int refs = 0;
                foreach (var c in go.GetComponentsInChildren<Transform>(true))
                {
                    if (refs >= 6 || c == t || HasTransformOverride(c)) continue;
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(c);
                    if (src == null) continue;
                    if (!firstRef) sb.Append(", ");
                    firstRef = false; refs++;
                    sb.Append("{ \"name\": ").Append(Q(c.name)).Append(", \"pos\": ").Append(V(c.position)).Append(" }");
                }
                sb.Append("]");

                // deleted objects
                sb.Append(",\n  \"removed\": [");
                bool first = true;
#if UNITY_2022_2_OR_NEWER
                foreach (var r in PrefabUtility.GetRemovedGameObjects(go))
                {
                    if (r.assetGameObject == null) continue;
                    if (!first) sb.Append(", ");
                    first = false; removedCount++;
                    sb.Append(Q(r.assetGameObject.name));
                }
#endif
                sb.Append("]");

                // switched off (inactive GameObject or disabled renderer)
                sb.Append(",\n  \"disabled\": [");
                first = true;
                foreach (var c in go.GetComponentsInChildren<Transform>(true))
                {
                    var r = c.GetComponent<Renderer>();
                    bool off = !c.gameObject.activeSelf || (r != null && !r.enabled && !c.name.StartsWith("C_PlayerClip") && !c.name.EndsWith("_Clip"));
                    if (!off) continue;
                    if (!first) sb.Append(", ");
                    first = false; offCount++;
                    sb.Append(Q(c.name));
                }
                sb.Append("]");

                // moved / rotated / scaled objects
                sb.Append(",\n  \"moved\": [");
                first = true;
                foreach (var c in go.GetComponentsInChildren<Transform>(true))
                {
                    if (c == t || !HasTransformOverride(c)) continue;
                    var src = PrefabUtility.GetCorrespondingObjectFromSource(c);
                    if (src == null) continue;
                    // where the object would be without the override, in this scene
                    Matrix4x4 rootM = t.localToWorldMatrix * src.root.worldToLocalMatrix;
                    Vector3 origPos = rootM.MultiplyPoint3x4(src.position);
                    if (!first) sb.Append(",\n    ");
                    first = false; movedCount++;
                    sb.Append("{ \"name\": ").Append(Q(c.name))
                      .Append(", \"from\": ").Append(V(origPos))
                      .Append(", \"to\": ").Append(V(c.position))
                      .Append(", \"fromRot\": ").Append(R(t.rotation * Quaternion.Inverse(src.root.rotation) * src.rotation))
                      .Append(", \"toRot\": ").Append(R(c.rotation))
                      .Append(", \"fromScale\": ").Append(V(src.lossyScale))
                      .Append(", \"toScale\": ").Append(V(c.lossyScale)).Append(" }");
                }
                sb.Append("]\n}");
            }
        }
        sb.Append("\n]\n}\n");

        string outPath = Path.GetFullPath(Path.Combine(Application.dataPath, "../../HouseAlwaysWins_Source/unity_changes.json"));
        File.WriteAllText(outPath, sb.ToString());
        Debug.Log($"[SceneChangesExporter] {removedCount} deleted, {offCount} switched off, {movedCount} moved/rotated/scaled. Saved to {outPath}");
        EditorUtility.RevealInFinder(outPath);
    }

    static bool HasTransformOverride(Transform c)
    {
        var mods = PrefabUtility.GetPropertyModifications(c.gameObject);
        if (mods == null) return false;
        var src = PrefabUtility.GetCorrespondingObjectFromSource(c);
        if (src == null) return false;
        foreach (var m in mods)
        {
            if (m.target != src) continue;
            if (m.propertyPath.StartsWith("m_LocalPosition") || m.propertyPath.StartsWith("m_LocalRotation") || m.propertyPath.StartsWith("m_LocalScale"))
            {
                // ignore overrides that don't actually change anything
                if ((c.localPosition - src.localPosition).sqrMagnitude > 1e-6f) return true;
                if (Quaternion.Angle(c.localRotation, src.localRotation) > 0.01f) return true;
                if ((c.localScale - src.localScale).sqrMagnitude > 1e-6f) return true;
            }
        }
        return false;
    }

    static string Q(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
    static string F(float f) => f.ToString("0.####", Inv);
    static string V(Vector3 v) => $"[{F(v.x)}, {F(v.y)}, {F(v.z)}]";
    static string R(Quaternion q) => $"[{F(q.x)}, {F(q.y)}, {F(q.z)}, {F(q.w)}]";
}
