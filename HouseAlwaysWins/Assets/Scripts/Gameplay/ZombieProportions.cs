using UnityEngine;

/* Keeps a zombie model's own proportions while it plays animations made for the original Skeleton Ghost rig.
   The animations set every bone's position as well as its rotation, and those positions belong to the original
   skeleton. This puts each bone back at its place on this model after the Animator has run, and moves the hips by
   the animation's offset from the original rest pose, so every rotation, step and crouch plays on the new body.
   Set up by House Always Wins > Test Full-Body Dealer. Also tells ZombieEyes where this model's eyes are.

   AI was used for this part
*/
[DefaultExecutionOrder(-50)]
public class ZombieProportions : MonoBehaviour
{
    public Transform[] bones;
    [Tooltip("Each bone's position on this model at rest, in its parent's space.")]
    public Vector3[] restLocal;
    public Transform hips;
    public Vector3 hipsOldRest, hipsNewRest;
    [Tooltip("Eye centres in the mesh's own space, for ZombieEyes.")]
    public Vector3[] meshEyes;
    public float eyeDiameter = 0.17f;

    Vector3 lastHips; bool wrote;

    void LateUpdate()
    {
        if (bones == null || restLocal == null) return;
        for (int i = 0; i < bones.Length && i < restLocal.Length; i++)
            if (bones[i] != null && bones[i] != hips) bones[i].localPosition = restLocal[i];
        if (hips == null) return;
        Vector3 cur = hips.localPosition;
        if (wrote && (cur - lastHips).sqrMagnitude < 1e-12f) return;      // the Animator didn't move the hips this frame
        lastHips = hipsNewRest + (cur - hipsOldRest);
        hips.localPosition = lastHips; wrote = true;
    }
}
