using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// House Always Wins -> Smooth Zombie Transitions   (2026-12-13)
// Makes the zombie Animator blend smoothly between walking and hitting:
//   - into an attack (or a throw) over 0.25 s, and an attack can't restart itself mid-swing;
//   - out of an attack straight back into walking if the zombie is moving (over 0.3 s), otherwise to Idle;
//   - walk <-> idle and the hit reactions over a quarter of a second (they were 10% of the clip).
// Safe to run again.
//
// AI was used for this part
public static class ZombieTransitions
{
    const string Path = "Assets/Skeleton_Ghost/Animations/Skeleton_Animator.controller";

    static void Fixed(AnimatorStateTransition t, float seconds, float exitTime = -1f)
    {
        t.hasFixedDuration = true; t.duration = seconds; t.offset = 0f;
        if (exitTime >= 0f) { t.hasExitTime = true; t.exitTime = exitTime; }
    }

    [MenuItem("House Always Wins/Smooth Zombie Transitions")]
    public static void Apply()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(Path);
        if (ac == null) { Debug.LogError("[ZombieTransitions] No controller at " + Path); return; }
        var sm = ac.layers[0].stateMachine;
        AnimatorState S(string n) => sm.states.Select(c => c.state).FirstOrDefault(s => s.name == n);
        AnimatorState walk = S("Walk1"), idle = S("Idle"), attack = S("Attack_01"), hit = S("Hit_01");
        if (walk == null || idle == null || attack == null) { Debug.LogError("[ZombieTransitions] Walk1, Idle or Attack_01 is missing."); return; }

        // the speed at which Idle turns into walking: the same test takes the attack back to walking
        var go = idle.transitions.FirstOrDefault(t => t.destinationState == walk);
        var cond = go != null && go.conditions.Length > 0 ? go.conditions[0] : new AnimatorCondition { mode = AnimatorConditionMode.Greater, parameter = "Speed", threshold = 0.1f };
        if (go != null) Fixed(go, 0.25f);
        foreach (var t in walk.transitions) if (t.destinationState == idle) Fixed(t, 0.25f);

        foreach (var t in sm.anyStateTransitions)
        {
            if (t.destinationState == attack) { Fixed(t, 0.25f); t.canTransitionToSelf = false; }
            if (t.destinationState == hit) { Fixed(t, 0.2f); t.canTransitionToSelf = false; }
        }

        var back = attack.transitions.FirstOrDefault(t => t.destinationState == walk);
        if (back == null) { back = attack.AddTransition(walk); back.AddCondition(cond.mode, cond.threshold, cond.parameter); }
        Fixed(back, 0.3f, 0.8f);
        foreach (var t in attack.transitions) if (t.destinationState == idle) Fixed(t, 0.3f, 0.85f);
        // the walking test must come first, or the plain one to Idle always wins
        attack.transitions = attack.transitions.OrderBy(t => t.destinationState == walk ? 0 : 1).ToArray();
        if (hit != null) foreach (var t in hit.transitions) if (t.destinationState == idle) Fixed(t, 0.25f, 0.8f);

        EditorUtility.SetDirty(ac); AssetDatabase.SaveAssets();
        Debug.Log($"[ZombieTransitions] Smoothed: into an attack 0.25 s, back to walking 0.3 s when Speed {cond.mode} {cond.threshold}, walk/idle 0.25 s.");
    }
}
