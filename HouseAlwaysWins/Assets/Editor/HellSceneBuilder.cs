using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// Menu: House Always Wins > Build Lights + Hell FX
// Reads the marker empties that come in with the Blender FBX files and builds real Unity objects on them:
//   L_Warm / L_Hall / L_Cool / L_Pend _###     -> a working ceiling fixture: a shadow-casting downlight plus a soft bounce light
//   L_WarmFlk / L_HallFlk / L_CoolFlk / ...    -> the same, but faulty: it stutters now and then, and its panel dims with it
//   L_WarmOff / L_HallOff / L_CoolOff / L_DimOff -> a dead fixture: no light at all
//   L_Dim / L_Shelf / L_Prac                   -> small local lights (red emergency lamps, the bar shelves, the elevator car)
//   FX_Fire_## / FX_Smoke_## / FX_Embers_##    -> particle systems (+ a flickering light for fire)
//   FX_HoleLight_## / FX_LavaLight_##          -> sky light falling through a roof hole / low lava glow
//   C_PlayerClip*                              -> PlayerClip layer, hidden, with a collider
// It also builds the materials, the panoramic sky, fog, ambient light, reflection probes and the post-processing volume.
// Safe to run again after every re-import: it deletes what it made last time (everything named GEN_*) first.
public static class HellSceneBuilder
{
    const string GenFolder = "Assets/Art/Generated";

    // ---- Lighting tuning (one place to tweak) ----
    const float LightBoost = 1f;          // all fixture lights brighter or darker together
    const float BounceStrength = 0.5f;    // the soft fill under each working fixture (0 = off, harder contrast)
    const bool FixtureShadows = true;     // shadows from the ceiling fixtures and the roof holes
    const float FlickeringSlots = 0.06f;  // share of the lit slot machines whose screens stutter
    const float AmbientLevel = 1f;        // how dark the unlit corners are (raise it if the map is too dark to play)
    const float Exposure = 0.25f;         // overall brightness of the picture, in stops
    const float PerkGlow = 1.2f;          // the coloured light in front of each perk machine (0 = off)
    // ---- Performance (keeps a laptop cool) ----
    const float RenderScale = 0.8f;       // the 3D picture is drawn at this share of the window's size and scaled up. 1 = sharpest, lower = cooler
    const float ShadowDistance = 32f;     // metres from the camera that shadows are drawn
    // realism pass (Dec 5). Each one can be turned back down if the frame rate suffers.
    const bool Smaa = true;               // edge smoothing on the player's camera (cheap); false = jagged edges
    const float FsrSharpness = 0.6f;      // the picture is scaled up from the render scale with AMD FSR and sharpened this much (0 to 1)
    const int ShadowAtlas = 4096;         // shadow atlas for the 4 lights that cast shadows at once (2048 = blurrier shadows, a little cooler)
    const float AoStrength = 1.0f;        // ambient occlusion: the dark contact shading where things meet the floor and walls (was 0.4)
    const int ProbeResolution = 256;      // reflection detail on brass, chrome and glass (was 128)
    const float DecalDensity = 1f;        // scorch marks, stains, soot and leaks (0 = none, 2 = twice as many)

    static readonly Color Warm = new Color(1f, 0.80f, 0.58f);       // old tungsten-style casino downlights
    static readonly Color Cool = new Color(0.84f, 0.92f, 1f);       // back-of-house fluorescents
    static readonly Color Amber = new Color(1f, 0.62f, 0.30f);      // bar pendants and shelves
    static readonly Color SkyLight = new Color(1f, 0.52f, 0.34f);   // what comes down through the roof holes

    struct LightSpec
    {
        public bool down, byHeight, shadows, bounce, fire, faulty, off;
        public Color color; public float intensity, range, angle;
    }
    // A ceiling fixture shining down: intensity is "brightness of the pool on the floor", whatever the ceiling height.
    static LightSpec Down(Color c, float pool, float angle, bool faulty = false, bool bounce = true) =>
        new LightSpec { down = true, byHeight = true, shadows = true, bounce = bounce, faulty = faulty, color = c, intensity = pool, angle = angle };
    static LightSpec Small(Color c, float intensity, float range, bool fire = false, bool faulty = false) =>
        new LightSpec { color = c, intensity = intensity, range = range, fire = fire, faulty = faulty };
    static readonly LightSpec Dead = new LightSpec { off = true };

    static readonly Dictionary<string, LightSpec> Lights = new Dictionary<string, LightSpec>
    {
        { "L_Warm", Down(Warm, 0.9f, 118f) },             { "L_WarmFlk", Down(Warm, 0.9f, 118f, true) },   { "L_WarmOff", Dead },
        { "L_Hall", Down(Warm, 0.8f, 105f) },             { "L_HallFlk", Down(Warm, 0.8f, 105f, true) },   { "L_HallOff", Dead },
        { "L_Cool", Down(Cool, 0.85f, 128f) },            { "L_CoolFlk", Down(Cool, 0.85f, 128f, true) },  { "L_CoolOff", Dead },
        { "L_Pend", Down(Amber, 0.8f, 125f) },            { "L_PendFlk", Down(Amber, 0.8f, 125f, true) },
        { "L_Dim", Small(new Color(1f, 0.22f, 0.12f), 1.5f, 6f) }, { "L_DimFlk", Small(new Color(1f, 0.22f, 0.12f), 1.5f, 6f, false, true) }, { "L_DimOff", Dead },
        { "L_Shelf", Small(Amber, 0.9f, 4.5f) },
        { "L_Prac", Small(new Color(1f, 0.90f, 0.75f), 1.3f, 4.5f) },
        // the glow each perk machine throws in front of itself, in its own colour
        { "L_PerkRed", Small(new Color(1f, 0.22f, 0.14f), PerkGlow, 4.5f) },    { "L_PerkBlue", Small(new Color(0.30f, 0.66f, 1f), PerkGlow, 4.5f) },
        { "L_PerkWhite", Small(new Color(1f, 0.88f, 0.68f), PerkGlow, 4.5f) },  { "L_PerkGreen", Small(new Color(0.32f, 1f, 0.46f), PerkGlow, 4.5f) },
        { "FX_Fire", Small(new Color(1f, 0.45f, 0.12f), 1.9f, 5.5f, true) },
        { "FX_LavaLight", Small(new Color(1f, 0.32f, 0.06f), 1.0f, 4f, true) },
        { "FX_HoleLight", Down(SkyLight, 0.55f, 58f, false, false) },
    };

    [MenuItem("House Always Wins/Build Lights + Hell FX")]
    public static void Build()
    {
        if (!AssetDatabase.IsValidFolder(GenFolder)) AssetDatabase.CreateFolder("Assets/Art", "Generated");
        var dot = SoftDot();
        var addMat = ParticleMat(GenFolder + "/FX_Additive.mat", true, dot);                  // embers + sparks
        var fireTex = Flipbook(TexRoot + "FX/FX_FireFlipbook.png");                           // 8x8 looping flame
        var smokeTex = Flipbook(TexRoot + "FX/FX_SmokeFlipbook.png");                         // 8x8 puff, born -> gone
        var fireMat = ParticleMat(GenFolder + "/FX_Fire.mat", true, fireTex != null ? fireTex : dot);
        var smokeMat = ParticleMat(GenFolder + "/FX_Smoke.mat", false, smokeTex != null ? smokeTex : dot);
        bool flip = fireTex != null, smokeFlip = smokeTex != null;

        var all = new List<Transform>();
        foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            all.AddRange(root.GetComponentsInChildren<Transform>(true));

        // start clean: everything this tool made last time (GEN_* children, wherever a re-import left them)
        foreach (var t in all.ToArray())
            if (t != null && t.name.StartsWith("GEN_") && t.parent != null) Object.DestroyImmediate(t.gameObject);
        all.RemoveAll(t => t == null);
        Physics.SyncTransforms();

        var renderers = new List<Renderer>();
        foreach (var t in all) { var r = t.GetComponent<Renderer>(); if (r != null && !(r is ParticleSystemRenderer)) renderers.Add(r); }

        int lights = 0, fx = 0, clips = 0, dead = 0, faulty = 0;
        int clipLayer = LayerMask.NameToLayer("PlayerClip");
        int rayMask = clipLayer >= 0 ? ~(1 << clipLayer) : ~0;
        foreach (var t in all)
        {
            if (t == null) continue;
            string n = t.name;

            if (n.StartsWith("C_PlayerClip"))
            {
                if (clipLayer >= 0) t.gameObject.layer = clipLayer;
                var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                if (!t.GetComponent<Collider>())
                {
                    var mf = t.GetComponent<MeshFilter>();
                    if (mf) t.gameObject.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
                }
                clips++;
                continue;
            }

            if (n.EndsWith("_Clip"))   // invisible blockers that ship with gameplay pieces (e.g. G_Debris_Clip)
            {
                var mr = t.GetComponent<MeshRenderer>(); if (mr) mr.enabled = false;
                continue;
            }

            string[] p = n.Split('_');
            if (p.Length < 3) continue;
            string key = p[0] + "_" + p[1];
            bool isLight = Lights.ContainsKey(key);
            bool isFx = key == "FX_Fire" || key == "FX_Smoke" || key == "FX_Embers";
            if (!isLight && !isFx) continue;

            if (isLight)
            {
                var spec = Lights[key];
                if (spec.off) dead++;
                else { MakeLight(t, spec, p[1], p[2], renderers, rayMask); lights++; if (spec.faulty) faulty++; }
            }
            if (key == "FX_Fire") { MakeFire(t, fireMat, flip, addMat, smokeMat, smokeFlip); fx++; }
            if (key == "FX_Smoke") { MakeSmoke(t, smokeMat, smokeFlip, "GEN_Smoke", 1f); fx++; }
            if (key == "FX_Embers") { MakeEmbers(t, addMat); fx++; }
        }

        // Textured surfaces: the FBX material name -> a URP Lit material built from Assets/Art/Textures/<Folder>/
        var swaps = new Dictionary<string, Material>();
        var lava = SurfaceMaterial("Lava", "Lava", ".png", 4f, 1f, true);              // small tiling crust texture, drifts
        if (lava != null) swaps["Hell_Lava"] = lava;
        var glow = new List<Material>();
        // painted floors: every Assets/Art/Textures/<Name>/ folder holding <Name>_BaseColor.jpg (carpet/marble/wood -> char -> lava)
        foreach (var dir in AssetDatabase.GetSubFolders(TexRoot.TrimEnd('/')))
        {
            string floor = Path.GetFileName(dir);
            if (floor == "Lava" || AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{floor}_BaseColor.jpg") == null) continue;
            bool isWall = floor.StartsWith("Wall_");                                     // wall themes: color + normal only
            bool isSlot = floor.StartsWith("Slot") || floor.StartsWith("Perk");          // slot screens / toppers / LEDs / buttons, perk machine glass + reels
            bool hasEmission = AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{floor}_Emission.jpg") != null;
            bool isFloor = floor.EndsWith("_Burnt");                                     // painted lava floors pulse
            float emission = (isWall || !hasEmission) ? 0f : (isFloor ? 2.2f : 1.0f), smooth = isWall ? 0.15f : floor.StartsWith("Barrier_") ? 0.12f : floor.StartsWith("BJ_Felt") ? 0.05f : floor.StartsWith("BJ_Chips") ? 0.5f : floor == "Booth_Leather" ? 0.45f : floor == "Bar_Walnut" ? 0.55f : floor == "Bar_Bottles" ? 0.85f : 0.25f;   // raw wood + felt are matte
            if (isSlot)
            {
                // kept at or under the bloom threshold so screens read as lit, not glowing blobs
                emission = floor.StartsWith("SlotLED") ? 1.3f : floor.StartsWith("SlotButtons") ? 0.9f : floor.StartsWith("PerkScreen") ? 1.0f : 0.85f;
                smooth = floor.StartsWith("SlotLED") ? 0.5f : floor.StartsWith("PerkScreen") ? 0.88f : 0.8f;
            }
            // theater / showroom / speakeasy pass: dusty fabrics are matte, gilt has a little sheen,
            // the projected countdown stays under the bloom threshold
            if (floor == "Theater_Velvet") smooth = 0.08f;
            else if (floor == "Linen_Stained") smooth = 0.1f;
            else if (floor == "PoolFelt_Blood") smooth = 0.05f;
            else if (floor == "Gilt_Worn") smooth = 0.45f;
            else if (floor == "Speakeasy_Paintings") smooth = 0.35f;
            // speakers, Scene Shop, Receiving
            else if (floor == "Speaker_Grille") smooth = 0.35f;
            else if (floor == "Speaker_Tolex") smooth = 0.15f;
            else if (floor == "Plywood_Raw" || floor == "Lumber_Pine") smooth = 0.12f;
            else if (floor == "Pallet_Pine") smooth = 0.08f;
            else if (floor == "Cardboard_Wrap") smooth = 0.1f;
            // elevator: worn diamond-plate steel floor
            else if (floor == "Diamond_Plate") smooth = 0.4f;
            else if (floor.StartsWith("Screen_")) { smooth = 0.2f; emission = hasEmission ? 0.8f : 0f; }
            var m = SurfaceMaterial(floor, floor, ".jpg", emission, smooth, false);
            if (m != null) { swaps[floor] = m; if (isFloor) glow.Add(m); }
        }
        // solid cabinet materials for the slot machines (no textures)
        foreach (var kv in new Dictionary<string, (Color c, float metal, float smooth)>
        {
            { "Slot_Body", (new Color(0.012f, 0.012f, 0.014f), 0.25f, 0.8f) },
            { "Slot_Panel", (new Color(0.045f, 0.045f, 0.05f), 0.6f, 0.65f) },
            { "Slot_Chrome", (new Color(0.75f, 0.75f, 0.77f), 1f, 0.88f) },
            // old-school perk slot machines: chrome face, perk-coloured cabinet, lever ball
            { "Perk_Chrome", (new Color(0.8f, 0.8f, 0.82f), 1f, 0.9f) },
            { "PerkBody_juggernog", (new Color(0.32f, 0.025f, 0.02f), 0.3f, 0.75f) },
            { "PerkBody_speedCola", (new Color(0.025f, 0.09f, 0.32f), 0.3f, 0.75f) },
            { "PerkBody_doubleTap", (new Color(0.62f, 0.30f, 0.08f), 0.3f, 0.75f) },
            { "PerkBody_quickRev", (new Color(0.03f, 0.20f, 0.06f), 0.3f, 0.75f) },
            { "PerkBall_juggernog", (new Color(0.6f, 0.02f, 0.02f), 0f, 0.85f) },
            { "PerkBall_speedCola", (new Color(0.03f, 0.15f, 0.7f), 0f, 0.85f) },
            { "PerkBall_doubleTap", (new Color(0.6f, 0.02f, 0.02f), 0f, 0.85f) },
            { "PerkBall_quickRev", (new Color(0.05f, 0.5f, 0.1f), 0f, 0.85f) },
            // blackjack tables + stools
            { "BJ_Body", (new Color(0.015f, 0.013f, 0.013f), 0.2f, 0.7f) },
            { "Lever_Red", (new Color(0.7f, 0.03f, 0.025f), 0f, 0.85f) },     // the slot lever's ball
            { "BJ_Wood", (new Color(0.16f, 0.05f, 0.025f), 0f, 0.65f) },
            { "BJ_Rail", (new Color(0.02f, 0.018f, 0.017f), 0f, 0.45f) },
            { "BJ_Brass", (new Color(0.85f, 0.62f, 0.28f), 1f, 0.8f) },
            { "BJ_SeatRed", (new Color(0.28f, 0.02f, 0.02f), 0f, 0.55f) },
            { "BJ_Seat", (new Color(0.03f, 0.025f, 0.025f), 0f, 0.5f) },
            // bar furniture
            { "Bar_Iron", (new Color(0.03f, 0.03f, 0.032f), 0.8f, 0.5f) },
            { "Bar_ShadeRed", (new Color(0.42f, 0.02f, 0.02f), 0.1f, 0.75f) },
            // card room stanchion rope (soft velvet, no shine)
            { "Rope_Velvet", (new Color(0.36f, 0.015f, 0.02f), 0f, 0.2f) },
            // showroom centrepieces + speakeasy light fittings
            { "Candle_Wax", (new Color(0.82f, 0.78f, 0.66f), 0f, 0.35f) },
            { "Flower_Dead", (new Color(0.22f, 0.06f, 0.05f), 0f, 0.15f) },
            { "Leaf_Dead", (new Color(0.12f, 0.11f, 0.05f), 0f, 0.1f) },
            { "Fluoro_Housing", (new Color(0.55f, 0.55f, 0.52f), 0.3f, 0.5f) },
            // Receiving, Boiler Room, Scene Shop props
            { "Forklift_Orange", (new Color(0.62f, 0.20f, 0.02f), 0.2f, 0.55f) },
            { "Jack_Yellow", (new Color(0.75f, 0.55f, 0.02f), 0.2f, 0.55f) },
            { "Rubber_Black", (new Color(0.02f, 0.02f, 0.02f), 0f, 0.15f) },
            { "Steel_Bare", (new Color(0.42f, 0.42f, 0.43f), 0.9f, 0.65f) },
            { "Shrink_Wrap", (new Color(0.80f, 0.82f, 0.84f), 0f, 0.85f) },
            { "Boiler_Blue", (new Color(0.04f, 0.10f, 0.30f), 0.3f, 0.55f) },
            { "Tank_White", (new Color(0.70f, 0.69f, 0.65f), 0f, 0.45f) },
            { "Pipe_Insulated", (new Color(0.60f, 0.60f, 0.62f), 0.6f, 0.6f) },
            { "Valve_Red", (new Color(0.55f, 0.05f, 0.04f), 0.2f, 0.55f) },
            { "Galv_Duct", (new Color(0.50f, 0.51f, 0.52f), 0.7f, 0.55f) },
            { "Soot_Black", (new Color(0.02f, 0.018f, 0.016f), 0f, 0.05f) },
            { "Toolbox_Red", (new Color(0.50f, 0.04f, 0.03f), 0.4f, 0.6f) },
            { "Bin_Red", (new Color(0.55f, 0.06f, 0.04f), 0f, 0.45f) },
            { "Bin_Grey", (new Color(0.28f, 0.29f, 0.30f), 0.2f, 0.4f) },
            { "Tool_Yellow", (new Color(0.75f, 0.55f, 0.05f), 0f, 0.5f) },
            { "Tool_Blue", (new Color(0.05f, 0.18f, 0.45f), 0f, 0.5f) },
            { "Elevator_Metal", (new Color(0.10f, 0.11f, 0.12f), 0.6f, 0.5f) },
            // modern perk cabinets: gloss black housing, satin silver base
            { "Perk_Dark", (new Color(0.014f, 0.014f, 0.016f), 0.3f, 0.82f) },
            { "Perk_Shell", (new Color(0.58f, 0.59f, 0.62f), 0.75f, 0.68f) },
            // dead fixtures, dead signs, dead slot machines, quest props
            { "LightPanel_Off", (new Color(0.17f, 0.165f, 0.15f), 0f, 0.5f) },
            { "BarGlow_Dead", (new Color(0.12f, 0.09f, 0.06f), 0f, 0.55f) },
            { "Bulb_Dead", (new Color(0.10f, 0.09f, 0.08f), 0f, 0.6f) },
            { "Neon_Dead", (new Color(0.13f, 0.11f, 0.10f), 0f, 0.65f) },
            { "SlotScreen_Dead", (new Color(0.012f, 0.013f, 0.016f), 0f, 0.88f) },
            { "SlotTopper_Dead", (new Color(0.015f, 0.015f, 0.018f), 0f, 0.85f) },
            { "SlotLED_Dead", (new Color(0.03f, 0.03f, 0.032f), 0f, 0.5f) },
            { "SlotButtons_Dead", (new Color(0.06f, 0.06f, 0.065f), 0f, 0.5f) },
            { "Paper_Sign", (new Color(0.78f, 0.74f, 0.62f), 0f, 0.1f) },
            { "Poster_Glow", (new Color(0.30f, 0.16f, 0.08f), 0f, 0.3f) },                // the lightboxes are dead
            { "Popcorn_Machine_Glow", (new Color(0.42f, 0.36f, 0.14f), 0f, 0.6f) },
        })
            swaps[kv.Key] = SolidMaterial(kv.Key, kv.Value.c, kv.Value.metal, kv.Value.smooth);
        // Real surfaces for what used to be flat colour (Dec 6): FBX material -> (surface set, tint, smoothness, metres per
        // texture repeat). The sets are Assets/Art/Textures/Surfaces/<Set>/ (tools/texture_gen/gen_surfaces.py): colour detail
        // multiplied by the tint (so every material keeps its colour), a normal map, and metallic + smoothness. The map's UVs
        // for these materials are 1 unit per metre (Blender text block uv_surfaces). Missing textures leave the solid colour above.
        int surfaced = 0;
        foreach (var kv in new Dictionary<string, (string set, Color c, float smooth, float tile)>
        {
            { "Slot_Body", ("PlasticGloss", new Color(0.012f, 0.012f, 0.014f), 0.8f, 0.8f) },
            { "Slot_Panel", ("PaintWorn", new Color(0.045f, 0.045f, 0.05f), 0.65f, 0.8f) },
            { "Slot_Chrome", ("MetalPolished", new Color(0.75f, 0.75f, 0.77f), 0.9f, 0.6f) },
            { "Perk_Chrome", ("MetalPolished", new Color(0.8f, 0.8f, 0.82f), 0.92f, 0.6f) },
            { "PerkBody_juggernog", ("PaintWorn", new Color(0.32f, 0.025f, 0.02f), 0.8f, 1f) },
            { "PerkBody_speedCola", ("PaintWorn", new Color(0.025f, 0.09f, 0.32f), 0.8f, 1f) },
            { "PerkBody_doubleTap", ("PaintWorn", new Color(0.62f, 0.3f, 0.08f), 0.8f, 1f) },
            { "PerkBody_quickRev", ("PaintWorn", new Color(0.03f, 0.2f, 0.06f), 0.8f, 1f) },
            { "PerkBall_juggernog", ("PlasticGloss", new Color(0.6f, 0.02f, 0.02f), 0.9f, 0.3f) },
            { "PerkBall_speedCola", ("PlasticGloss", new Color(0.03f, 0.15f, 0.7f), 0.9f, 0.3f) },
            { "PerkBall_doubleTap", ("PlasticGloss", new Color(0.6f, 0.02f, 0.02f), 0.9f, 0.3f) },
            { "PerkBall_quickRev", ("PlasticGloss", new Color(0.05f, 0.5f, 0.1f), 0.9f, 0.3f) },
            { "BJ_Body", ("PlasticGloss", new Color(0.015f, 0.013f, 0.013f), 0.75f, 0.8f) },
            { "Lever_Red", ("PlasticGloss", new Color(0.7f, 0.03f, 0.025f), 0.9f, 0.3f) },
            { "BJ_Wood", ("WoodVarnish", new Color(0.16f, 0.05f, 0.025f), 0.75f, 1.2f) },
            { "BJ_Rail", ("Leather", new Color(0.02f, 0.018f, 0.017f), 0.5f, 0.4f) },
            { "BJ_Brass", ("MetalPolished", new Color(0.85f, 0.62f, 0.28f), 0.85f, 0.5f) },
            { "BJ_SeatRed", ("Leather", new Color(0.28f, 0.02f, 0.02f), 0.6f, 0.4f) },
            { "BJ_Seat", ("Leather", new Color(0.03f, 0.025f, 0.025f), 0.55f, 0.4f) },
            { "Bar_Iron", ("PaintWorn", new Color(0.03f, 0.03f, 0.032f), 0.5f, 1f) },
            { "Bar_ShadeRed", ("PaintWorn", new Color(0.42f, 0.02f, 0.02f), 0.75f, 0.6f) },
            { "Rope_Velvet", ("Fabric", new Color(0.36f, 0.015f, 0.02f), 0.25f, 0.3f) },
            { "Fluoro_Housing", ("PaintWorn", new Color(0.55f, 0.55f, 0.52f), 0.5f, 1f) },
            { "Forklift_Orange", ("PaintWorn", new Color(0.62f, 0.2f, 0.02f), 0.55f, 1f) },
            { "Jack_Yellow", ("PaintWorn", new Color(0.75f, 0.55f, 0.02f), 0.55f, 1f) },
            { "Rubber_Black", ("Rubber", new Color(0.02f, 0.02f, 0.02f), 0.25f, 0.4f) },
            { "Steel_Bare", ("MetalBrushed", new Color(0.62f, 0.62f, 0.63f), 0.7f, 0.8f) },
            { "Boiler_Blue", ("PaintWorn", new Color(0.04f, 0.1f, 0.3f), 0.55f, 1.2f) },
            { "Tank_White", ("PaintWorn", new Color(0.7f, 0.69f, 0.65f), 0.5f, 1.2f) },
            { "Pipe_Insulated", ("MetalBrushed", new Color(0.6f, 0.6f, 0.62f), 0.6f, 0.8f) },
            { "Valve_Red", ("PaintWorn", new Color(0.55f, 0.05f, 0.04f), 0.55f, 0.6f) },
            { "Galv_Duct", ("MetalBrushed", new Color(0.5f, 0.51f, 0.52f), 0.55f, 1f) },
            { "Toolbox_Red", ("PaintWorn", new Color(0.5f, 0.04f, 0.03f), 0.6f, 0.6f) },
            { "Bin_Red", ("PlasticGloss", new Color(0.55f, 0.06f, 0.04f), 0.45f, 0.8f) },
            { "Bin_Grey", ("PaintWorn", new Color(0.28f, 0.29f, 0.3f), 0.45f, 1f) },
            { "Tool_Yellow", ("PlasticGloss", new Color(0.75f, 0.55f, 0.05f), 0.55f, 0.4f) },
            { "Tool_Blue", ("PlasticGloss", new Color(0.05f, 0.18f, 0.45f), 0.55f, 0.4f) },
            { "Elevator_Metal", ("PaintWorn", new Color(0.1f, 0.11f, 0.12f), 0.55f, 1f) },
            { "Perk_Dark", ("PlasticGloss", new Color(0.014f, 0.014f, 0.016f), 0.85f, 0.8f) },
            { "Perk_Shell", ("MetalBrushed", new Color(0.58f, 0.59f, 0.62f), 0.7f, 0.8f) },
            { "Basalt_Rock", ("Rock", new Color(0.183f, 0.16f, 0.152f), 0.15f, 3f) },
            { "Boiler_Iron", ("IronCast", new Color(0.381f, 0.366f, 0.349f), 0.5f, 1f) },
            { "Brass", ("MetalPolished", new Color(0.906f, 0.798f, 0.485f), 0.85f, 0.5f) },
            { "Brick_Red", ("Brick", new Color(1f, 1f, 1f), 0.35f, 2f) },
            { "Ceiling_Concrete", ("Concrete", new Color(0.506f, 0.496f, 0.485f), 0.15f, 3f) },
            { "Ceiling_Ornate", ("Plaster", new Color(0.437f, 0.206f, 0.206f), 0.3f, 2.5f) },
            { "Ceiling_Theater", ("Plaster", new Color(0.293f, 0.221f, 0.235f), 0.2f, 2.5f) },
            { "Char_Black", ("Rock", new Color(0.143f, 0.123f, 0.112f), 0.05f, 2f) },
            { "Coal_Black", ("Rock", new Color(0.19f, 0.19f, 0.19f), 0.15f, 1f) },
            { "Coat_Fabric", ("Fabric", new Color(0.381f, 0.349f, 0.349f), 0.2f, 0.4f) },
            { "Concrete_Sidewalk", ("Concrete", new Color(0.68f, 0.665f, 0.65f), 0.2f, 3f) },
            { "Curb_Red", ("Concrete", new Color(0.767f, 0.272f, 0.248f), 0.25f, 2f) },
            { "Cushion_Red", ("Fabric", new Color(0.626f, 0.221f, 0.248f), 0.35f, 0.4f) },
            { "Debris_Brass", ("MetalPolished", new Color(0.798f, 0.68f, 0.41f), 0.75f, 0.5f) },
            { "Door_Frame_Mahogany", ("WoodVarnish", new Color(0.485f, 0.313f, 0.248f), 0.6f, 1.2f) },
            { "Door_Leaf_DarkWood", ("WoodVarnish", new Color(0.396f, 0.248f, 0.206f), 0.55f, 1.2f) },
            { "Door_Leather_Red", ("Leather", new Color(0.65f, 0.19f, 0.221f), 0.5f, 0.5f) },
            { "Drive_Asphalt", ("Asphalt", new Color(0.293f, 0.293f, 0.313f), 0.2f, 3f) },
            { "Elevator_Shaft_Concrete", ("Concrete", new Color(0.485f, 0.485f, 0.496f), 0.2f, 3f) },
            { "Felt_PoolTable_Green", ("Fabric", new Color(0.248f, 0.584f, 0.381f), 0.1f, 0.4f) },
            { "Hazard_Yellow", ("PaintWorn", new Color(0.931f, 0.827f, 0.248f), 0.45f, 1f) },
            { "Hell_Ground_Rock", ("Rock", new Color(0.272f, 0.19f, 0.19f), 0.2f, 5f) },
            { "Interior_Wall_Dark", ("Plaster", new Color(0.437f, 0.41f, 0.437f), 0.2f, 2.5f) },
            { "Light_Trim_Gold", ("MetalPolished", new Color(0.881f, 0.767f, 0.485f), 0.85f, 0.5f) },
            { "Marble_Floor", ("Marble", new Color(0.865f, 0.843f, 0.815f), 0.75f, 2.5f) },
            { "Metal_Panel", ("PaintWorn", new Color(0.461f, 0.485f, 0.461f), 0.5f, 1f) },
            { "Porcelain", ("PlasticGloss", new Color(0.964f, 0.964f, 0.955f), 0.9f, 0.5f) },
            { "Rebar_Rust", ("IronCast", new Color(0.566f, 0.366f, 0.248f), 0.35f, 0.5f) },
            { "Scenery_Flat_Paint", ("Plaster", new Color(0.626f, 0.566f, 0.701f), 0.2f, 2f) },
            { "Showroom_Pillar_Gold", ("MetalPolished", new Color(0.767f, 0.68f, 0.424f), 0.75f, 0.6f) },
            { "Sign_Panel_Dark", ("PaintWorn", new Color(0.248f, 0.221f, 0.248f), 0.3f, 1f) },
            { "Slot_Cabinet_Black", ("PlasticGloss", new Color(0.248f, 0.221f, 0.248f), 0.7f, 0.8f) },
            { "Speakeasy_Wallpaper_Green", ("Plaster", new Color(0.272f, 0.437f, 0.349f), 0.25f, 1.5f) },
            { "Stainless_Steel", ("MetalBrushed", new Color(0.809f, 0.815f, 0.821f), 0.8f, 0.8f) },
            { "Stairwell_Concrete", ("Concrete", new Color(0.584f, 0.584f, 0.584f), 0.2f, 3f) },
            { "Stall_Panel", ("PaintWorn", new Color(0.584f, 0.381f, 0.349f), 0.55f, 1f) },
            { "Stucco_Warm", ("Plaster", new Color(0.767f, 0.634f, 0.527f), 0.15f, 2f) },
            { "Tile_Bathroom_Wall", ("Tile", new Color(0.485f, 0.601f, 0.584f), 0.75f, 1.2f) },
            { "Tile_Kitchen_Wall", ("Tile", new Color(0.881f, 0.87f, 0.832f), 0.7f, 1.2f) },
            { "Velvet_Red", ("Fabric", new Color(0.584f, 0.152f, 0.221f), 0.2f, 0.4f) },
            { "Wood_Weathered", ("WoodVarnish", new Color(0.634f, 0.601f, 0.566f), 0.15f, 1.2f) },
            { "Zombie_Room_Wall", ("Plaster", new Color(0.381f, 0.293f, 0.272f), 0.15f, 2.5f) },
        })
        {
            var m = DetailMaterial(kv.Key, kv.Value.set, kv.Value.c, kv.Value.smooth, kv.Value.tile);
            if (m != null) { swaps[kv.Key] = m; surfaced++; }
        }
        // things that are lit from inside. Fixtures and signs sit a little over the bloom threshold so they read as
        // light sources; everything else stays under it.
        foreach (var kv in new Dictionary<string, (Color c, float glow)>
        {
            { "LightPanel_Warm", (new Color(1f, 0.80f, 0.55f), 2.3f) },
            { "LightPanel_Cool", (new Color(0.85f, 0.92f, 1f), 2.5f) },
            { "LightPanel_Dim", (new Color(1f, 0.25f, 0.12f), 1.7f) },
            { "Work_Light_Glow", (new Color(1f, 0.93f, 0.80f), 2.3f) },
            { "Downlight_Warm", (new Color(1f, 0.85f, 0.6f), 1.8f) },
            { "Neon_Sign_Orange", (new Color(1f, 0.45f, 0.1f), 2.0f) },
            { "Neon_Red", (new Color(1f, 0.1f, 0.05f), 1.9f) },
            { "Marquee_Bulb", (new Color(1f, 0.85f, 0.55f), 1.7f) },
            { "Carousel_Sign_Glow", (new Color(1f, 0.2f, 0.08f), 1.1f) },
            { "Projector_Window_Glow", (new Color(1f, 0.9f, 0.7f), 1.2f) },
            { "Vending_Glow", (new Color(0.9f, 0.2f, 0.2f), 0.9f) },
            { "Monitor_Glow", (new Color(0.3f, 1f, 0.5f), 0.7f) },
            { "Burner_Glow", (new Color(1f, 0.35f, 0.1f), 1.5f) },
            { "Bottle_Glow", (new Color(0.9f, 0.5f, 0.15f), 0.4f) },
            { "Spark_Glow", (new Color(1f, 0.7f, 0.3f), 2.6f) },
            { "Fuse_Glow", (new Color(0.3f, 0.72f, 1f), 1.1f) },          // the quest fuse's glass: lit, just under the bloom threshold
            // the light strips on the perk machines: real light sources, so a little over the bloom threshold
            { "PerkLED_juggernog", (new Color(1f, 0.20f, 0.12f), 1.7f) },
            { "PerkLED_deepImpact", (new Color(0.25f, 0.62f, 1f), 1.7f) },
            { "PerkLED_doubleTap", (new Color(1f, 0.55f, 0.12f), 1.6f) },
            { "PerkLED_quickRev", (new Color(0.28f, 1f, 0.44f), 1.6f) },
        })
            swaps[kv.Key] = GlowMaterial(kv.Key, kv.Value.c, kv.Value.glow);
        // The glass of the big ceiling lights is frosted: brighter where the tubes sit behind it, darker at the frame.
        var lens = Tex(TexRoot + "LightLens/LightLens_Emission.png");
        if (lens != null)
        {
            var glass = swaps["LightPanel_Warm"];
            glass.SetTexture("_EmissionMap", lens);
            glass.SetTexture("_BaseMap", lens);
            EditorUtility.SetDirty(glass);
        }
        int swapped = 0;
        foreach (var t in all)
        {
            if (t == null) continue;
            var r = t.GetComponent<Renderer>();
            if (r == null) continue;
            // Material assignments on an FBX model are stored per slot number. If the FBX's material slots
            // change in Blender, old assignments land on the wrong surfaces, so start from the imported
            // materials every time and assign by name again.
            if (!(r is ParticleSystemRenderer) && PrefabUtility.GetCorrespondingObjectFromSource(r) != null)
            {
                var so = new SerializedObject(r);
                var matsProp = so.FindProperty("m_Materials");
                if (matsProp != null && matsProp.prefabOverride) PrefabUtility.RevertPropertyOverride(matsProp, InteractionMode.AutomatedAction);
            }
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                if (mats[i] == null) continue;
                // the longest name that fits wins, so "SlotButtons_Dead" is not mistaken for "SlotButtons"
                Material pick = null; int len = 0;
                foreach (var kv in swaps)
                    if (kv.Key.Length > len && mats[i].name.StartsWith(kv.Key)) { pick = kv.Value; len = kv.Key.Length; }
                if (pick == null && mats[i].name.StartsWith("M_"))               // already swapped on an earlier run
                    foreach (var kv in swaps)
                        if (kv.Key.Length > len && mats[i].name.Substring(2).StartsWith(kv.Key)) { pick = kv.Value; len = kv.Key.Length; }
                if (pick != null && mats[i] != pick) { mats[i] = pick; changed = true; }
            }
            if (changed) { r.sharedMaterials = mats; swapped++; Keep(r); }
        }

        // Shadows: the building's walls, floors and ceilings are single sheets, so they have to block light from both
        // sides or it leaks through them. The light fittings themselves cast no shadows.
        foreach (var r in renderers)
        {
            if (r == null) continue;
            string rn = r.name;
            bool fitting = rn.StartsWith("E_Ceiling_Light") || rn.StartsWith("E_LightFlk") || rn.Contains("WorkLights") || rn.EndsWith("_Lights")
                        || rn.Contains("Fluoros") || rn.Contains("Pendant") || rn.Contains("PoolLamp") || rn.Contains("StringLights");
            bool shell = !fitting && rn.StartsWith("E_") && (rn.Contains("Ceiling") || rn.Contains("Walls") || rn.Contains("_Floor")
                        || rn.Contains("Carpet") || rn.Contains("Shaft") || rn.Contains("Roof") || rn.Contains("Facade_Wall"));
            var want = fitting ? ShadowCastingMode.Off : shell ? ShadowCastingMode.TwoSided : r.shadowCastingMode;
            if (r.shadowCastingMode != want) { r.shadowCastingMode = want; Keep(r); }
        }

        // A few of the lit slot machines stutter, and so do two neon signs.
        int stutter = 0;
        var byName = new Dictionary<string, Renderer>();
        foreach (var r in renderers) if (r != null && !byName.ContainsKey(r.name)) byName[r.name] = r;
        foreach (var r in renderers)
        {
            if (r == null || !r.name.StartsWith("E_GF_Slot_") || Hash01(r.name) >= FlickeringSlots) continue;
            bool lit = false;
            foreach (var m in r.sharedMaterials) if (m != null && m.name.Contains("SlotScreen_") && !m.name.Contains("Dead")) lit = true;
            if (!lit) continue;
            var f = Child(r.transform, "GEN_Flicker").AddComponent<FlickerLight>();
            f.mode = FlickerLight.Mode.Faulty; f.glowRenderers = new[] { r };
            f.calmSeconds = new Vector2(3f, 12f); f.dropoutChance = 0.35f;
            stutter++;
        }
        foreach (var group in new[] { new[] { "E_Bar_NeonSign", "E_Bar_NeonSign_Border" }, new[] { "E_Loop_Speakeasy_Sign" } })
        {
            var rs = new List<Renderer>();
            foreach (var n in group) if (byName.TryGetValue(n, out var r)) rs.Add(r);
            if (rs.Count == 0) continue;
            var f = Child(rs[0].transform, "GEN_Flicker").AddComponent<FlickerLight>();
            f.mode = FlickerLight.Mode.Faulty; f.glowRenderers = rs.ToArray();
            f.calmSeconds = new Vector2(4f, 14f); f.stutterSeconds = new Vector2(0.3f, 1.4f); f.dropoutChance = 0.3f;
            stutter++;
        }

        SetupAtmosphere(lava, glow.ToArray());
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        MapChangeWatcher.MarkDone(MapChangeWatcher.BuilderKey);
        string warn = clipLayer < 0 ? "  (No 'PlayerClip' layer found - add it in Tags and Layers and run again.)" : "";
        if (lava == null) warn += "  (Lava textures in Assets/Art/Textures/Lava were not found.)";
        Debug.Log($"[HellSceneBuilder] {swaps.Count} materials built ({surfaced} with real surfaces): {string.Join(", ", swaps.Keys)}");
        Debug.Log($"[HellSceneBuilder] {lights} lights ({faulty} faulty, {dead} dead fixtures left dark), {stutter} stuttering screens and signs, {fx} particle effects, {clips} clip objects, {swapped} textured meshes set up.{warn}");
    }

    const string TexRoot = "Assets/Art/Textures/";

    // Changes made by script to an object that came from an FBX only stick if Unity is told about them.
    static void Keep(Object o)
    {
        if (o != null && PrefabUtility.IsPartOfPrefabInstance(o)) PrefabUtility.RecordPrefabInstancePropertyModifications(o);
    }

    // The same number between 0 and 1 for the same name, every time (used to pick which things stutter).
    static float Hash01(string name)
    {
        uint h = 2166136261;
        foreach (char c in name) { h ^= c; h *= 16777619; }
        return (h % 10000) / 10000f;
    }

    static Material SolidMaterial(string name, Color color, float metallic, float smoothness)
    {
        string path = GenFolder + "/M_" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material DetailMaterial(string name, string set, Color tint, float smoothness, float metresPerTile)
    {
        string dir = TexRoot + "Surfaces/" + set + "/" + set;
        var baseMap = Tex(dir + "_BaseColor.png");
        var nrm = Tex(dir + "_Normal.png", normal: true);
        var ms = Tex(dir + "_MetallicSmoothness.png", linear: true);
        if (baseMap == null || nrm == null || ms == null) return null;
        string path = GenFolder + "/M_" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { mat = new Material(Shader.Find("Universal Render Pipeline/Lit")); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = Shader.Find("Universal Render Pipeline/Lit");
        mat.SetTexture("_BaseMap", baseMap);
        mat.SetColor("_BaseColor", tint);
        mat.SetTextureScale("_BaseMap", Vector2.one / Mathf.Max(0.05f, metresPerTile));   // one scale drives every map
        mat.SetTextureOffset("_BaseMap", Vector2.zero);
        mat.SetTexture("_BumpMap", nrm); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP");
        mat.SetTexture("_MetallicGlossMap", ms); mat.EnableKeyword("_METALLICSPECGLOSSMAP");
        mat.SetFloat("_SmoothnessTextureChannel", 0f);   // smoothness from the metallic map's alpha
        mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_Smoothness", smoothness);         // URP multiplies the map's alpha by this
        mat.SetColor("_EmissionColor", Color.black); mat.DisableKeyword("_EMISSION");
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material GlowMaterial(string name, Color color, float glow)
    {
        var mat = SolidMaterial(name, color * 0.6f, 0f, 0.5f);
        mat.SetColor("_EmissionColor", color * glow);
        mat.EnableKeyword("_EMISSION");
        mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Texture2D Tex(string p, bool normal = false, bool linear = false)
    {
        var imp = AssetImporter.GetAtPath(p) as TextureImporter;
        if (imp == null) return null;
        bool dirty = false;
        if (normal && imp.textureType != TextureImporterType.NormalMap) { imp.textureType = TextureImporterType.NormalMap; dirty = true; }
        if (linear && imp.sRGBTexture) { imp.sRGBTexture = false; dirty = true; }
        if (imp.maxTextureSize < 4096) { imp.maxTextureSize = 4096; dirty = true; }   // the painted floors are 3072 px wide
        if (dirty) imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
    }

    // Builds Assets/Art/Generated/M_<prefix>.mat from <prefix>_BaseColor / _Emission / _Normal (/ _MetallicSmoothness.png)
    static Material SurfaceMaterial(string folder, string prefix, string colorExt, float emission, float smoothness, bool smoothMap)
    {
        string dir = TexRoot + folder + "/" + prefix;
        var baseMap = Tex(dir + "_BaseColor" + colorExt);
        var emis = Tex(dir + "_Emission" + colorExt);
        var nrm = Tex(dir + "_Normal.png", normal: true) ?? Tex(dir + "_Normal.jpg", normal: true);
        var ms = smoothMap ? Tex(dir + "_MetallicSmoothness.png", linear: true) : null;
        if (baseMap == null || (emis == null && emission > 0f)) return null;

        string path = GenFolder + "/M_" + prefix + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetTexture("_BaseMap", baseMap);
        mat.SetColor("_BaseColor", Color.white);
        if (SlotScreenAnimator.IsScreen(mat) || prefix.StartsWith("SlotScreen_"))
        {
            // slot screens are 8-frame flipbooks: show the first frame (SlotScreenAnimator plays the rest in Play mode)
            mat.SetTextureScale("_BaseMap", SlotScreenAnimator.FrameScale);
            mat.SetTextureOffset("_BaseMap", SlotScreenAnimator.FrameOffset(0));
        }
        if (nrm != null) { mat.SetTexture("_BumpMap", nrm); mat.SetFloat("_BumpScale", 1f); mat.EnableKeyword("_NORMALMAP"); }
        if (ms != null) { mat.SetTexture("_MetallicGlossMap", ms); mat.EnableKeyword("_METALLICSPECGLOSSMAP"); }
        mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_Smoothness", ms != null ? 1f : smoothness);
        if (emis != null && emission > 0f)
        {
            mat.SetTexture("_EmissionMap", emis);
            mat.SetColor("_EmissionColor", Color.white * emission);   // HDR so the lava blooms
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        else
        {
            mat.SetColor("_EmissionColor", Color.black);
            mat.DisableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static GameObject Child(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = parent.position;
        go.transform.rotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        return go;
    }

    static void MakeLight(Transform t, LightSpec s, string kind, string number, List<Renderer> renderers, int rayMask)
    {
        var go = Child(t, "GEN_Light");
        var l = go.AddComponent<Light>();
        l.color = s.color; l.shadows = LightShadows.None;
        float intensity = s.intensity, height = 0f;
        Vector3 floor = t.position;

        if (s.down)
        {
            // how far down is the floor? The pool on the floor should look the same under a 4 m and a 12 m ceiling.
            bool sky = kind.StartsWith("HoleLight");
            float skip = sky ? 2.5f : 0.4f;                                      // sky lights sit above the roof boards: measure from below them
            height = sky ? 8f : 4.5f;
            if (Physics.Raycast(t.position + Vector3.down * skip, Vector3.down, out var hit, 30f, rayMask, QueryTriggerInteraction.Ignore))
                height = Mathf.Clamp(hit.distance + skip, 2.2f, 14f);
            floor = t.position + Vector3.down * height;
            l.type = LightType.Spot;
            go.transform.position = t.position + Vector3.down * 0.25f;          // just under the fixture
            // sky light comes in at a slant, a different way through each hole
            go.transform.rotation = sky ? Quaternion.Euler(74f, Hash01(t.name) * 360f, 0f) : Quaternion.Euler(90f, 0f, 0f);
            l.spotAngle = s.angle; l.innerSpotAngle = s.angle * (sky ? 0.55f : 0.4f);
            intensity = s.intensity * height * height * LightBoost;
            l.range = height + 5f;
            if (FixtureShadows && s.shadows) { l.shadows = LightShadows.Soft; l.shadowStrength = 0.92f; l.shadowNearPlane = 0.3f; }
        }
        else
        {
            l.type = LightType.Point; l.range = s.range;
        }
        l.intensity = intensity;

        FlickerLight flick = null;
        if (s.fire)
        {
            flick = go.AddComponent<FlickerLight>();
            flick.mode = FlickerLight.Mode.Fire; flick.baseIntensity = intensity; flick.amount = 0.28f; flick.speed = 4.5f;
        }
        else if (s.faulty)
        {
            flick = go.AddComponent<FlickerLight>();
            flick.mode = FlickerLight.Mode.Faulty; flick.baseIntensity = intensity;
            var glow = FixtureFor(t, kind, number, renderers);
            if (glow != null) flick.glowRenderers = new[] { glow };
        }

        // a soft, shadowless fill near the floor stands in for the light that bounces off the carpet
        if (s.down && s.bounce && BounceStrength > 0f)
        {
            var bgo = Child(t, "GEN_Bounce");
            bgo.transform.position = floor + Vector3.up * 1.1f;
            var b = bgo.AddComponent<Light>();
            b.type = LightType.Point; b.shadows = LightShadows.None;
            b.color = Color.Lerp(s.color, new Color(1f, 0.72f, 0.6f), 0.35f);
            b.intensity = BounceStrength * s.intensity * LightBoost;
            b.range = Mathf.Max(5f, height * 0.9f);
            if (flick != null)
            {
                var bf = bgo.AddComponent<FlickerLight>();
                bf.mode = flick.mode; bf.baseIntensity = b.intensity; bf.follow = flick;
            }
        }
    }

    // The lit part of a faulty fixture, so it can dim together with its light:
    // E_LightFlk_<Kind>_<number> for ceiling panels and work lights, the nearest pendant or pool lamp for L_PendFlk.
    static Renderer FixtureFor(Transform marker, string kind, string number, List<Renderer> renderers)
    {
        string wanted = "E_LightFlk_" + kind.Replace("Flk", "") + "_" + number;
        Renderer best = null; float bd = 2.0f;
        foreach (var r in renderers)
        {
            if (r == null) continue;
            if (r.name == wanted) return r;
            if (!r.name.Contains("Pendant") && !r.name.Contains("PoolLamp")) continue;
            float d = Vector3.Distance(r.bounds.ClosestPoint(marker.position), marker.position);
            if (d < bd) { bd = d; best = r; }
        }
        return best;
    }

    static ParticleSystem NewPS(Transform t, string name, Material mat)
    {
        var go = Child(t, name);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.renderMode = ParticleSystemRenderMode.Billboard;
        var main = ps.main;
        main.loop = true; main.prewarm = true; main.playOnAwake = true;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        return ps;
    }

    static Gradient Fade(Color a, Color b, float startAlpha)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(startAlpha, 0.15f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    // ---- Fire tuning (one place to tweak) ----
    const float FireRate = 3.5f;        // flame cards per second per fire
    const float FireAlpha = 0.5f;       // additive: lower = less blown-out core
    const float FireSize = 1.25f;       // average flame card size (m)

    static void Sheet(ParticleSystem ps, bool randomStart)
    {
        var ts = ps.textureSheetAnimation;
        ts.enabled = true;
        ts.mode = ParticleSystemAnimationMode.Grid;
        ts.numTilesX = 8; ts.numTilesY = 8;
        ts.animation = ParticleSystemAnimationType.WholeSheet;
        ts.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 1f));
        ts.cycleCount = 1;
        ts.startFrame = randomStart ? new ParticleSystem.MinMaxCurve(0f, 63f) : new ParticleSystem.MinMaxCurve(0f);
    }

    static Gradient FadeInOut(float peak, float inEnd, float outStart)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peak, inEnd), new GradientAlphaKey(peak, outStart), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    static void MakeFire(Transform t, Material mat, bool flipbook, Material sparkMat, Material smokeMat, bool smokeFlip)
    {
        if (!flipbook) { MakeFireLegacy(t, sparkMat); return; }
        // flames: a few big upright cards, each playing the looping flame sheet from a random frame
        var ps = NewPS(t, "GEN_Fire", mat);
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.VerticalBillboard;   // stays upright even when seen from above
        r.pivot = new Vector3(0f, 0.42f, 0f);                         // flame base sits on the emitter, not its middle
        r.maxParticleSize = 3f;
        var main = ps.main;
        main.duration = 2f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 2.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.03f, 0.12f);
        main.startSize = new ParticleSystem.MinMaxCurve(FireSize * 0.75f, FireSize * 1.25f);
        main.startRotation = new ParticleSystem.MinMaxCurve(-0.08f, 0.08f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.95f, 0.85f, FireAlpha), new Color(1f, 0.75f, 0.55f, FireAlpha));
        main.gravityModifier = 0f;
        main.maxParticles = 40;
        var em = ps.emission; em.rateOverTime = FireRate;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 4f; sh.radius = 0.3f; sh.rotation = new Vector3(-90f, 0f, 0f);
        var col = ps.colorOverLifetime; col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(FadeInOut(1f, 0.2f, 0.7f));
        var sol = ps.sizeOverLifetime; sol.enabled = true;
        var grow = new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(0.5f, 1.05f), new Keyframe(1f, 0.85f));
        sol.size = new ParticleSystem.MinMaxCurve(1f, grow);
        Sheet(ps, true);
        ps.Play();

        // sparks: tiny streaks thrown up out of the flames
        var sp = NewPS(t, "GEN_Sparks", sparkMat);
        var sr = sp.GetComponent<ParticleSystemRenderer>();
        sr.renderMode = ParticleSystemRenderMode.Stretch; sr.velocityScale = 0.06f; sr.lengthScale = 1.5f;
        var sm = sp.main;
        sm.duration = 2f;
        sm.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1.6f);
        sm.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.4f);
        sm.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.035f);
        sm.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.75f, 0.3f), new Color(1f, 0.4f, 0.08f));
        sm.gravityModifier = -0.1f;
        sm.maxParticles = 80;
        var sem = sp.emission; sem.rateOverTime = 9f;
        var ssh = sp.shape; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 20f; ssh.radius = 0.25f; ssh.rotation = new Vector3(-90f, 0f, 0f);
        var scol = sp.colorOverLifetime; scol.enabled = true;
        scol.color = new ParticleSystem.MinMaxGradient(Fade(Color.white, new Color(1f, 0.15f, 0.02f), 1f));
        var sn = sp.noise; sn.enabled = true; sn.strength = 0.9f; sn.frequency = 1.4f;
        sp.Play();

        // a thin smoke column rising off the top
        var smoke = MakeSmoke(t, smokeMat, smokeFlip, "GEN_FireSmoke", 0.55f);
        smoke.transform.localPosition = new Vector3(0f, FireSize * 0.9f, 0f);
    }

    static ParticleSystem MakeSmoke(Transform t, Material mat, bool flipbook, string name, float scale)
    {
        var ps = NewPS(t, name, mat);
        var main = ps.main;
        main.duration = 5f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(4f, 6.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.8f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.4f * scale, 2.6f * scale);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, 6.28f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.10f, 0.07f, 0.065f, 0.75f), new Color(0.2f, 0.12f, 0.1f, 0.6f));
        main.gravityModifier = -0.02f;
        main.maxParticles = 120;
        var em = ps.emission; em.rateOverTime = flipbook ? 3.5f : 8f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 14f; sh.radius = 0.6f * scale; sh.rotation = new Vector3(-90f, 0f, 0f);
        var col = ps.colorOverLifetime; col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(flipbook ? FadeInOut(1f, 0.08f, 0.6f) : Fade(Color.white, Color.white, 0.55f));
        var sol = ps.sizeOverLifetime; sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.0f));
        var rol = ps.rotationOverLifetime; rol.enabled = true; rol.z = new ParticleSystem.MinMaxCurve(-0.35f, 0.35f);
        var vel = ps.velocityOverLifetime; vel.enabled = true; vel.space = ParticleSystemSimulationSpace.World;
        vel.x = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f); vel.y = new ParticleSystem.MinMaxCurve(0f, 0f); vel.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);
        if (flipbook) Sheet(ps, false);
        ps.Play();
        return ps;
    }

    static void MakeFireLegacy(Transform t, Material mat)   // used only if the flipbook texture is missing
    {
        var ps = NewPS(t, "GEN_Fire", mat);
        var main = ps.main;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.0f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.45f, 1.0f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.55f, 0.12f), new Color(1f, 0.25f, 0.05f));
        main.gravityModifier = -0.15f;
        main.maxParticles = 250;
        var em = ps.emission; em.rateOverTime = 45f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 12f; sh.radius = 0.4f; sh.rotation = new Vector3(-90f, 0f, 0f);
        var col = ps.colorOverLifetime; col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(Fade(new Color(1f, 0.8f, 0.4f), new Color(0.6f, 0.05f, 0.02f), 1f));
        ps.Play();
    }

    static void MakeEmbers(Transform t, Material mat)
    {
        var ps = NewPS(t, "GEN_Embers", mat);
        var main = ps.main;
        main.duration = 3f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.5f, 4.5f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.09f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.6f, 0.15f), new Color(1f, 0.3f, 0.05f));
        main.gravityModifier = 0.12f; // drift down through the hole
        main.maxParticles = 200;
        var em = ps.emission; em.rateOverTime = 25f;
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(4f, 0.2f, 4f);
        var col = ps.colorOverLifetime; col.enabled = true;
        col.color = new ParticleSystem.MinMaxGradient(Fade(Color.white, new Color(1f, 0.2f, 0.05f), 1f));
        var noise = ps.noise; noise.enabled = true; noise.strength = 0.6f; noise.frequency = 0.6f;
        ps.Play();
    }

    static void SetupAtmosphere(Material lava, Material[] glow)
    {
        // --- sky: the painted panorama, seen through the roof holes and outside the front doors
        var sky = SkyMaterial();
        if (sky != null) RenderSettings.skybox = sky;

        // --- ambient: almost nothing. Rooms are dark where no light reaches, a touch brighter from above than from below.
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.075f, 0.055f, 0.048f) * AmbientLevel;
        RenderSettings.ambientEquatorColor = new Color(0.050f, 0.038f, 0.035f) * AmbientLevel;
        RenderSettings.ambientGroundColor = new Color(0.030f, 0.023f, 0.021f) * AmbientLevel;
        RenderSettings.reflectionIntensity = 1f;

        // --- smoke haze: thin and dark, so far ends of the big rooms sink into it
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.045f, 0.028f, 0.024f);
        RenderSettings.fogDensity = 0.011f;

        // --- the "sun": a dim glow from the burning horizon. It only matters outside and under the roof holes.
        foreach (var l in Object.FindObjectsByType<Light>())
            if (l.type == LightType.Directional)
            {
                l.color = new Color(1f, 0.5f, 0.32f); l.intensity = 0.2f;
                l.shadows = LightShadows.Soft; l.shadowStrength = 1f;
                l.transform.rotation = Quaternion.Euler(52f, -38f, 0f);
                RenderSettings.sun = l;
                EditorUtility.SetDirty(l);
            }

        foreach (var c in Object.FindObjectsByType<Camera>())
        {
            c.clearFlags = CameraClearFlags.Skybox;
            c.allowHDR = true;
            var data = c.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.renderShadows = true;
            data.antialiasing = Smaa ? AntialiasingMode.SubpixelMorphologicalAntiAliasing : AntialiasingMode.None;
            data.antialiasingQuality = AntialiasingQuality.High;
            EditorUtility.SetDirty(data); EditorUtility.SetDirty(c);
        }

        // --- post-processing: gentle. Only real light sources bloom, blacks stay black, a little grain.
        string path = GenFolder + "/HellVolumeProfile.asset";
        var prof = AssetDatabase.LoadAssetAtPath<VolumeProfile>(path);
        if (prof == null) { prof = ScriptableObject.CreateInstance<VolumeProfile>(); AssetDatabase.CreateAsset(prof, path); }
        var bloom = Get<Bloom>(prof);
        bloom.intensity.Override(0.32f); bloom.threshold.Override(1.15f); bloom.scatter.Override(0.62f);
        var vig = Get<Vignette>(prof);
        vig.intensity.Override(0.26f); vig.color.Override(Color.black); vig.smoothness.Override(0.45f);
        var ca = Get<ColorAdjustments>(prof);
        ca.contrast.Override(8f); ca.colorFilter.Override(new Color(1f, 0.96f, 0.92f)); ca.saturation.Override(-6f); ca.postExposure.Override(Exposure);
        var tm = Get<Tonemapping>(prof);
        tm.mode.Override(TonemappingMode.Neutral);   // keeps lava orange instead of washing it out
        var grain = Get<FilmGrain>(prof);
        grain.type.Override(FilmGrainLookup.Thin1); grain.intensity.Override(0.16f); grain.response.Override(0.8f);
        EditorUtility.SetDirty(prof);

        var vgo = GameObject.Find("GEN_HellVolume");
        if (vgo == null) vgo = new GameObject("GEN_HellVolume");
        var vol = vgo.GetComponent<Volume>();
        if (vol == null) vol = vgo.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.sharedProfile = prof;

        var anim = vgo.GetComponent<LavaAnimator>();
        if (anim == null) anim = vgo.AddComponent<LavaAnimator>();
        anim.lavaMaterial = lava;
        anim.glowMaterials = glow;

        BuildReflectionProbes();
        TuneRenderPipeline();
        BuildDecals();
    }

    // Assets/Art/Textures/Sky/HellSky_Panorama.jpg -> a Skybox/Panoramic material
    static Material SkyMaterial()
    {
        string tex = TexRoot + "Sky/HellSky_Panorama.jpg";
        var imp = AssetImporter.GetAtPath(tex) as TextureImporter;
        if (imp == null) { Debug.LogWarning("[HellSceneBuilder] Sky texture not found at " + tex + ": the sky was left as it is."); return null; }
        if (imp.maxTextureSize != 4096 || imp.wrapModeU != TextureWrapMode.Repeat || imp.wrapModeV != TextureWrapMode.Clamp || imp.textureShape != TextureImporterShape.Texture2D || imp.mipmapEnabled)
        {
            imp.textureType = TextureImporterType.Default; imp.textureShape = TextureImporterShape.Texture2D;
            imp.maxTextureSize = 4096; imp.wrapModeU = TextureWrapMode.Repeat; imp.wrapModeV = TextureWrapMode.Clamp;
            imp.mipmapEnabled = false; imp.sRGBTexture = true; imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
        }
        var shader = Shader.Find("Skybox/Panoramic");
        if (shader == null) { Debug.LogWarning("[HellSceneBuilder] Skybox/Panoramic shader not found."); return null; }
        string path = GenFolder + "/HellSky.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { mat = new Material(shader); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = shader;
        mat.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>(tex));
        mat.SetFloat("_Mapping", 1f);                       // latitude-longitude layout
        mat.EnableKeyword("_MAPPING_LATITUDE_LONGITUDE_LAYOUT"); mat.DisableKeyword("_MAPPING_6_FRAMES_LAYOUT");
        mat.SetFloat("_ImageType", 0f);                     // 360 degrees
        mat.SetFloat("_MirrorOnBack", 0f); mat.SetFloat("_Layout", 0f);
        mat.SetColor("_Tint", new Color(0.5f, 0.5f, 0.5f, 0.5f));
        mat.SetFloat("_Exposure", 1.0f);
        mat.SetFloat("_Rotation", 0f);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // One reflection probe per big room, so chrome, brass and glass pick up the room they are in instead of the sky.
    // They render once when the game starts (not every frame).
    static void BuildReflectionProbes()
    {
        var old = GameObject.Find("GEN_ReflectionProbes");
        if (old != null) Object.DestroyImmediate(old);
        var root = new GameObject("GEN_ReflectionProbes");
        // name, centre and size in Blender metres (x east, y north, z up)
        var rooms = new (string name, Vector3 c, Vector3 size)[]
        {
            ("Entrance", new Vector3(0f, 6f, 2.0f), new Vector3(40f, 14f, 8f)),
            ("GameFloor", new Vector3(0f, 23f, 0.5f), new Vector3(34f, 22f, 9f)),
            ("Bar", new Vector3(-24f, 25f, 0f), new Vector3(18f, 20f, 8f)),
            ("CardRoom", new Vector3(25f, 25f, 0f), new Vector3(20f, 20f, 8f)),
            ("Showroom", new Vector3(0f, 52f, 0.5f), new Vector3(34f, 30f, 9f)),
            ("TheaterFoyer", new Vector3(0f, 76f, -2.85f), new Vector3(26f, 13f, 7f)),
            ("Auditorium", new Vector3(0f, 100f, -0.85f), new Vector3(30f, 38f, 15f)),
            ("Storage", new Vector3(-24.2f, 43.2f, -0.4f), new Vector3(16.4f, 18.4f, 4.4f)),
            ("Kitchen", new Vector3(-27.5f, 67f, -0.4f), new Vector3(22f, 30f, 4.4f)),
            ("PropRoom", new Vector3(-24.9f, 95f, -0.4f), new Vector3(15f, 27f, 4.4f)),
            ("Dressing", new Vector3(28f, 97f, -4.5f), new Vector3(24f, 34f, 4.2f)),
            ("Speakeasy", new Vector3(30.3f, 66.2f, -2.4f), new Vector3(19f, 28.4f, 8.4f)),
            ("CoatRoom", new Vector3(27.6f, 43.2f, -0.4f), new Vector3(13.6f, 18.4f, 4.4f)),
        };
        foreach (var r in rooms)
        {
            var go = new GameObject("Probe_" + r.name);
            go.transform.SetParent(root.transform, false);
            go.transform.position = new Vector3(-r.c.x, r.c.z, -r.c.y);            // Blender -> Unity
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
            probe.resolution = ProbeResolution; probe.hdr = true;
            probe.size = new Vector3(r.size.x, r.size.z, r.size.y);
            probe.blendDistance = 2f; probe.nearClipPlane = 0.3f; probe.farClipPlane = 60f;
            probe.boxProjection = true; probe.intensity = 1f;        // reflections line up with the room's walls instead of floating
        }
        if (!QualitySettings.realtimeReflectionProbes) QualitySettings.realtimeReflectionProbes = true;
    }

    // The active URP asset: room for more shadow-casting lights, and make sure ambient occlusion is on.
    static void TuneRenderPipeline()
    {
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp == null) { Debug.LogWarning("[HellSceneBuilder] No URP asset is active: skipped the shadow settings."); return; }
        var so = new SerializedObject(urp);
        void Set(string prop, int v) { var p = so.FindProperty(prop); if (p != null && p.intValue != v) p.intValue = v; }
        void SetF(string prop, float v) { var p = so.FindProperty(prop); if (p != null) p.floatValue = v; }
        void SetB(string prop, bool v) { var p = so.FindProperty(prop); if (p != null) p.boolValue = v; }
        SetB("m_SupportsHDR", true);
        SetB("m_MainLightShadowsSupported", true);
        SetB("m_AdditionalLightShadowsSupported", true);
        SetB("m_SoftShadowsSupported", true);
        // Unity's own advice for a cooler-running URP project: a smaller shadow atlas, a shorter shadow distance,
        // cheaper soft shadows, one shadow cascade for the (dim) sun, and a render scale under 1.
        // AreaCuller limits how many lights cast shadows at once, so the smaller atlas still gives each a decent share.
        Set("m_AdditionalLightsShadowmapResolution", ShadowAtlas);
        Set("m_MainLightShadowmapResolution", 1024);
        Set("m_ShadowCascadeCount", 1);
        Set("m_SoftShadowQuality", 2);                       // Medium: softer, less blocky shadow edges
        Set("m_MSAA", 1);                                    // off (SMAA on the camera does the edges for much less)
        Set("m_ColorGradingMode", 1);                        // high dynamic range: lava and lamps roll off to colour, not flat white
        Set("m_UpscalingFilter", 3);                         // FSR: sharper than plain stretching when the render scale is under 1
        SetB("m_FsrOverrideSharpness", true);
        SetF("m_FsrSharpness", Mathf.Clamp01(FsrSharpness));
        SetF("m_ShadowDistance", ShadowDistance);
        SetF("m_RenderScale", Mathf.Clamp(RenderScale, 0.5f, 1f));
        so.ApplyModifiedProperties();

        var list = so.FindProperty("m_RendererDataList");
        if (list == null) return;
        for (int i = 0; i < list.arraySize; i++)
        {
            var data = list.GetArrayElementAtIndex(i).objectReferenceValue as ScriptableRendererData;
            if (data == null) continue;
            EnsureDecalFeature(data);
            foreach (var f in data.rendererFeatures)
            {
                if (f == null || f.GetType().Name != "ScreenSpaceAmbientOcclusion") continue;
                if (!f.isActive) f.SetActive(true);
                // ambient occlusion at half resolution with the fewest samples: nearly the same look for much less work
                var fso = new SerializedObject(f);
                var down = fso.FindProperty("m_Settings.Downsample"); if (down != null) down.boolValue = true;
                var samples = fso.FindProperty("m_Settings.Samples"); if (samples != null) samples.intValue = 2;         // Low
                var blur = fso.FindProperty("m_Settings.BlurQuality"); if (blur != null) blur.intValue = 2;               // Low
                // strong enough to see: with almost no ambient light, occlusion only shows if it also darkens direct light
                var ao = fso.FindProperty("m_Settings.Intensity"); if (ao != null) ao.floatValue = AoStrength;
                var rad = fso.FindProperty("m_Settings.Radius"); if (rad != null) rad.floatValue = 0.5f;
                var direct = fso.FindProperty("m_Settings.DirectLightingStrength"); if (direct != null) direct.floatValue = 0.55f;
                fso.ApplyModifiedProperties();
                EditorUtility.SetDirty(f); EditorUtility.SetDirty(data);
            }
        }
    }

    // The URP Decal feature on the renderer (screen-space: no extra depth pass on top of the one ambient occlusion already uses).
    static void EnsureDecalFeature(ScriptableRendererData data)
    {
        DecalRendererFeature feat = null;
        foreach (var f in data.rendererFeatures) if (f is DecalRendererFeature d) feat = d;
        if (feat == null)
        {
            feat = ScriptableObject.CreateInstance<DecalRendererFeature>();
            feat.name = "Decals";
            AssetDatabase.AddObjectToAsset(feat, data);
            AssetDatabase.SaveAssets();
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feat, out string _, out long id);
            var dso = new SerializedObject(data);
            var feats = dso.FindProperty("m_RendererFeatures");
            feats.arraySize++; feats.GetArrayElementAtIndex(feats.arraySize - 1).objectReferenceValue = feat;
            var map = dso.FindProperty("m_RendererFeatureMap");
            map.arraySize++; map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
            dso.ApplyModifiedProperties();
        }
        var fso = new SerializedObject(feat);
        fso.FindProperty("m_Settings.technique").intValue = 2;                       // Automatic, DBuffer, ScreenSpace
        fso.FindProperty("m_Settings.maxDrawDistance").floatValue = 40f;
        fso.FindProperty("m_Settings.screenSpaceSettings.normalBlend").intValue = 0; // Low
        fso.ApplyModifiedProperties();
        if (!feat.isActive) feat.SetActive(true);
        data.SetDirty();
        EditorUtility.SetDirty(feat); EditorUtility.SetDirty(data);
    }

    // Assets/Art/Textures/Decals/<name>.png (made by tools/texture_gen/gen_decals.py) -> a decal material
    static Material DecalMaterial(string texName)
    {
        string tp = TexRoot + "Decals/" + texName + ".png";
        var imp = AssetImporter.GetAtPath(tp) as TextureImporter;
        if (imp == null) return null;
        if (!imp.alphaIsTransparency || imp.wrapMode != TextureWrapMode.Clamp || imp.maxTextureSize != 2048 || !imp.sRGBTexture)
        {
            imp.alphaIsTransparency = true; imp.wrapMode = TextureWrapMode.Clamp; imp.maxTextureSize = 2048;
            imp.sRGBTexture = true; imp.mipmapEnabled = true;
            imp.SaveAndReimport();
        }
        var sh = Shader.Find("Shader Graphs/Decal");
        if (sh == null) return null;
        string path = GenFolder + "/M_" + texName + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null) { mat = new Material(sh); AssetDatabase.CreateAsset(mat, path); }
        mat.shader = sh;
        mat.SetTexture("Base_Map", AssetDatabase.LoadAssetAtPath<Texture2D>(tp));
        mat.SetFloat("Normal_Blend", 0f);           // colour only: keep the surface's own bumps
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // Wear and tear projected onto the map: scorch under every fire and soot up the wall behind it, old spills, blood and
    // grime scattered over the walkable floor, and water leaks running down from the ceilings. Same places every run.
    static void BuildDecals()
    {
        var old = GameObject.Find("GEN_Decals");
        if (old != null) Object.DestroyImmediate(old);
        if (Mathf.Approximately(DecalDensity, 0f)) return;
        var floorMat = DecalMaterial("Decal_Floor_Atlas");
        var wallMat = DecalMaterial("Decal_Wall_Atlas");
        if (floorMat == null || wallMat == null) { Debug.LogWarning("[HellSceneBuilder] Decal textures in " + TexRoot + "Decals were not found: no decals."); return; }
        var root = new GameObject("GEN_Decals");
        var rnd = new System.Random(1205);
        float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
        int mask = ~LayerMask.GetMask("Player", "PlayerClip", "Projectile", "Interact", "Ignore Raycast", "UI", "TransparentFX");
        var placed = new List<Vector3>();
        bool Clear(Vector3 p, float d) { foreach (var q in placed) if ((q - p).sqrMagnitude < d * d) return false; return true; }
        Vector2 Tile(int i) => new Vector2((i % 2) * 0.5f, i < 2 ? 0.5f : 0f);       // floor atlas: 0 scorch, 1 spill, 2 blood, 3 grime
        Quaternion Down() => Quaternion.LookRotation(Vector3.down, Quaternion.Euler(0f, R(0f, 360f), 0f) * Vector3.forward);
        void Make(string name, Material m, Vector3 pos, Quaternion rot, Vector3 size, Vector2 uvScale, Vector2 uvBias, float fade)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            go.transform.SetPositionAndRotation(pos, rot);
            var d = go.AddComponent<DecalProjector>();
            d.material = m; d.size = size; d.pivot = Vector3.zero;
            d.uvScale = uvScale; d.uvBias = uvBias; d.fadeFactor = fade;
            d.drawDistance = 30f; d.fadeScale = 0.85f;
            d.startAngleFade = 35f; d.endAngleFade = 65f;    // only surfaces facing the projector: no smears down the sides of props
        }
        bool IsWall(RaycastHit h) => Mathf.Abs(h.normal.y) < 0.25f && h.collider.name.Contains("Wall");
        int scorch = 0, soot = 0, stains = 0, leaks = 0;

        // 1. under and behind every fire
        foreach (var t in Object.FindObjectsByType<Transform>())
        {
            if (!t.name.StartsWith("FX_Fire")) continue;
            var hits = Physics.RaycastAll(t.position + Vector3.up * 0.6f, Vector3.down, 3f, mask, QueryTriggerInteraction.Ignore);
            if (hits.Length == 0) continue;
            var floor = hits[0];
            foreach (var h in hits) if (h.point.y < floor.point.y) floor = h;           // the floor, not the rubble the fire sits on
            float s = R(2.4f, 3.4f);
            Make("Scorch_" + t.name, floorMat, floor.point, Down(), new Vector3(s, s, 0.8f), new Vector2(0.5f, 0.5f), Tile(0), R(0.85f, 1f));
            placed.Add(floor.point); scorch++;
            RaycastHit best = default; float bestD = 2.4f; bool found = false;
            for (int k = 0; k < 12; k++)
            {
                var dir = Quaternion.Euler(0f, k * 30f, 0f) * Vector3.forward;
                if (Physics.Raycast(floor.point + Vector3.up * 1.2f, dir, out var w, bestD, mask, QueryTriggerInteraction.Ignore) && IsWall(w))
                { best = w; bestD = w.distance; found = true; }
            }
            if (!found) continue;
            float hgt = R(3f, 4f), wdt = R(1.5f, 2.1f);
            var n = new Vector3(best.normal.x, 0f, best.normal.z).normalized;
            Make("Soot_" + t.name, wallMat, new Vector3(best.point.x, floor.point.y + hgt * 0.5f - 0.15f, best.point.z), Quaternion.LookRotation(-n, Vector3.up),
                 new Vector3(wdt, hgt, 0.5f), new Vector2(0.5f, 1f), Vector2.zero, R(0.8f, 1f));
            soot++;
        }

        // 2. stains on the walkable floor, spread by area
        var tri = UnityEngine.AI.NavMesh.CalculateTriangulation();
        int triCount = tri.indices.Length / 3;
        if (triCount > 0)
        {
            var cum = new float[triCount]; float total = 0f;
            for (int i = 0; i < triCount; i++)
            {
                Vector3 a = tri.vertices[tri.indices[3 * i]], b = tri.vertices[tri.indices[3 * i + 1]], c = tri.vertices[tri.indices[3 * i + 2]];
                total += Vector3.Cross(b - a, c - a).magnitude * 0.5f; cum[i] = total;
            }
            Vector3 OnNavMesh()
            {
                int i = System.Array.BinarySearch(cum, R(0f, total)); if (i < 0) i = ~i; i = Mathf.Min(i, triCount - 1);
                Vector3 a = tri.vertices[tri.indices[3 * i]], b = tri.vertices[tri.indices[3 * i + 1]], c = tri.vertices[tri.indices[3 * i + 2]];
                float u = R(0f, 1f), v = R(0f, 1f); if (u + v > 1f) { u = 1f - u; v = 1f - v; }
                return a + (b - a) * u + (c - a) * v;
            }
            int want = Mathf.RoundToInt(total / 45f * DecalDensity);
            for (int tries = 0; stains < want && tries < want * 8; tries++)
            {
                var p = OnNavMesh();
                if (!Clear(p, 2.5f)) continue;
                if (!Physics.Raycast(p + Vector3.up * 0.5f, Vector3.down, out var hit, 1.5f, mask, QueryTriggerInteraction.Ignore) || hit.normal.y < 0.9f) continue;
                if (!Physics.Raycast(p + Vector3.up * 0.5f, Vector3.up, 15f, mask, QueryTriggerInteraction.Ignore)) continue;   // indoors only (the NavMesh also covers roofs)
                float roll = R(0f, 1f); int tile = roll < 0.4f ? 3 : roll < 0.72f ? 1 : 2;
                float s = tile == 3 ? R(1.6f, 2.6f) : tile == 1 ? R(1.4f, 2.6f) : R(1.4f, 2.4f);
                Make((tile == 3 ? "Grime_" : tile == 1 ? "Spill_" : "Blood_") + stains, floorMat, hit.point, Down(), new Vector3(s, s, 0.6f),
                     new Vector2(0.5f, 0.5f), Tile(tile), tile == 3 ? R(0.45f, 0.75f) : R(0.7f, 0.95f));
                placed.Add(p); stains++;
            }

            // 3. leaks running down the walls from the ceiling
            int wantLeaks = Mathf.RoundToInt(total / 90f * DecalDensity);
            for (int tries = 0; leaks < wantLeaks && tries < wantLeaks * 12; tries++)
            {
                var p = OnNavMesh();
                var dir = Quaternion.Euler(0f, R(0f, 360f), 0f) * Vector3.forward;
                if (!Physics.Raycast(p + Vector3.up * 1.5f, dir, out var w, 6f, mask, QueryTriggerInteraction.Ignore) || !IsWall(w)) continue;
                var n = new Vector3(w.normal.x, 0f, w.normal.z).normalized;
                var off = w.point + n * 0.3f;
                if (!Physics.Raycast(off, Vector3.up, out var ceil, 12f, mask, QueryTriggerInteraction.Ignore)) continue;
                float floorY = Physics.Raycast(off, Vector3.down, out var fl, 4f, mask, QueryTriggerInteraction.Ignore) ? fl.point.y : p.y;
                float room = ceil.point.y - floorY;
                if (room < 2.4f) continue;
                float hgt = Mathf.Min(R(2.2f, 3.4f), room - 0.3f), wdt = R(0.9f, 1.6f);
                var c = new Vector3(w.point.x, ceil.point.y - hgt * 0.5f - 0.02f, w.point.z);
                if (!Clear(c, 3f)) continue;
                Make("Leak_" + leaks, wallMat, c, Quaternion.LookRotation(-n, Vector3.up), new Vector3(wdt, hgt, 0.4f),
                     new Vector2(0.5f, 1f), new Vector2(0.5f, 0f), R(0.6f, 0.95f));
                placed.Add(c); leaks++;
            }
        }
        Debug.Log($"[HellSceneBuilder] Decals: {scorch} scorch marks, {soot} soot plumes, {stains} floor stains, {leaks} leaks.");
    }

    static T Get<T>(VolumeProfile p) where T : VolumeComponent
    {
        if (!p.TryGet(out T c))
        {
            c = p.Add<T>(true);
            c.name = typeof(T).Name;
            AssetDatabase.AddObjectToAsset(c, p);
        }
        c.active = true;
        return c;
    }

    static Texture2D SoftDot()
    {
        string path = GenFolder + "/FX_SoftDot.png";
        var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (existing != null) return existing;
        var tex = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(32f, 32f)) / 32f;
                float a = Mathf.Clamp01(1f - d); a = a * a * (3f - 2f * a);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        AssetDatabase.ImportAsset(path);
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        imp.alphaIsTransparency = true; imp.mipmapEnabled = true; imp.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Texture2D Flipbook(string path)
    {
        var imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return null;
        bool dirty = !imp.alphaIsTransparency || imp.wrapMode != TextureWrapMode.Clamp || imp.maxTextureSize != 2048 || !imp.mipmapEnabled;
        if (dirty)
        {
            imp.textureType = TextureImporterType.Default;
            imp.alphaSource = TextureImporterAlphaSource.FromInput;
            imp.alphaIsTransparency = true;
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = true;
            imp.maxTextureSize = 2048;
            imp.textureCompression = TextureImporterCompression.CompressedHQ;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    static Material ParticleMat(string path, bool additive, Texture2D tex)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetTexture("_BaseMap", tex);
        mat.SetColor("_BaseColor", Color.white);
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", additive ? 2f : 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
        if (mat.HasProperty("_SrcBlendAlpha")) mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        if (mat.HasProperty("_DstBlendAlpha")) mat.SetFloat("_DstBlendAlpha", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.renderQueue = (int)RenderQueue.Transparent;
        EditorUtility.SetDirty(mat);
        return mat;
    }
}
