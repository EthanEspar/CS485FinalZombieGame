using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// House Always Wins > Fix Map Alignment
// 1. Puts all four casino models (Casino_Building, Casino_Gameplay, Casino_Destroyed, Casino_PlayerClip) back where
//    the FBX files say they go: position 0,0,0, the FBX's own rotation (-90 on X) and scale 1. All four come from
//    the same Blender file, so this lines the floors, walls, doors, debris and blockers up with each other again.
// 2. Inside them, undoes every position/rotation change made in the scene. Moves that matter were already copied
//    into the Blender file, so the FBX positions are the right ones.
// 3. Undoes stretched (uneven) scale changes, which make things look skewed. Even size-ups (like the 1.25x
//    chairs) are kept.
// Objects added in Unity (lights, FX from the builder) are not touched.
// Everything is undoable with Cmd+Z. Save the scene afterwards and re-bake the NavMesh.
public static class FixBuildingAlignment
{
    [MenuItem("House Always Wins/Fix Map Alignment")]
    public static void Fix()
    {
        var scene = SceneManager.GetActiveScene();
        int roots = 0;
        var report = new StringBuilder();
        var fixedNames = new List<string>();
        var keptScale = new List<string>();

        foreach (var sceneRoot in scene.GetRootGameObjects())
        {
            foreach (var t in sceneRoot.GetComponentsInChildren<Transform>(true))
            {
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(t.gameObject)) continue;
                string asset = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject);
                if (string.IsNullOrEmpty(asset) || !asset.Replace('\\', '/').Contains("/Art/Casino_")) continue;
                var src = PrefabUtility.GetCorrespondingObjectFromSource(t);
                if (src == null) continue;

                // 1. the model itself
                Undo.RecordObject(t, "Fix Map Alignment");
                Vector3 oldPos = t.position, oldRot = t.eulerAngles;
                t.position = src.localPosition;
                t.rotation = src.localRotation;
                t.localScale = src.localScale;
                roots++;
                report.AppendLine($"  {t.name}: {oldPos} / {oldRot}  ->  {t.position} / {t.eulerAngles}");

                // 2 + 3. everything inside it
                foreach (var c in t.GetComponentsInChildren<Transform>(true))
                {
                    if (c == t) continue;
                    var cs = PrefabUtility.GetCorrespondingObjectFromSource(c);
                    if (cs == null) continue;   // added in Unity, leave it
                    bool moved = (c.localPosition - cs.localPosition).sqrMagnitude > 1e-6f
                              || Quaternion.Angle(c.localRotation, cs.localRotation) > 0.01f;
                    Vector3 s = c.localScale;
                    bool scaled = (s - cs.localScale).sqrMagnitude > 1e-6f;
                    bool uneven = scaled && (Mathf.Abs(s.x - s.y) > 1e-3f || Mathf.Abs(s.y - s.z) > 1e-3f);
                    if (!moved && !uneven)
                    {
                        if (scaled) keptScale.Add(c.name);
                        continue;
                    }
                    var so = new SerializedObject(c);
                    if (moved)
                    {
                        Revert(so, "m_LocalPosition");
                        Revert(so, "m_LocalRotation");
                        Revert(so, "m_LocalEulerAnglesHint");
                    }
                    if (uneven) Revert(so, "m_LocalScale");
                    else if (scaled) keptScale.Add(c.name);
                    fixedNames.Add($"{t.name}/{c.name}" + (moved ? "" : " (stretch)") + (uneven && moved ? " (+stretch)" : ""));
                }
            }
        }

        if (roots == 0)
        {
            Debug.LogError("[FixMapAlignment] Couldn't find any Casino_ models in the open scene. Open the Casino scene and try again.");
            return;
        }
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log($"[FixMapAlignment] Realigned {roots} casino models.\n{report}");
        if (fixedNames.Count > 0)
            Debug.Log($"[FixMapAlignment] Put {fixedNames.Count} moved/rotated/stretched pieces back where the FBX has them:\n  " +
                      string.Join("\n  ", fixedNames));
        if (keptScale.Count > 0)
            Debug.Log($"[FixMapAlignment] Kept your size changes on {keptScale.Count} props: {string.Join(", ", keptScale)}");
        Debug.Log("[FixMapAlignment] Done. Save the scene (Cmd+S), run House Always Wins > Build Lights + Hell FX, then re-bake the NavMesh.");
    }

    static void Revert(SerializedObject so, string prop)
    {
        var p = so.FindProperty(prop);
        if (p != null && p.prefabOverride)
            PrefabUtility.RevertPropertyOverride(p, InteractionMode.UserAction);
    }
}
