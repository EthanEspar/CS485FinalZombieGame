using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

/* House Always Wins (2026-12-14): zombies can jump on and off the theater stage.
   Along the stage's front edge (the proscenium opening), links are laid between the auditorium floor and the stage top,
   like the Showroom's stage (ShowroomExtras). A zombie whose shortest way to the player is over the edge takes it and
   hops up or down with its climbing animation (CasinoZombie.Hopping) instead of going round through the side doors.

   The stage is behind the curtain until the slot machine is rebuilt (StageCurtain), and the curtain cuts the NavMesh
   while it is closed, so the links are only laid once the curtain is open (a moment after, when the cut is gone):
   nothing can hop through a closed curtain. If there is no curtain, they are laid at the start.
   The auditorium floor slopes, so the floor height is found at every link. ShowroomExtras.Build adds this. */
public class TheaterStageLinks : MonoBehaviour
{
    const string StageName = "E_Theater_Stage";
    public float spacing = 1.6f, width = 1.4f;
    [Tooltip("Lowest and highest step from the floor to the stage top that a zombie hops, in metres.")]
    public float minRise = 0.5f, maxRise = 2.2f;

    StageCurtain curtain; Transform stage; float openSince = -1f; bool built;
    public int LinkCount { get; private set; }
    readonly List<GameObject> links = new List<GameObject>();

    void Start()
    {
        foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
            if (t.gameObject.scene.IsValid() && t.name == StageName) { stage = t; break; }
        curtain = FindAnyObjectByType<StageCurtain>();
        if (stage == null) enabled = false;
    }

    void Update()
    {
        if (built) { enabled = false; return; }
        if (curtain != null && !curtain.IsOpen) { openSince = -1f; return; }
        if (openSince < 0f) openSince = Time.time;
        if (curtain != null && Time.time - openSince < 1.0f) return;      // let the NavMesh cut under the curtain go first
        Build(); built = true; enabled = false;
    }

    void Build()
    {
        var mf = stage.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return;
        var b = mf.sharedMesh.bounds; var wb = new Bounds(stage.TransformPoint(b.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
            wb.Encapsulate(stage.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        float topY = wb.max.y;
        int mask = ~0;
        foreach (var n in new[] { "PlayerClip", "Interact", "Projectile", "Ignore Raycast", "Player" }) { int l = LayerMask.NameToLayer(n); if (l >= 0) mask &= ~(1 << l); }
        // the front of the stage faces the auditorium: the side of the box nearest the auditorium floor (+z in this map)
        Vector3 outward = Vector3.forward, along = Vector3.right;
        float half = wb.extents.x - 0.6f;
        int count = Mathf.Max(1, Mathf.FloorToInt(half * 2f / spacing));
        for (int i = 0; i <= count; i++)
        {
            float x = wb.center.x + Mathf.Lerp(-half, half, i / (float)count);
            // walk out from deep on the stage towards the front until the stage top ends: that is the ledge here
            bool found = false; NavMeshHit th = default, bh = default;
            for (float z = wb.max.z - 4f; z <= wb.max.z + 0.5f && !found; z += 0.1f)
            {
                Vector3 edge = new Vector3(x, topY, z);
                Vector3 top = edge - outward * 0.7f;
                if (!NavMesh.SamplePosition(top, out th, 0.35f, NavMesh.AllAreas) || Mathf.Abs(th.position.y - topY) > 0.25f) continue;
                Vector3 front = edge + outward * 0.8f;
                if (!Physics.Raycast(new Vector3(front.x, topY + 0.5f, front.z), Vector3.down, out var floorHit, maxRise + 1f, mask, QueryTriggerInteraction.Ignore)) continue;
                float rise = topY - floorHit.point.y;
                if (rise < minRise || rise > maxRise) continue;
                if (!NavMesh.SamplePosition(floorHit.point, out bh, 0.35f, NavMesh.AllAreas) || Mathf.Abs(bh.position.y - floorHit.point.y) > 0.25f) continue;
                Vector3 gap = th.position - bh.position; gap.y = 0f;
                found = gap.magnitude < 2.2f;
            }
            if (!found) continue;
            var go = new GameObject("Theater stage ledge link " + (links.Count + 1) + " (made at run time)");
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            go.transform.SetPositionAndRotation((th.position + bh.position) * 0.5f, Quaternion.identity);
            var link = go.AddComponent<NavMeshLink>();
            link.startPoint = bh.position - go.transform.position;
            link.endPoint = th.position - go.transform.position;
            link.width = width;
            link.bidirectional = true;
            go.SetActive(true);
            links.Add(go);
        }
        LinkCount = links.Count;
        Debug.Log(LinkCount > 0 ? $"[TheaterStageLinks] {LinkCount} links along the theater stage's front: zombies can jump on and off it."
                                : "[TheaterStageLinks] Found the stage but no front edge with floor below it: zombies keep using the side doors.");
    }
}
