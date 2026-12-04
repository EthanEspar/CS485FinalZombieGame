using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/* Builds the two zombie animations the Skeleton Ghost pack doesn't have, and wires them into its Animator:
     Zombie_Tear   (1.0 s)  reach for a barrier board, grip it, wrench it off
     Zombie_Climb  (1.3 s)  haul up, tuck over the broken door, land in a crouch, stand
   Menu: House Always Wins > Build Zombie Animations. It also runs by itself once if the clips are missing.

   How: the poses below were worked out on the same skeleton in Blender (HouseAlwaysWins_Source/zombie_skeleton.blend).
   Each pose is a list of turns: "turn this bone from pointing along A toward B by N degrees", where A and B are the
   character's own right / up / forward. This script puts a copy of the zombie prefab into each pose, reads every
   bone's rotation, and writes the clips. Nothing here depends on how the model's bones happen to be oriented.
   To change an animation: edit the numbers, run the menu again. */
public static class ZombieAnimationBuilder
{
    const string ClipFolder = "Assets/Art/ZombieAnims";
    const string ControllerPath = "Assets/Skeleton_Ghost/Animations/Skeleton_Animator.controller";
    static readonly string[] PrefabPaths = { "Assets/Prefabs/S1 (1).prefab", "Assets/Skeleton_Ghost/Prefabs/S1.prefab" };
    public const float TearSeconds = 1f, ClimbSeconds = 1.3f;

    struct Op { public string bone; public int from, to; public float deg; }
    struct Key { public float t; public Vector3 hip; public Op[] ops; }
    static Op O(string bone, int from, int to, float deg) => new Op { bone = bone, from = from, to = to, deg = deg };
    // t: 0..1 through the clip.  hip: the hips' shift (right, up, forward) in hip-heights.  axes: 0 right, 1 up, 2 forward, 3 left, 4 down, 5 back
    static Key K(float t, float hr, float hu, float hf, params Op[] ops) => new Key { t = t, hip = new Vector3(hr, hu, hf), ops = ops };

    // stance at the boards - reach - grip - wrench back - recoil - stance.  The board comes off at 0.45.
    static readonly Key[] Tear =
    {
        K(0.0f, 0f, -0.0134f, 0f, O("Stomach",1,2,3.33f), O("Upper_Stomach",1,2,3.33f), O("Chest",1,2,3.33f), O("Neck1",2,1,2f), O("R_Upper_Arm",0,1,-45f), O("R_Upper_Arm",0,2,70f), O("R_Forearm",4,2,35f), O("L_Upper_Arm",3,1,-50f), O("L_Upper_Arm",3,2,70f), O("L_Forearm",4,2,30f), O("REAL_R_Leg3",4,2,8f), O("REAL_R_Leg2",2,4,10f), O("REAL_R_Ankie",4,2,2f), O("Real_Left_Leg3",4,2,-6f), O("Real_Left_Leg2",2,4,6f), O("Real_L_ANkie",4,2,12f)),
        K(0.3f, 0f, -0.027f, 0.05f, O("Stomach",1,2,8.67f), O("Upper_Stomach",1,2,8.67f), O("Chest",1,2,8.67f), O("Neck1",2,1,8f), O("R_Upper_Arm",0,1,12f), O("R_Upper_Arm",0,2,88f), O("R_Forearm",2,1,8f), O("L_Upper_Arm",3,1,4f), O("L_Upper_Arm",3,2,84f), O("L_Forearm",2,1,12f), O("REAL_R_Leg3",4,2,14f), O("REAL_R_Leg2",2,4,16f), O("REAL_R_Ankie",4,2,2f), O("Real_Left_Leg3",4,2,-12f), O("Real_Left_Leg2",2,4,8f), O("Real_L_ANkie",4,2,20f)),
        K(0.42f, 0f, -0.0326f, 0.06f, O("Stomach",1,2,10.0f), O("Upper_Stomach",1,2,10.0f), O("Chest",1,2,10.0f), O("Neck1",2,1,10f), O("R_Upper_Arm",0,1,14f), O("R_Upper_Arm",0,2,90f), O("R_Forearm",2,1,5f), O("L_Upper_Arm",3,1,6f), O("L_Upper_Arm",3,2,86f), O("L_Forearm",2,1,8f), O("REAL_R_Leg3",4,2,16f), O("REAL_R_Leg2",2,4,18f), O("REAL_R_Ankie",4,2,2f), O("Real_Left_Leg3",4,2,-14f), O("Real_Left_Leg2",2,4,8f), O("Real_L_ANkie",4,2,22f)),
        K(0.6f, 0f, -0.05f, -0.1f, O("Stomach",1,2,-4.67f), O("Upper_Stomach",1,2,-4.67f), O("Chest",1,2,-4.67f), O("Chest",2,0,14f), O("Neck1",2,1,-6f), O("R_Upper_Arm",0,1,-18f), O("R_Upper_Arm",0,2,62f), O("R_Forearm",2,1,95f), O("L_Upper_Arm",3,1,-22f), O("L_Upper_Arm",3,2,70f), O("L_Forearm",2,1,80f), O("REAL_R_Leg3",4,2,4f), O("REAL_R_Leg2",2,4,22f), O("REAL_R_Ankie",4,2,18f), O("Real_Left_Leg3",4,2,-20f), O("Real_Left_Leg2",2,4,24f), O("Real_L_ANkie",4,2,44f)),
        K(0.8f, 0f, -0.0213f, -0.04f, O("Stomach",1,2,-1.33f), O("Upper_Stomach",1,2,-1.33f), O("Chest",1,2,-1.33f), O("Chest",2,0,6f), O("R_Upper_Arm",0,1,-38f), O("R_Upper_Arm",0,2,66f), O("R_Forearm",4,2,55f), O("L_Upper_Arm",3,1,-42f), O("L_Upper_Arm",3,2,70f), O("L_Forearm",4,2,48f), O("REAL_R_Leg3",4,2,6f), O("REAL_R_Leg2",2,4,14f), O("REAL_R_Ankie",4,2,8f), O("Real_Left_Leg3",4,2,-10f), O("Real_Left_Leg2",2,4,12f), O("Real_L_ANkie",4,2,22f)),
        K(1.0f, 0f, -0.0134f, 0f, O("Stomach",1,2,3.33f), O("Upper_Stomach",1,2,3.33f), O("Chest",1,2,3.33f), O("Neck1",2,1,2f), O("R_Upper_Arm",0,1,-45f), O("R_Upper_Arm",0,2,70f), O("R_Forearm",4,2,35f), O("L_Upper_Arm",3,1,-50f), O("L_Upper_Arm",3,2,70f), O("L_Forearm",4,2,30f), O("REAL_R_Leg3",4,2,8f), O("REAL_R_Leg2",2,4,10f), O("REAL_R_Ankie",4,2,2f), O("Real_Left_Leg3",4,2,-6f), O("Real_Left_Leg2",2,4,6f), O("Real_L_ANkie",4,2,12f)),
    };

    // reach up - knee onto the sill - tucked over the top - legs out - landing crouch - stand
    static readonly Key[] Climb =
    {
        K(0.0f, 0f, 0f, 0f, O("Stomach",1,2,4.67f), O("Upper_Stomach",1,2,4.67f), O("Chest",1,2,4.67f), O("Neck1",2,1,6f), O("R_Upper_Arm",0,1,28f), O("R_Upper_Arm",0,2,86f), O("R_Forearm",2,1,12f), O("L_Upper_Arm",3,1,22f), O("L_Upper_Arm",3,2,84f), O("L_Forearm",2,1,16f), O("REAL_R_Leg3",4,2,10f), O("REAL_R_Leg2",2,4,12f), O("REAL_R_Ankie",4,2,2f), O("Real_Left_Leg3",4,2,-8f), O("Real_Left_Leg2",2,4,8f), O("Real_L_ANkie",4,2,16f)),
        K(0.22f, 0f, 0f, 0f, O("Stomach",1,2,12.67f), O("Upper_Stomach",1,2,12.67f), O("Chest",1,2,12.67f), O("Neck1",2,1,10f), O("R_Upper_Arm",0,1,-12f), O("R_Upper_Arm",0,2,84f), O("R_Forearm",2,1,55f), O("L_Upper_Arm",3,1,-16f), O("L_Upper_Arm",3,2,82f), O("L_Forearm",2,1,50f), O("REAL_R_Leg3",4,2,78f), O("REAL_R_Leg2",2,4,95f), O("REAL_R_Ankie",4,2,17f), O("Real_Left_Leg3",4,2,18f), O("Real_Left_Leg2",2,4,40f), O("Real_L_ANkie",4,2,22f)),
        K(0.48f, 0f, 0f, 0f, O("Stomach",1,2,19.33f), O("Upper_Stomach",1,2,19.33f), O("Chest",1,2,19.33f), O("Neck1",2,1,14f), O("R_Upper_Arm",0,1,-62f), O("R_Upper_Arm",0,2,78f), O("R_Forearm",2,1,20f), O("L_Upper_Arm",3,1,-64f), O("L_Upper_Arm",3,2,76f), O("L_Forearm",2,1,24f), O("REAL_R_Leg3",4,2,98f), O("REAL_R_Leg2",2,4,112f), O("REAL_R_Ankie",4,2,14f), O("Real_Left_Leg3",4,2,86f), O("Real_Left_Leg2",2,4,104f), O("Real_L_ANkie",4,2,18f)),
        K(0.72f, 0f, 0f, 0f, O("Stomach",1,2,10.0f), O("Upper_Stomach",1,2,10.0f), O("Chest",1,2,10.0f), O("Neck1",2,1,8f), O("R_Upper_Arm",0,1,-40f), O("R_Upper_Arm",0,2,40f), O("R_Forearm",4,2,25f), O("L_Upper_Arm",3,1,-44f), O("L_Upper_Arm",3,2,36f), O("L_Forearm",4,2,20f), O("REAL_R_Leg3",4,2,52f), O("REAL_R_Leg2",2,4,30f), O("REAL_R_Ankie",4,2,-22f), O("Real_Left_Leg3",4,2,34f), O("Real_Left_Leg2",2,4,58f), O("Real_L_ANkie",4,2,24f)),
        K(0.9f, 0f, -0.3283f, 0f, O("Stomach",1,2,11.33f), O("Upper_Stomach",1,2,11.33f), O("Chest",1,2,11.33f), O("Neck1",2,1,8f), O("R_Upper_Arm",0,1,-52f), O("R_Upper_Arm",0,2,66f), O("R_Forearm",4,2,40f), O("L_Upper_Arm",3,1,-56f), O("L_Upper_Arm",3,2,62f), O("L_Forearm",4,2,35f), O("REAL_R_Leg3",4,2,58f), O("REAL_R_Leg2",2,4,84f), O("REAL_R_Ankie",4,2,26f), O("Real_Left_Leg3",4,2,46f), O("Real_Left_Leg2",2,4,92f), O("Real_L_ANkie",4,2,46f)),
        K(1.0f, 0f, -0.0134f, 0f, O("Stomach",1,2,3.33f), O("Upper_Stomach",1,2,3.33f), O("Chest",1,2,3.33f), O("Neck1",2,1,2f), O("R_Upper_Arm",0,1,-45f), O("R_Upper_Arm",0,2,70f), O("R_Forearm",4,2,35f), O("L_Upper_Arm",3,1,-50f), O("L_Upper_Arm",3,2,70f), O("L_Forearm",4,2,30f), O("REAL_R_Leg3",4,2,8f), O("REAL_R_Leg2",2,4,10f), O("REAL_R_Ankie",4,2,2f), O("Real_Left_Leg3",4,2,-6f), O("Real_Left_Leg2",2,4,6f), O("Real_L_ANkie",4,2,12f)),
    };

    [InitializeOnLoadMethod]
    static void BuildIfMissing()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipFolder + "/Zombie_Tear.anim") != null) return;
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) == null) return;      // no skeleton pack in this project
            Build();
        };
    }

    [MenuItem("House Always Wins/Build Zombie Animations")]
    public static void Build()
    {
        string prefabPath = null;
        foreach (var p in PrefabPaths) if (AssetDatabase.LoadAssetAtPath<GameObject>(p) != null) { prefabPath = p; break; }
        if (prefabPath == null) { Debug.LogWarning("[Zombie animations] No Skeleton Ghost prefab found (looked for " + string.Join(", ", PrefabPaths) + ")."); return; }

        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        AnimationClip tear, climb;
        try
        {
            var joints = Find(root.transform, "Joints");
            if (joints == null) { Debug.LogWarning("[Zombie animations] The prefab has no 'Joints' object."); return; }
            if (!AssetDatabase.IsValidFolder(ClipFolder)) AssetDatabase.CreateFolder("Assets/Art", "ZombieAnims");
            tear = MakeClip(joints, Tear, TearSeconds, "Zombie_Tear");
            climb = MakeClip(joints, Climb, ClimbSeconds, "Zombie_Climb");
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        if (tear == null || climb == null) return;

        string wired = Wire(tear, climb);
        AssetDatabase.SaveAssets();
        Debug.Log("[Zombie animations] Built Zombie_Tear and Zombie_Climb in " + ClipFolder + ". " + wired);
    }

    static Transform Find(Transform t, string name)
    {
        if (t.name == name) return t;
        foreach (Transform c in t) { var f = Find(c, name); if (f != null) return f; }
        return null;
    }

    static AnimationClip MakeClip(Transform joints, Key[] keys, float seconds, string clipName)
    {
        // every bone under Joints, parents before children
        var bones = new List<Transform>();
        void Walk(Transform t) { foreach (Transform c in t) { bones.Add(c); Walk(c); } }
        Walk(joints);
        var byName = new Dictionary<string, Transform>();
        foreach (var b in bones) if (!byName.ContainsKey(b.name)) byName[b.name] = b;
        foreach (var need in new[] { "Main_Joint", "R_Upper_Arm", "L_Upper_Arm", "REAL_R_Toe", "REAL_R_Ankie" })
            if (!byName.ContainsKey(need)) { Debug.LogWarning("[Zombie animations] Bone '" + need + "' not found: this isn't the Skeleton Ghost rig."); return null; }

        var restPos = new Vector3[bones.Count]; var restRot = new Quaternion[bones.Count];
        for (int i = 0; i < bones.Count; i++) { restPos[i] = bones[i].localPosition; restRot[i] = bones[i].localRotation; }

        // the character's own directions, measured from the rig as it stands
        Transform hips = byName["Main_Joint"];
        Vector3 legUp = hips.position - byName["REAL_R_Ankie"].position;
        Vector3 U = Mathf.Abs(legUp.y) >= Mathf.Abs(legUp.x) && Mathf.Abs(legUp.y) >= Mathf.Abs(legUp.z) ? Vector3.up * Mathf.Sign(legUp.y)
                  : Mathf.Abs(legUp.x) >= Mathf.Abs(legUp.z) ? Vector3.right * Mathf.Sign(legUp.x) : Vector3.forward * Mathf.Sign(legUp.z);
        Vector3 R = Vector3.ProjectOnPlane(byName["R_Upper_Arm"].position - byName["L_Upper_Arm"].position, U).normalized;
        Vector3 F = Vector3.ProjectOnPlane(byName["REAL_R_Toe"].position - byName["REAL_R_Ankie"].position, U).normalized;
        var axis = new[] { R, U, F, -R, -U, -F };
        float hipHeight = Vector3.Dot(legUp, U);

        int n = bones.Count;
        var rot = new Quaternion[keys.Length, n]; var hipPos = new Vector3[keys.Length];
        for (int k = 0; k < keys.Length; k++)
        {
            for (int i = 0; i < n; i++) { bones[i].localPosition = restPos[i]; bones[i].localRotation = restRot[i]; }
            hips.position += (R * keys[k].hip.x + U * keys[k].hip.y + F * keys[k].hip.z) * hipHeight;
            foreach (var b in bones)                                    // parents first, so a child's turn comes on top of its parent's
                foreach (var op in keys[k].ops)
                    if (op.bone == b.name) b.RotateAround(b.position, Vector3.Cross(axis[op.from], axis[op.to]).normalized, op.deg);
            for (int i = 0; i < n; i++)
            {
                var q = bones[i].localRotation;
                if (k > 0 && Quaternion.Dot(q, rot[k - 1, i]) < 0f) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                rot[k, i] = q;
            }
            hipPos[k] = hips.localPosition;
        }
        for (int i = 0; i < n; i++) { bones[i].localPosition = restPos[i]; bones[i].localRotation = restRot[i]; }

        string path = ClipFolder + "/" + clipName + ".anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip == null) { clip = new AnimationClip { frameRate = 30f }; AssetDatabase.CreateAsset(clip, path); }
        else clip.ClearCurves();

        for (int i = 0; i < n; i++)
        {
            string bonePath = AnimationUtility.CalculateTransformPath(bones[i], joints);
            var c = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
            for (int k = 0; k < keys.Length; k++)
            {
                float t = keys[k].t * seconds; var q = rot[k, i];
                c[0].AddKey(t, q.x); c[1].AddKey(t, q.y); c[2].AddKey(t, q.z); c[3].AddKey(t, q.w);
            }
            string[] prop = { "localRotation.x", "localRotation.y", "localRotation.z", "localRotation.w" };
            for (int j = 0; j < 4; j++) { Smooth(c[j]); clip.SetCurve(bonePath, typeof(Transform), prop[j], c[j]); }
            if (bones[i] == hips)
            {
                var p = new[] { new AnimationCurve(), new AnimationCurve(), new AnimationCurve() };
                for (int k = 0; k < keys.Length; k++) { float t = keys[k].t * seconds; p[0].AddKey(t, hipPos[k].x); p[1].AddKey(t, hipPos[k].y); p[2].AddKey(t, hipPos[k].z); }
                string[] pp = { "localPosition.x", "localPosition.y", "localPosition.z" };
                for (int j = 0; j < 3; j++) { Smooth(p[j]); clip.SetCurve(bonePath, typeof(Transform), pp[j], p[j]); }
            }
        }
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = false;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        EditorUtility.SetDirty(clip);
        return clip;
    }

    static void Smooth(AnimationCurve c) { for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0f); }

    // Adds the two clips to the skeleton's Animator. Safe to run again.
    //   Tear (trigger)   -> TearBoard, then back to Idle
    //   Climbing (bool)  -> ClimbOver, then back to Idle
    // The pack's stand-ins for these (Attack_02 while Tearing, Hit_02 while Climbing) are taken off.
    static string Wire(AnimationClip tear, AnimationClip climb)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null) return "No Animator controller at " + ControllerPath + ", so they are not wired in.";
        bool hasTear = false;
        foreach (var p in ctrl.parameters) if (p.name == "Tear") hasTear = true;
        if (!hasTear) ctrl.AddParameter("Tear", AnimatorControllerParameterType.Trigger);

        var sm = ctrl.layers[0].stateMachine;
        AnimatorState idle = null, tearState = null, climbState = null;
        foreach (var s in sm.states)
        {
            if (s.state.name == "Idle") idle = s.state;
            if (s.state.name == "TearBoard") tearState = s.state;
            if (s.state.name == "ClimbOver") climbState = s.state;
        }
        if (tearState == null) tearState = sm.AddState("TearBoard");
        if (climbState == null) climbState = sm.AddState("ClimbOver");
        tearState.motion = tear; climbState.motion = climb;

        foreach (var t in sm.anyStateTransitions)
        {
            bool old = t.destinationState == tearState || t.destinationState == climbState;
            foreach (var c in t.conditions) if (c.parameter == "Tearing" || c.parameter == "Climbing") old = true;
            if (old) sm.RemoveAnyStateTransition(t);
        }
        var toTear = sm.AddAnyStateTransition(tearState);
        toTear.AddCondition(AnimatorConditionMode.If, 0f, "Tear");
        toTear.hasExitTime = false; toTear.hasFixedDuration = true; toTear.duration = 0.1f; toTear.canTransitionToSelf = true;
        var toClimb = sm.AddAnyStateTransition(climbState);
        toClimb.AddCondition(AnimatorConditionMode.If, 0f, "Climbing");
        toClimb.hasExitTime = false; toClimb.hasFixedDuration = true; toClimb.duration = 0.08f; toClimb.canTransitionToSelf = false;

        if (idle != null)
            foreach (var st in new[] { tearState, climbState })
            {
                foreach (var t in st.transitions) st.RemoveTransition(t);
                var back = st.AddTransition(idle);
                back.hasExitTime = true; back.exitTime = 0.94f; back.hasFixedDuration = true; back.duration = 0.12f;
            }
        EditorUtility.SetDirty(ctrl);
        return "Wired into " + ControllerPath + ".";
    }
}
