using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

/* Two things for the Showroom, made when the game starts so nothing has to be changed in the map or the scene:

   1. A floor spawn in each corner of the room, on top of the ones the map already has. Zombies can now come from any
      side, so backing into a corner (or camping the stage) is no longer safe.
   2. Zombies can climb the stage. Along every edge of the stage that has floor in front of it, links are laid between
      the floor and the stage top. A zombie whose shortest way to the player is over the edge takes it and hops up (or
      down) with its climbing animation (CasinoZombie.Hopping), instead of walking round to the stairs.

   Both are found from the map's own objects (E_Showroom_Floor, E_Showroom_Stage), so they follow the map if it changes.
   ZombieDirector calls Build once, in Start. */
public static class ShowroomExtras
{
    const string FloorName = "E_Showroom_Floor", StageName = "E_Showroom_Stage";
    /// How far in from the walls a corner spawn sits, in metres.
    public static float CornerInset = 1.5f;
    public static float LinkSpacing = 2.2f, LinkWidth = 1.6f;

    /// Returns the extra floor spawns (empty if this isn't the casino map). Also lays the stage links.
    public static List<Transform> Build(Transform parent, IList<Transform> existingSpawns)
    {
        var made = new List<Transform>();
        Transform floor = null, stage = null;
        foreach (var t in Resources.FindObjectsOfTypeAll<Transform>())
        {
            if (!t.gameObject.scene.IsValid()) continue;                      // assets, not things in the scene
            if (floor == null && t.name == FloorName) floor = t;
            else if (stage == null && t.name == StageName) stage = t;
            if (floor != null && stage != null) break;
        }
        if (floor == null || !WorldBounds(floor, out var fb)) return made;
        float floorY = fb.max.y;

        // ---------------------------------------------------------------- corner spawns
        int n = 0;
        foreach (var sx in new[] { -1f, 1f })
            foreach (var sz in new[] { -1f, 1f })
            {
                var p = new Vector3(fb.center.x + sx * (fb.extents.x - CornerInset), floorY, fb.center.z + sz * (fb.extents.z - CornerInset));
                if (!NavMesh.SamplePosition(p, out var hit, 2f, NavMesh.AllAreas) || Mathf.Abs(hit.position.y - floorY) > 0.5f) continue;
                bool taken = false;
                if (existingSpawns != null)
                    foreach (var e in existingSpawns) if (e != null && (e.position - hit.position).sqrMagnitude < 2f * 2f) { taken = true; break; }
                if (taken) continue;
                var go = new GameObject("Showroom corner spawn " + (++n) + " (made at run time)");
                go.transform.SetParent(parent, false);
                go.transform.position = hit.position;
                made.Add(go.transform);
            }

        // ---------------------------------------------------------------- the stage's edges
        if (stage != null && WorldBounds(stage, out var sb) && sb.max.y - floorY > 0.3f && sb.max.y - floorY < 2.2f)
        {
            float topY = sb.max.y; int links = 0;
            // the four sides of the stage: a point on the edge, the way out from the stage, and the way along the edge
            var sides = new (Vector3 mid, Vector3 outward, Vector3 along, float half)[]
            {
                (new Vector3(sb.center.x, topY, sb.min.z), Vector3.back, Vector3.right, sb.extents.x),
                (new Vector3(sb.center.x, topY, sb.max.z), Vector3.forward, Vector3.right, sb.extents.x),
                (new Vector3(sb.min.x, topY, sb.center.z), Vector3.left, Vector3.forward, sb.extents.z),
                (new Vector3(sb.max.x, topY, sb.center.z), Vector3.right, Vector3.forward, sb.extents.z),
            };
            foreach (var s in sides)
            {
                int count = Mathf.Max(1, Mathf.FloorToInt((s.half * 2f - 1.6f) / LinkSpacing));
                for (int i = 0; i <= count; i++)
                {
                    float u = count == 0 ? 0f : Mathf.Lerp(-(s.half - 0.8f), s.half - 0.8f, i / (float)count);
                    // The box around the stage is not its real outline (stairs stick out of the front), so walk in from the
                    // box's side until there is stage top just inside and plain floor just outside: that is the ledge here.
                    // Both ends have to be walkable at the right height; where there are stairs, a wall or a curtain, no
                    // such place is found and no link is laid.
                    bool found = false; NavMeshHit th = default, bh = default;
                    for (float d = 0f; d <= 3f && !found; d += 0.15f)
                    {
                        Vector3 edge = s.mid + s.along * u - s.outward * d;
                        Vector3 top = edge - s.outward * 0.75f, bottom = edge + s.outward * 0.75f; bottom.y = floorY;
                        if (!NavMesh.SamplePosition(top, out th, 0.5f, NavMesh.AllAreas) || Mathf.Abs(th.position.y - topY) > 0.3f) continue;
                        if (!NavMesh.SamplePosition(bottom, out bh, 0.5f, NavMesh.AllAreas) || Mathf.Abs(bh.position.y - floorY) > 0.3f) continue;
                        Vector3 gap = th.position - bh.position; gap.y = 0f;
                        found = gap.magnitude < 2.2f;
                    }
                    if (!found) continue;
                    var go = new GameObject("Stage ledge link " + (++links) + " (made at run time)");
                    go.SetActive(false);
                    go.transform.SetParent(parent, false);
                    go.transform.SetPositionAndRotation((th.position + bh.position) * 0.5f, Quaternion.identity);
                    var link = go.AddComponent<NavMeshLink>();
                    link.startPoint = bh.position - go.transform.position;
                    link.endPoint = th.position - go.transform.position;
                    link.width = LinkWidth;
                    link.bidirectional = true;
                    go.SetActive(true);
                }
            }
            if (links == 0) Debug.Log("[ShowroomExtras] Found the stage but no edge with floor in front of it and NavMesh on top: zombies will keep using the stairs.");
        }
        // the theater stage too (2026-12-14): its links are laid once the stage curtain is open (TheaterStageLinks)
        var theater = new GameObject("Theater stage links (made at run time)");
        theater.transform.SetParent(parent, false);
        theater.AddComponent<TheaterStageLinks>();
        return made;
    }

    // World-space box around an object's mesh. Works on switched-off objects too (Renderer.bounds doesn't).
    static bool WorldBounds(Transform t, out Bounds b)
    {
        b = default;
        var mf = t.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return false;
        var mb = mf.sharedMesh.bounds;
        b = new Bounds(t.TransformPoint(mb.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
            b.Encapsulate(t.TransformPoint(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        return true;
    }
}
