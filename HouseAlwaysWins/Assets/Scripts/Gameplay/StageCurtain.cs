using UnityEngine;
using UnityEngine.AI;

/* The theater's stage curtain.
   It hangs closed across the whole stage opening, and is solid, until the slot machine is rebuilt. Until then the stage
   (reached from the Prop Room stairs or the Dressing Room) can't be used as a back way into the auditorium, the
   Theater Entrance and the elevator, and zombies on the far side of it can't reach the player, so the ZombieDirector
   doesn't use the barriers over there. The barriers behind the curtain (Stage Left, Stage Right) are sealed off as well,
   so nothing comes out of them even if the player gets onto the stage through a side door first.
   When the machine is rebuilt both halves draw back to the sides and those barriers wake up.

   Set up by House Always Wins > Set Up Zombies, Barriers, Doors And Quest (objects G_StageCurtain_L / _R / _Clip).

   AI was used for this part
*/
public class StageCurtain : MonoBehaviour
{
    [Tooltip("The two halves of the closed curtain.")]
    public Transform left, right;
    [Tooltip("What stops the player and thrown cards while the curtain is closed.")]
    public Collider[] blockers;
    [Tooltip("Cuts the NavMesh while the curtain is closed, so zombies don't try to walk through it.")]
    public NavMeshObstacle obstacle;
    [Tooltip("The barriers behind the curtain. No zombie comes out of them until the curtain opens.")]
    public ZombieBarrier[] behind;
    [Tooltip("Opens when this quest is finished. Found by itself if left empty.")]
    public SlotMachineQuest quest;
    [Tooltip("Seconds the curtain takes to draw back.")]
    public float openSeconds = 3.5f;
    [Tooltip("How wide each half is once gathered at the side, as a share of its closed width.")]
    [Range(0.05f, 0.5f)] public float gathered = 0.13f;
    public AudioClip openSound;

    public bool IsOpen { get; private set; }

    Transform _pivotL, _pivotR;
    Vector3 _scaleL, _scaleR;
    float _t = -1f;

    void Start()
    {
        if (quest == null) quest = FindAnyObjectByType<SlotMachineQuest>();
        // every collider on the blockers, not just the ones set up: the importer gives *_Clip meshes a MeshCollider of their own
        var all = new System.Collections.Generic.List<Collider>();
        if (blockers != null) foreach (var c in blockers) if (c != null) foreach (var cc in c.GetComponents<Collider>()) if (!all.Contains(cc)) all.Add(cc);
        foreach (var half in new[] { left, right }) if (half != null) foreach (var cc in half.GetComponentsInChildren<Collider>()) if (!all.Contains(cc)) all.Add(cc);
        blockers = all.ToArray();
        Seal(!IsOpen);
        _pivotL = Pivot(left); _pivotR = Pivot(right);
        if (_pivotL != null) _scaleL = _pivotL.localScale;
        if (_pivotR != null) _scaleR = _pivotR.localScale;
    }

    // A point on the half's outer edge (the end away from the middle of the stage): the half gathers toward it.
    Transform Pivot(Transform half)
    {
        if (half == null) return null;
        var r = half.GetComponent<Renderer>();
        if (r == null) return null;
        var b = r.bounds;
        float mid = transform.position.x;
        float outer = Mathf.Abs(b.min.x - mid) > Mathf.Abs(b.max.x - mid) ? b.min.x : b.max.x;
        var p = new GameObject(half.name + "_Pivot").transform;
        p.position = new Vector3(outer, b.center.y, b.center.z);
        p.SetParent(half.parent, true);
        half.SetParent(p, true);
        return p;
    }

    void Seal(bool on) { if (behind != null) foreach (var b in behind) if (b != null) b.sealedOff = on; }

    void Update()
    {
        if (!IsOpen && quest != null && quest.IsBuilt) Open();
        if (_t < 0f || _t >= 1f) return;
        _t = Mathf.Min(1f, _t + Time.deltaTime / Mathf.Max(0.1f, openSeconds));
        float s = Mathf.Lerp(1f, gathered, Mathf.SmoothStep(0f, 1f, _t));
        if (_pivotL != null) _pivotL.localScale = new Vector3(_scaleL.x * s, _scaleL.y, _scaleL.z);
        if (_pivotR != null) _pivotR.localScale = new Vector3(_scaleR.x * s, _scaleR.y, _scaleR.z);
    }

    /// Draws the curtain back and lets the player, cards and zombies through.
    public void Open()
    {
        if (IsOpen) return;
        IsOpen = true; _t = 0f;
        if (blockers != null) foreach (var c in blockers) if (c != null) c.enabled = false;
        if (obstacle != null) obstacle.enabled = false;
        Seal(false);
        if (openSound != null) AudioSource.PlayClipAtPoint(openSound, transform.position, 0.9f);
    }
}
