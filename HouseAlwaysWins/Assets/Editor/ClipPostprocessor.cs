using UnityEditor;
using UnityEngine;

// Runs automatically whenever one of the Casino FBX files is imported:
// every invisible blocker (C_PlayerClip_* objects and anything ending in _Clip) loses its renderer,
// gets a MeshCollider, and goes on the PlayerClip layer (if that layer exists) so zombies and the
// NavMesh ignore it. No need to run the builder for the blockers to disappear.
public class ClipPostprocessor : AssetPostprocessor
{
    public override uint GetVersion() => 2;   // bump to force a re-import of the models

    void OnPostprocessModel(GameObject root)
    {
        if (!assetPath.Replace('\\', '/').Contains("/Art/Casino_")) return;
        int clipLayer = LayerMask.NameToLayer("PlayerClip");
        int count = 0;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            string n = t.name;
            bool isPlayerClip = n.StartsWith("C_PlayerClip");
            bool isClip = isPlayerClip || n.EndsWith("_Clip");
            if (!isClip) continue;

            var mr = t.GetComponent<MeshRenderer>();
            if (mr != null) Object.DestroyImmediate(mr, true);
            var mf = t.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && t.GetComponent<Collider>() == null)
                t.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            if (isPlayerClip && clipLayer >= 0) t.gameObject.layer = clipLayer;
            count++;
        }
        if (count > 0) Debug.Log($"[ClipPostprocessor] {assetPath}: {count} invisible blockers set up.");
    }
}
