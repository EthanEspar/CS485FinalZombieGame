using System.Collections.Generic;
using System.Linq;
using Unity.AI.Navigation;
using Unity.AI.Navigation.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

// House Always Wins > Set Up Zombies, Barriers, Doors And Quest
// Wires the whole gameplay layer into the open Casino scene, by object name. Safe to run again after every re-import:
// it reuses what it made last time (everything lives under one object called GEN_Gameplay) and keeps prices you changed.
//   - the elevator, its buttons and its debris (runs Set Up Elevator And Debris first)
//   - a ZombieBarrier on each boarded doorway (every spawn room, plus the two in the elevator shaft), with its boards, its hidden spawn point and a repair trigger
//   - a BuyableDoor on every double door: Bar and Card Room 1000, the rest 1250,
//     the Showroom door locked until the slot machine is rebuilt
//   - the stair debris at the entrance: 750
//   - the slot machine quest: three parts to pick up, then hold E on the broken machine
//   - the ZombieDirector (rounds + spawning)
//   - the player: health, perks and the team's card weapon (ThrowingCard), with a thrown-card prefab on its own layer
//   - the four perk machines
//   - performance: a 60 fps cap, and AreaCuller, which switches off rooms the player can't see
//   - NavMesh: doors and debris block zombies only while shut, then the NavMesh is baked again
// Everything is undoable. Save the scene afterwards.
public static class GameplaySetup
{
    const string RootName = "GEN_Gameplay";

    struct DoorDef
    {
        public string name, prefix, buySide; public int cost; public bool locked, oneWay;
        public DoorDef(string n, string p, string b, int c, bool l = false, bool o = false) { name = n; prefix = p; buySide = b; cost = c; locked = l; oneWay = o; }
    }

    static readonly DoorDef[] Doors =
    {
        new DoorDef("Bar", "G_BarDoor", "G_BarDoor_BuyPoint", 1000),
        new DoorDef("Card Room", "G_CardRoomDoor", "G_CardRoomDoor_BuyPoint", 1000),
        new DoorDef("Showroom", "G_ShowroomDoor", "G_Quest_Machine", 0, l: true),
        new DoorDef("Auditorium", "G_Door_Auditorium", "G_Door_Auditorium_BuyPoint", 1250),
        new DoorDef("Prop Room", "G_Door_PropStairs", "G_Door_PropStairs_BuyPoint", 1250),
        new DoorDef("Kitchen", "G_Door_PropKitchen", "G_Door_PropKitchen_BuyPoint", 1250),
        new DoorDef("Storage Room", "G_Door_KitchenStorage", "G_Door_KitchenStorage_BuyPoint", 1250),
        new DoorDef("Bar Storage", "G_Door_StorageBar", "G_Door_StorageBar_BuyPoint", 1250),
        new DoorDef("Dressing Room", "G_Door_StageDressing", "G_Door_StageDressing_BuyPoint", 1250),
        new DoorDef("Speakeasy", "G_Door_DressingSpeakeasy", "G_Door_DressingSpeakeasy_BuyPoint", 1250),
        new DoorDef("Coat Room", "G_Door_SpeakeasyCoat", "G_Door_SpeakeasyCoat_BuyPoint", 1250),
        new DoorDef("Cloakroom", "G_Door_CoatCard", "G_Door_CoatCard_BuyPoint", 1250),
    };

    // perk id in the model (G_Perk_<id>_Machine), the perk, its price, how many times it can be bought (0 = no limit)
    static readonly (string id, Perk perk, int cost, int maxBuys)[] Perks =
    {
        ("juggernog", Perk.Jugger, 2500, 0), ("deepImpact", Perk.DeepImpact, 3000, 0),
        ("doubleTap", Perk.DoubleTap, 2000, 0), ("quickRev", Perk.Medic, 500, 3),
    };
    const string CardPrefabPath = "Assets/Prefabs/ThrownCard.prefab";
    const int DirectorTuning = 3;

    static readonly (string obj, string label)[] Parts =
    {
        ("G_QuestPart_Lever", "lever"), ("G_QuestPart_Reels", "reels"), ("G_QuestPart_Fuse", "fuse"),
    };

    [MenuItem("House Always Wins/Set Up Zombies, Barriers, Doors And Quest")]
    public static void Run()
    {
        ElevatorSetup.Run();

        var scene = SceneManager.GetActiveScene();
        var all = new List<Transform>();
        foreach (var r in scene.GetRootGameObjects()) all.AddRange(r.GetComponentsInChildren<Transform>(true));
        var byName = new Dictionary<string, Transform>();
        foreach (var t in all) if (!byName.ContainsKey(t.name)) byName[t.name] = t;
        Transform T(string n) { byName.TryGetValue(n, out var t); return t; }
        var log = new List<string>(); var missing = new List<string>();

        if (T("G_Root") == null && T("G_Barrier_Cashier_Frame") == null)
        {
            Debug.LogError("[GameplaySetup] The Casino_Gameplay model isn't in this scene. Open the Casino scene and let the FBX files re-import first.");
            return;
        }

        var rootGo = GameObject.Find(RootName);
        if (rootGo == null) { rootGo = new GameObject(RootName); Undo.RegisterCreatedObjectUndo(rootGo, "Gameplay setup"); }
        var root = rootGo.transform;

        // Thrown cards get their own layer so the invisible player blockers and the E-to-use boxes don't stop them.
        int projectileLayer = EnsureLayer("Projectile"), interactLayer = EnsureLayer("Interact");
        var useBoxes = new List<GameObject>();   // everything the player looks at and presses E on

        var ignore = new List<Transform>();      // things the NavMesh bake must leave out (they move or go away)
        var movers = new List<Transform>();      // things that must not be Static

        // ---------------------------------------------------------------- barriers
        var barriers = new List<ZombieBarrier>();
        foreach (var frame in all.Where(t => t.name.StartsWith("G_Barrier_") && t.name.EndsWith("_Frame")).OrderBy(t => t.name))
        {
            string room = frame.name.Substring("G_Barrier_".Length, frame.name.Length - "G_Barrier_".Length - "_Frame".Length);
            string pre = "G_Barrier_" + room + "_";
            Transform outside = T(pre + "Outside"), inside = T(pre + "Inside"), spawn = T("G_ZombieSpawn_" + room);
            var boards = all.Where(t => t.name.StartsWith(pre + "Board_")).OrderBy(t => t.name).ToArray();
            var fr = frame.GetComponent<Renderer>();
            if (outside == null || inside == null || spawn == null || fr == null || boards.Length == 0) { missing.Add("barrier " + room); continue; }

            Vector3 through = inside.position - outside.position; through.y = 0f; through.Normalize();
            var go = Child(root, "Barrier_" + room);
            go.transform.SetPositionAndRotation(fr.bounds.center, Quaternion.LookRotation(through));
            var b = Get<ZombieBarrier>(go);
            b.boards = boards; b.zombieSide = outside; b.playerSide = inside; b.spawnPoint = spawn;
            b.elevatorStop = room == "ElevatorTop" ? ZombieBarrier.ElevatorStop.Top : room == "ElevatorBottom" ? ZombieBarrier.ElevatorStop.Bottom : ZombieBarrier.ElevatorStop.None;
            var stub = T(pre + "BrokenDoor")?.GetComponent<Renderer>();
            if (stub != null) b.sillHeight = Mathf.Clamp(stub.bounds.max.y - fr.bounds.min.y + 0.1f, 0.6f, 2.2f);

            // the box the player looks at to repair: a thin slab over the boards, on the player's side of the frame.
            // (Kept thin on purpose: the aim ray can't see a trigger the camera is standing inside.)
            float width = Mathf.Max(fr.bounds.size.x, fr.bounds.size.z);
            var box = Get<BoxCollider>(go);
            box.isTrigger = true; box.size = new Vector3(width, fr.bounds.size.y, 0.45f); box.center = new Vector3(0f, 0f, 0.225f);

            useBoxes.Add(go);
            ignore.AddRange(boards); movers.AddRange(boards);
            foreach (var n in new[] { "BrokenDoor", "KickPlate", "Splinters", "BrassTrim" }) { var t = T(pre + n); if (t != null) ignore.Add(t); }
            barriers.Add(b);
        }
        log.Add($"{barriers.Count} barriers");

        // ---------------------------------------------------------------- doors
        var doorByName = new Dictionary<string, BuyableDoor>();
        foreach (var d in Doors)
        {
            var left = all.Where(t => t.name.StartsWith(d.prefix + "_Leaf_L")).OrderBy(t => t.name.Length).ToArray();
            var right = all.Where(t => t.name.StartsWith(d.prefix + "_Leaf_R")).OrderBy(t => t.name.Length).ToArray();
            var rl = left.Length > 0 ? left[0].GetComponent<Renderer>() : null;
            var rr = right.Length > 0 ? right[0].GetComponent<Renderer>() : null;
            if (rl == null || rr == null) { missing.Add("door " + d.name); continue; }

            Vector3 cl = rl.bounds.center, cr = rr.bounds.center, centre = (cl + cr) * 0.5f;
            Vector3 across = cr - cl; across.y = 0f;
            Vector3 normal = Vector3.Cross(Vector3.up, across.normalized);
            var buy = T(d.buySide);
            if (buy != null && Vector3.Dot(normal, centre - buy.position) < 0f) normal = -normal;      // forward = away from the buy side

            var go = Child(root, "Door_" + d.name);
            go.transform.SetPositionAndRotation(centre, Quaternion.LookRotation(normal));
            bool isNew = !go.TryGetComponent<BuyableDoor>(out _);
            var door = Get<BuyableDoor>(go);
            door.doorName = d.name; door.leftLeaf = left; door.rightLeaf = right;
            door.onlyFromBuySide = d.oneWay;
            if (isNew) { door.cost = d.cost; door.locked = d.locked; }
            if (d.locked) door.lockedPrompt = "The Showroom doors have no power. Rebuild the slot machine.";

            float width = across.magnitude * 2f, height = Mathf.Max(rl.bounds.size.y, rr.bounds.size.y);
            var box = Get<BoxCollider>(go);
            box.isTrigger = true; box.size = new Vector3(width, height, 0.5f); box.center = Vector3.zero;
            var obs = Get<NavMeshObstacle>(go);
            obs.shape = NavMeshObstacleShape.Box; obs.size = new Vector3(width, height, 0.7f); obs.center = Vector3.zero;
            obs.carving = true; obs.carveOnlyStationary = false;

            var blockers = new List<Collider>();
            foreach (var leaf in new[] { left[0], right[0] }) { var c = MeshBox(leaf, 0f, false); if (c != null) blockers.Add(c); }
            door.blockers = blockers.ToArray();

            useBoxes.Add(go);
            ignore.AddRange(left); ignore.AddRange(right); movers.AddRange(left); movers.AddRange(right);
            doorByName[d.name] = door;
        }
        log.Add($"{doorByName.Count} doors");

        // ---------------------------------------------------------------- debris
        foreach (var (clipName, pileName, cost, label) in new[] { ("G_Debris_Clip", "G_Debris_Pile", 750, "clear the debris"), ("G_Debris_Elevator_Clip", "G_Debris_Elevator", 1250, "clear the elevator debris") })
        {
            Transform clip = T(clipName), pile = T(pileName);
            if (clip == null) { missing.Add(clipName); continue; }
            if (clip.GetComponent<Collider>() == null) MeshBox(clip, 0f, false);
            var cols = clip.GetComponents<Collider>();
            foreach (var c in cols) { Undo.RecordObject(c, "Debris"); c.isTrigger = false; c.enabled = true; }
            bool isNew = !clip.TryGetComponent<BuyableDebris>(out _);
            var bd = Get<BuyableDebris>(clip.gameObject);
            if (isNew || bd.cost <= 0) bd.cost = cost;
            bd.label = label; bd.blockers = cols;
            bd.visuals = pile != null ? new[] { pile.gameObject } : new GameObject[0];
            var mf = clip.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                var obs = Get<NavMeshObstacle>(clip.gameObject);
                obs.shape = NavMeshObstacleShape.Box; obs.center = mf.sharedMesh.bounds.center; obs.size = mf.sharedMesh.bounds.size;
                obs.carving = true; obs.carveOnlyStationary = false;
            }
            ignore.Add(clip); if (pile != null) { ignore.Add(pile); movers.Add(pile); }
            log.Add($"{label}: {bd.cost}");
        }

        // ---------------------------------------------------------------- the stage curtain
        // Closed and solid until the slot machine is rebuilt (StageCurtain.cs), so the stage is no back way into the theater.
        {
            Transform curtL = T("G_StageCurtain_L"), curtR = T("G_StageCurtain_R"), curtClip = T("G_StageCurtain_Clip");
            var rendL = curtL != null ? curtL.GetComponent<Renderer>() : null; var rendR = curtR != null ? curtR.GetComponent<Renderer>() : null;
            if (rendL == null || rendR == null || curtClip == null) missing.Add("stage curtain");
            else
            {
                var cb = rendL.bounds; cb.Encapsulate(rendR.bounds);
                var curtGo = Child(root, "StageCurtain");
                curtGo.transform.SetPositionAndRotation(cb.center, Quaternion.identity);
                var curtain = Get<StageCurtain>(curtGo);
                curtain.left = curtL; curtain.right = curtR; curtain.quest = Object.FindAnyObjectByType<SlotMachineQuest>();
                var curtCol = MeshBox(curtClip, 0f, false);
                var clipRend = curtClip.GetComponent<Renderer>(); if (clipRend != null) clipRend.enabled = false;
                curtain.blockers = curtCol != null ? new Collider[] { curtCol } : new Collider[0];
                var curtObs = Get<NavMeshObstacle>(curtGo);
                curtObs.shape = NavMeshObstacleShape.Box; curtObs.center = Vector3.zero; curtObs.size = new Vector3(cb.size.x, cb.size.y, 1.0f);
                curtObs.carving = true; curtObs.carveOnlyStationary = false;
                curtain.obstacle = curtObs;
                curtain.behind = barriers.FindAll(sb => sb != null && (sb.name.Contains("StageLeft") || sb.name.Contains("StageRight"))).ToArray();
                if (curtain.behind.Length != 2) missing.Add("the two stage barriers for the curtain (found " + curtain.behind.Length + ")");
                ignore.Add(curtL); ignore.Add(curtR); ignore.Add(curtClip); movers.Add(curtL); movers.Add(curtR);
                log.Add("stage curtain: closed, and the two stage barriers sealed off, until the slot machine is rebuilt");
            }
        }

        // ---------------------------------------------------------------- the casino's front doors
        // The Gameplay model is imported without colliders, so the boarded-up glass doors at the entrance need a solid box
        // of their own or the player walks straight out onto the street. (The ending will open them later.)
        {
            var front = T("G_EndingDoor_Blocker");
            if (front == null) missing.Add("G_EndingDoor_Blocker");
            else
            {
                var bc = MeshBox(front, 0f, false);
                if (bc != null)
                {
                    Undo.RecordObject(bc, "Front doors");
                    var s = bc.size;
                    bc.size = new Vector3(Mathf.Max(s.x, 0.4f), Mathf.Max(s.y, 0.4f), Mathf.Max(s.z, 0.4f));   // thin slab -> 40 cm thick
                    bc.enabled = true;
                    if (front.gameObject.layer != 0) { Undo.RecordObject(front.gameObject, "Front doors"); front.gameObject.layer = 0; }
                    log.Add("front doors: solid");
                }
            }
        }

        // ---------------------------------------------------------------- the slot machine quest
        Transform machine = T("G_Quest_Machine"), broken = T("G_Quest_Machine_Broken"), fixedModel = T("G_Quest_Machine_Fixed");
        if (machine != null && broken != null && fixedModel != null && fixedModel.GetComponent<MeshFilter>() != null)
        {
            var bounds = WorldBounds(fixedModel);        // the cabinet itself (the broken model also has an open door sticking out)
            var go = Child(root, "Quest_SlotMachine");
            go.transform.SetPositionAndRotation(bounds.center, Quaternion.identity);
            var quest = Get<SlotMachineQuest>(go);
            var box = Get<BoxCollider>(go);
            box.isTrigger = true; box.center = Vector3.zero; box.size = bounds.size + new Vector3(0.12f, 0.1f, 0.12f);
            var obs = Get<NavMeshObstacle>(go);
            obs.shape = NavMeshObstacleShape.Box; obs.center = Vector3.zero; obs.size = new Vector3(0.9f, bounds.size.y, 0.9f); obs.carving = true;

            var parts = new List<QuestPart>();
            foreach (var (objName, label) in Parts)
            {
                var pt = T(objName);
                if (pt == null) { missing.Add(objName); continue; }
                MeshBox(pt, 0.3f, true);
                var qp = Get<QuestPart>(pt.gameObject);
                qp.partName = label; qp.quest = quest;
                parts.Add(qp); ignore.Add(pt); movers.Add(pt); useBoxes.Add(pt.gameObject);
            }
            useBoxes.Add(go);
            quest.parts = parts.ToArray();
            quest.brokenVisuals = new[] { broken.gameObject };
            quest.fixedVisuals = new[] { fixedModel.gameObject };
            if (doorByName.TryGetValue("Showroom", out var showroom)) quest.doorToOpen = showroom;
            if (fixedModel.gameObject.activeSelf) { Undo.RecordObject(fixedModel.gameObject, "Quest"); fixedModel.gameObject.SetActive(false); }
            if (!broken.gameObject.activeSelf) { Undo.RecordObject(broken.gameObject, "Quest"); broken.gameObject.SetActive(true); }
            ignore.Add(broken); ignore.Add(fixedModel); movers.Add(broken); movers.Add(fixedModel);
            log.Add($"slot machine quest ({parts.Count} parts)");
        }
        else missing.Add("G_Quest_Machine (re-import Casino_Gameplay.fbx)");

        // ---------------------------------------------------------------- rounds + spawning
        var dgo = Child(root, "ZombieDirector");
        var director = Get<ZombieDirector>(dgo);
        Get<ZombieMovementAI>(dgo);                // Black Ops 1-style movement: every setting on this one component
        director.barriers = barriers.ToArray();
        director.floorSpawns = all.Where(t => t.name.StartsWith("G_Showroom_FloorSpawn_")).OrderBy(t => t.name).ToArray();
        var fpc = Object.FindAnyObjectByType<FirstPersonController>();
        if (fpc != null) { director.player = fpc.transform; director.playerSpeed = fpc.walkSpeed; }
        // The numbers saved in the scene by an earlier version of this menu are brought up to date once each;
        // after that, running the menu again leaves your own tuning alone.
        if (director.tuningVersion < 2)
        {
            // round sizes, spawn pace and the 24-zombie cap are from David's Zombies-game
            director.maxAlive = 24; director.firstRoundZombies = 6; director.roundGrowth = 0.18f;
            director.spawnEvery = 1.6f; director.spawnFasterPerRound = 0.05f; director.fastestSpawnEvery = 0.4f;
        }
        if (director.tuningVersion < 3)
        {
            director.pointsPerKill = 140; director.headshotBonus = 60; director.headshotDamage = 2f;
            log.Add("ZombieDirector numbers updated (140 per kill, +60 for a headshot, headshots do double damage)");
        }
        director.tuningVersion = DirectorTuning;
        log.Add($"ZombieDirector ({director.barriers.Length} barriers, {director.floorSpawns.Length} floor spawns)");

        // ---------------------------------------------------------------- the player: health, perks, the card weapon
        if (fpc != null)
        {
            var pgo = fpc.gameObject;
            Get<PlayerPerks>(pgo); Get<PlayerHealth>(pgo);
            Camera cam = fpc.cameraPivot != null ? fpc.cameraPivot.GetComponentInChildren<Camera>(true) : null;
            if (cam == null) cam = fpc.GetComponentInChildren<Camera>(true);
            if (cam == null) cam = Camera.main;
            Transform eye = cam != null ? cam.transform : (fpc.cameraPivot != null ? fpc.cameraPivot : fpc.transform);
            var tp = eye.Find("Throw Point");
            if (tp == null)
            {
                var tgo = new GameObject("Throw Point");
                Undo.RegisterCreatedObjectUndo(tgo, "Gameplay setup");
                tp = tgo.transform; tp.SetParent(eye, false);
                tp.localPosition = new Vector3(0f, -0.18f, 0.75f);           // where the team's demo scene puts it
            }
            var cardPrefab = CardPrefab(projectileLayer);
            var weapon = Get<ThrowingCard>(pgo);
            var so = new SerializedObject(weapon);
            so.FindProperty("cardPrefab").objectReferenceValue = cardPrefab;
            so.FindProperty("throwPoint").objectReferenceValue = tp;
            so.FindProperty("playerCamera").objectReferenceValue = cam;
            // the team's script reads the mouse and its test keys through the old Input Manager, which this project
            // has switched off; CardWeaponBridge presses "throw" for it instead
            so.FindProperty("throwWithLeftClick").boolValue = false;
            so.FindProperty("allowDebugKeys").boolValue = false;
            so.FindProperty("showDebugUI").boolValue = false;
            so.ApplyModifiedProperties();
            Get<CardWeaponBridge>(pgo);
            bool art = Resources.Load<CardArtworkLibrary>("Deck01Artwork") != null;
            log.Add("player: health, perks and the card weapon" + (art ? "" : " (Assets/Resources/Deck01Artwork is missing: cards will be plain)"));
        }
        else missing.Add("the player (no FirstPersonController in the scene)");

        // ---------------------------------------------------------------- performance: frame cap, area hiding, shadow budget
        var perfGo = Child(root, "Performance");
        Get<PerformanceSettings>(perfGo);
        var culler = Get<AreaCuller>(perfGo);
        if (fpc != null) culler.player = fpc.transform;
        bool hasTable = AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Resources/AreaVisibility.json") != null;
        log.Add("performance: 60 fps cap, 4 shadow lights at a time, " + (hasTable ? "rooms out of sight are switched off" : "NO area table (Assets/Resources/AreaVisibility.json is missing)"));

        // HUD icons should be crisp and uncompressed
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/Resources" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.Contains("/PerkIcons/")) continue;
            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp == null || (imp.textureType == TextureImporterType.GUI && !imp.mipmapEnabled)) continue;
            imp.textureType = TextureImporterType.GUI; imp.mipmapEnabled = false; imp.alphaIsTransparency = true;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
        }

        // ---------------------------------------------------------------- perk machines
        int perkCount = 0;
        foreach (var (id, perk, cost, maxBuys) in Perks)
        {
            var model = T("G_Perk_" + id + "_Machine");
            if (model == null || model.GetComponent<MeshFilter>() == null) { missing.Add("G_Perk_" + id + "_Machine (re-import Casino_Gameplay.fbx)"); continue; }
            var bounds = WorldBounds(model);
            var go = Child(root, "Perk_" + perk);
            go.transform.SetPositionAndRotation(bounds.center, Quaternion.identity);
            bool isNew = !go.TryGetComponent<PerkMachine>(out _);
            var pm = Get<PerkMachine>(go);
            pm.perk = perk; pm.maxBuys = maxBuys;
            if (isNew || pm.cost <= 0) pm.cost = cost;
            var box = Get<BoxCollider>(go);
            box.isTrigger = true; box.center = Vector3.zero; box.size = bounds.size + new Vector3(0.14f, 0.1f, 0.14f);
            useBoxes.Add(go); perkCount++;
        }
        log.Add($"{perkCount} perk machines");

        // ---------------------------------------------------------------- layers
        foreach (var eb in Object.FindObjectsByType<ElevatorButton>(FindObjectsInactive.Include)) useBoxes.Add(eb.gameObject);
        if (interactLayer >= 0)
            foreach (var go in useBoxes.Distinct())
                if (go != null && go.layer != interactLayer) { Undo.RecordObject(go, "Gameplay setup"); go.layer = interactLayer; }
        if (projectileLayer < 0 || interactLayer < 0)
            Debug.LogWarning("[GameplaySetup] Couldn't add the Projectile / Interact layers (no free layer slots). Cards will be stopped by the invisible player blockers.");

        // ---------------------------------------------------------------- NavMesh housekeeping
        // (the theater screen and its frame hang over the stage: left out so the bake can never count them as a low ceiling)
        foreach (var n in new[] { "G_Elevator_Car", "G_Elevator_Door_L", "G_Elevator_Door_R", "G_Elevator_BottomDoor_L", "G_Elevator_BottomDoor_R", "E_Theater_Screen", "E_Theater_ScreenFrame" }) { var t = T(n); if (t != null) ignore.Add(t); }
        int ignored = 0, unstatic = 0;
        foreach (var t in ignore.Distinct())
        {
            if (t == null) continue;
            var mod = Get<NavMeshModifier>(t.gameObject);
            mod.ignoreFromBuild = true; mod.applyToChildren = true; ignored++;
        }
        foreach (var m in movers.Distinct())
        {
            if (m == null) continue;
            foreach (var t in m.GetComponentsInChildren<Transform>(true))
                if (GameObjectUtility.GetStaticEditorFlags(t.gameObject) != 0)
                { Undo.RecordObject(t.gameObject, "Gameplay setup"); GameObjectUtility.SetStaticEditorFlags(t.gameObject, 0); unstatic++; }
        }
        log.Add($"{ignored} moving pieces left out of the NavMesh" + (unstatic > 0 ? $", Static cleared on {unstatic}" : ""));

        var surfaces = Object.FindObjectsByType<NavMeshSurface>();
        foreach (var sfc in surfaces)
            if (!sfc.enabled)
            {
                Undo.RecordObject(sfc, "Gameplay setup"); sfc.enabled = true;
                log.Add("the NavMesh Surface on '" + sfc.name + "' was switched off: switched it back on (zombies can't walk without it)");
            }
        if (surfaces.Length > 0)
        {
            try
            {
                NavMeshAssetManager.instance.StartBakingSurfaces(surfaces.Cast<Object>().ToArray());
                log.Add($"NavMesh bake started on {surfaces.Length} surface(s)");
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[GameplaySetup] Couldn't start the NavMesh bake by itself (" + e.Message + "). Select the NavMesh Surface and press Bake.");
            }
        }
        else Debug.LogWarning("[GameplaySetup] No NavMesh Surface in the scene: add one (AI Navigation), untick PlayerClip in its layers, and bake. Zombies need it to walk.");

        EditorSceneManager.MarkSceneDirty(scene);
        MapChangeWatcher.MarkDone(MapChangeWatcher.SetupKey);
        if (missing.Count > 0) Debug.LogWarning("[GameplaySetup] Not found, skipped: " + string.Join(", ", missing));
        Debug.Log("[GameplaySetup] Done:\n  " + string.Join("\n  ", log) + "\nSave the scene (Cmd+S). Left click throws a card. In Play mode (editor only): F1 gives 1000 points, F2 kills the nearest zombie.");
    }

    // Adds a layer to Tags and Layers if it isn't there yet. Returns its number, or -1 if every slot is taken.
    static int EnsureLayer(string name)
    {
        int have = LayerMask.NameToLayer(name);
        if (have >= 0) return have;
        var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0) return -1;
        var tm = new SerializedObject(assets[0]);
        var layers = tm.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
        {
            var slot = layers.GetArrayElementAtIndex(i);
            if (!string.IsNullOrEmpty(slot.stringValue)) continue;
            slot.stringValue = name;
            tm.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            return i;
        }
        return -1;
    }

    // The card the team's ThrowingCard throws. Same shape as the one their script builds when it has no prefab
    // (a thin 0.55 x 0.80 m slab, trigger, no gravity), but on the Projectile layer and with a ThrownCardTag
    // so a zombie can tell a headshot from a body hit.
    static CardProjectile CardPrefab(int layer)
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(CardPrefabPath);
        if (existing != null && existing.GetComponent<CardProjectile>() != null && existing.GetComponent<ThrownCardTag>() != null)
        {
            if (layer >= 0 && existing.layer != layer) { existing.layer = layer; EditorUtility.SetDirty(existing); AssetDatabase.SaveAssets(); }
            return existing.GetComponent<CardProjectile>();
        }
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs")) AssetDatabase.CreateFolder("Assets", "Prefabs");
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "ThrownCard";
        go.transform.localScale = new Vector3(0.55f, 0.80f, 0.035f);
        if (layer >= 0) go.layer = layer;
        go.GetComponent<BoxCollider>().isTrigger = true;
        var rb = go.AddComponent<Rigidbody>();
        rb.useGravity = false; rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        go.AddComponent<CardProjectile>();
        go.AddComponent<ThrownCardTag>();
        var prefab = PrefabUtility.SaveAsPrefabAsset(go, CardPrefabPath);
        Object.DestroyImmediate(go);
        return prefab != null ? prefab.GetComponent<CardProjectile>() : null;
    }

    // GetComponent returns a "fake null" in the editor, so the null-coalescing operator can't add-if-missing
    static C Get<C>(GameObject go) where C : Component
    {
        if (go.TryGetComponent<C>(out var c)) { Undo.RecordObject(c, "Gameplay setup"); return c; }
        return Undo.AddComponent<C>(go);
    }

    static GameObject Child(Transform parent, string name)
    {
        var t = parent.Find(name);
        if (t != null) { Undo.RecordObject(t, "Gameplay setup"); return t.gameObject; }
        var go = new GameObject(name);
        Undo.RegisterCreatedObjectUndo(go, "Gameplay setup");
        go.transform.SetParent(parent, false);
        return go;
    }

    // World-space box around an object's mesh. Works on switched-off objects too (Renderer.bounds doesn't).
    static Bounds WorldBounds(Transform t)
    {
        var mb = t.GetComponent<MeshFilter>().sharedMesh.bounds;
        var b = new Bounds(t.TransformPoint(mb.center), Vector3.zero);
        for (int i = 0; i < 8; i++)
            b.Encapsulate(t.TransformPoint(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
        return b;
    }

    // A box collider that fits the object's own mesh (the FBX meshes keep their world-space shape in the mesh itself).
    static BoxCollider MeshBox(Transform t, float pad, bool trigger)
    {
        var mf = t.GetComponent<MeshFilter>();
        if (mf == null || mf.sharedMesh == null) return null;
        var bc = Get<BoxCollider>(t.gameObject);
        var b = mf.sharedMesh.bounds;
        bc.center = b.center;
        var s = b.size + Vector3.one * pad;
        bc.size = new Vector3(Mathf.Max(s.x, 0.02f), Mathf.Max(s.y, 0.02f), Mathf.Max(s.z, 0.02f));
        bc.isTrigger = trigger;
        return bc;
    }
}
