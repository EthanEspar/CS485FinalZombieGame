using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// House Always Wins > Set Up Elevator And Debris
// Wires the elevator and the elevator debris into the open Casino scene (safe to run again after a re-import):
//  - an "ElevatorSystem" object with ElevatorController, all references filled in from the FBX object names
//  - colliders on the car (so you can stand in it), the shaft doors and the rear gate (so closed doors block)
//  - ElevatorButton + a click collider on the button in the car and the two call buttons
//  - BuyableDebris (cost 1250) + a blocking collider on G_Debris_Elevator_Clip
//  - PlayerPoints + PlayerInteractor on the player (the object with FirstPersonController)
// Everything is undoable. Save the scene afterwards.
public static class ElevatorSetup
{
    [MenuItem("House Always Wins/Set Up Elevator And Debris")]
    public static void Run()
    {
        var scene = SceneManager.GetActiveScene();
        var byName = new Dictionary<string, Transform>();
        foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (!byName.ContainsKey(t.name)) byName[t.name] = t;

        Transform T(string n) { byName.TryGetValue(n, out var t); if (t == null) Debug.LogWarning("[ElevatorSetup] Missing: " + n); return t; }
        var log = new List<string>();

        var car = T("G_Elevator_Car");
        if (car == null) { Debug.LogError("[ElevatorSetup] G_Elevator_Car not found. Open the Casino scene (with Casino_Gameplay in it) and re-import the FBX files first."); return; }

        // --- controller
        var sys = GameObject.Find("ElevatorSystem");
        if (sys == null) { sys = new GameObject("ElevatorSystem"); Undo.RegisterCreatedObjectUndo(sys, "Elevator"); }
        var ec = Get<ElevatorController>(sys);
        Undo.RecordObject(ec, "Elevator");
        ec.car = car;
        ec.bottomStop = T("G_Elevator_BottomFloor");
        ec.carBody = T("G_Elevator_Car_Body")?.GetComponent<Renderer>();
        ec.topDoors = new[] { T("G_Elevator_Door_L"), T("G_Elevator_Door_R") };
        ec.bottomDoors = new[] { T("G_Elevator_BottomDoor_L"), T("G_Elevator_BottomDoor_R") };
        ec.rearGate = T("G_Elevator_Car_RearGate");
        ec.dialNeedle = T("E_Elevator_DialNeedle");
        ec.dialFace = T("E_Elevator_Dial")?.GetComponent<Renderer>();
        if (ec.audioSource == null)
        {
            var src = Get<AudioSource>(sys);
            src.spatialBlend = 1f; src.playOnAwake = false; ec.audioSource = src;
        }
        sys.transform.position = car.position;
        log.Add("ElevatorController on ElevatorSystem");

        // --- everything that moves must not be static (static batching freezes it in place)
        var movers = new List<Transform> { car, T("E_Elevator_DialNeedle"), T("G_Debris_Elevator") };
        foreach (var n in new[] { "G_Elevator_Door_L", "G_Elevator_Door_R", "G_Elevator_BottomDoor_L", "G_Elevator_BottomDoor_R" }) movers.Add(T(n));
        int unstatic = 0;
        foreach (var m in movers)
        {
            if (m == null) continue;
            foreach (var t in m.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
                { Undo.RecordObject(t.gameObject, "Elevator"); GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0); unstatic++; }
        }
        if (unstatic > 0) log.Add($"Cleared Static on {unstatic} moving objects");

        // the car's colliders move with it, so give it a kinematic Rigidbody
        var rb = Get<Rigidbody>(car.gameObject); rb.isKinematic = true; rb.useGravity = false;
        log.Add("Kinematic Rigidbody on " + car.name);

        // --- colliders: car body (stand in it), doors + gate (block when closed)
        AddMeshCollider(T("G_Elevator_Car_Body"), log);
        foreach (var n in new[] { "G_Elevator_Door_L", "G_Elevator_Door_R", "G_Elevator_BottomDoor_L", "G_Elevator_BottomDoor_R", "G_Elevator_Car_RearGate" })
            AddBoxCollider(T(n), 0f, false, log);

        // --- buttons
        AddButton(T("G_Elevator_Car_Button"), ElevatorButton.Kind.Inside, ec, log);
        AddButton(T("G_Elevator_CallPanel_Top"), ElevatorButton.Kind.CallTop, ec, log);
        AddButton(T("G_Elevator_CallPanel_Bottom"), ElevatorButton.Kind.CallBottom, ec, log);

        // --- buyable debris in front of the top doors
        var clip = T("G_Debris_Elevator_Clip"); var pile = T("G_Debris_Elevator");
        if (clip != null)
        {
            // the ClipPostprocessor already gives *_Clip objects a MeshCollider; add a box only if it has none
            if (clip.GetComponent<Collider>() == null) AddBoxCollider(clip, 0f, false, log);
            var cols = clip.GetComponents<Collider>();
            foreach (var c in cols) { Undo.RecordObject(c, "Debris"); c.isTrigger = false; c.enabled = true; }
            var bd = Get<BuyableDebris>(clip.gameObject);
            Undo.RecordObject(bd, "Debris");
            if (bd.cost <= 0) bd.cost = 1250;
            bd.label = "clear the elevator debris";
            bd.visuals = pile != null ? new[] { pile.gameObject } : new GameObject[0];
            bd.blockers = cols;
            log.Add($"BuyableDebris on {clip.name} (cost {bd.cost})");
        }

        // --- player
        var fpc = Object.FindAnyObjectByType<FirstPersonController>();
        if (fpc != null)
        {
            if (!fpc.TryGetComponent<PlayerPoints>(out _)) { Undo.AddComponent<PlayerPoints>(fpc.gameObject); log.Add("PlayerPoints on " + fpc.name); }
            if (!fpc.TryGetComponent<PlayerInteractor>(out _))
            {
                var pi = Undo.AddComponent<PlayerInteractor>(fpc.gameObject);
                if (fpc.cameraPivot != null) pi.aimFrom = fpc.cameraPivot;
                log.Add("PlayerInteractor on " + fpc.name);
            }
        }
        else Debug.LogWarning("[ElevatorSetup] No FirstPersonController in the scene: add PlayerPoints + PlayerInteractor to your player yourself.");

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("[ElevatorSetup] Done:\n  " + string.Join("\n  ", log) + "\nSave the scene (Cmd+S). In Play mode: F1 gives 1000 points for testing.");
    }

    // GetComponent returns a "fake null" in the editor, so the null-coalescing operator can't add-if-missing
    static C Get<C>(GameObject go) where C : Component
    {
        if (go.TryGetComponent<C>(out var c)) { Undo.RecordObject(c, "House Always Wins"); return c; }
        return Undo.AddComponent<C>(go);
    }

    static void AddMeshCollider(Transform t, List<string> log)
    {
        if (t == null) return;
        var mf = t.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) return;
        var mc = Get<MeshCollider>(t.gameObject);
        mc.sharedMesh = mf.sharedMesh; mc.convex = false;
        log.Add("MeshCollider on " + t.name);
    }

    static BoxCollider AddBoxCollider(Transform t, float pad, bool trigger, List<string> log)
    {
        if (t == null) return null;
        var mf = t.GetComponent<MeshFilter>(); if (mf == null || mf.sharedMesh == null) return null;
        var bc = Get<BoxCollider>(t.gameObject);
        var b = mf.sharedMesh.bounds;
        bc.center = b.center;
        var s = b.size + Vector3.one * pad;
        bc.size = new Vector3(Mathf.Max(s.x, 0.02f), Mathf.Max(s.y, 0.02f), Mathf.Max(s.z, 0.02f));
        bc.isTrigger = trigger;
        log.Add("BoxCollider on " + t.name);
        return bc;
    }

    static void AddButton(Transform t, ElevatorButton.Kind kind, ElevatorController ec, List<string> log)
    {
        if (t == null) return;
        // generous trigger so the small button is easy to aim at
        var mf = t.GetComponent<MeshFilter>();
        var bc = Get<BoxCollider>(t.gameObject);
        if (mf != null && mf.sharedMesh != null)
        {
            var b = mf.sharedMesh.bounds; bc.center = b.center;
            bc.size = new Vector3(Mathf.Max(b.size.x, 0.3f), Mathf.Max(b.size.y, 0.3f), Mathf.Max(b.size.z, 0.3f));
        }
        bc.isTrigger = true;
        var eb = Get<ElevatorButton>(t.gameObject);
        Undo.RecordObject(eb, "Elevator button");
        eb.kind = kind; eb.elevator = ec;
        log.Add($"ElevatorButton ({kind}) on {t.name}");
    }
}
