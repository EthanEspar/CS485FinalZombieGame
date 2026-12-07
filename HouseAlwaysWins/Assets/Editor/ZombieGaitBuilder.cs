using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Builds the zombies' movement cycles on the dealer rig (54 bones, the Skeleton Ghost skeleton), Black Ops 3 style:
// 30 walk (14 arms down, 16 arms up), 25 run (13 / 12), 17 sprint (9 / 8) and 2 super sprint (1 / 1), 74 in all.
// Every cycle is generated here from its own settings, so each one moves differently: how low the hips sit, stride,
// foot lift or drag, a limp on one side, lean and hunch, sway and weave, head hang and tilt and twitch, and the arms
// (hanging, swinging, pumping, one arm dead, or reaching forward with clawing hands). The legs are solved with IK so the
// planted foot never slides; each clip records how fast its feet travel, and CasinoZombie plays it at the rate that
// matches the zombie's real speed.
//
// Menu: House Always Wins -> Build Zombie Gaits. Writes Assets/Art/ZombieAnims/Gaits/*.anim and
// Assets/Resources/ZombieGaitSet.asset, and gives the zombie Animator a MoveRate parameter for the Walk1 and Run states.
public static class ZombieGaitBuilder
{
    const string Folder = "Assets/Art/ZombieAnims/Gaits";
    const string SetPath = "Assets/Resources/ZombieGaitSet.asset";
    const string ControllerPath = "Assets/Skeleton_Ghost/Animations/Skeleton_Animator.controller";
    const string PrefabPath = "Assets/Prefabs/S3 (1).prefab";
    const float MetresPerUnit = 1.8f / 15.5f;      // the model is about 15.5 rig units tall and stands 1.8 m in the game

    static readonly (ZombieGaitSet.Tier tier, int down, int up, float speed)[] Counts =
    {
        // speed: the zombie's real speed for this tier (m/s, CasinoZombie.TierShare x the player's 4.5 x 0.88)
        (ZombieGaitSet.Tier.Walk, 14, 16, 1.98f),
        (ZombieGaitSet.Tier.Run, 13, 12, 2.69f),
        (ZombieGaitSet.Tier.Sprint, 9, 8, 3.17f),
        (ZombieGaitSet.Tier.SuperSprint, 1, 1, 3.96f),
    };

    // ------------------------------------------------------------------ the rig
    class Rig
    {
        public string[] names, paths; public int[] parent;
        public Vector3[] pos; public Quaternion[] rot;            // rest, in the mesh's own space
        public Vector3 jointsPos; public Quaternion jointsRot;    // the Animator's object ("Joints"), in mesh space
        public int Idx(string n) { int i = System.Array.IndexOf(names, n); if (i < 0) throw new System.Exception("No bone " + n); return i; }
    }

    static Rig ReadRig()
    {
        var go = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (go == null) throw new System.Exception("Missing " + PrefabPath);
        var smr = go.GetComponentInChildren<SkinnedMeshRenderer>(true);
        var joints = go.transform.Find("Joints");
        var bp = smr.sharedMesh.bindposes; int n = smr.bones.Length;
        var r = new Rig { names = new string[n], paths = new string[n], parent = new int[n], pos = new Vector3[n], rot = new Quaternion[n] };
        for (int i = 0; i < n; i++)
        {
            var b = smr.bones[i];
            r.names[i] = b.name;
            r.paths[i] = AnimationUtility.CalculateTransformPath(b, joints);
            var m = bp[i].inverse;
            r.pos[i] = m.GetColumn(3);
            r.rot[i] = m.rotation;
        }
        for (int i = 0; i < n; i++)
        {
            var p = smr.bones[i].parent; r.parent[i] = -1;
            for (int j = 0; j < n; j++) if (smr.bones[j] == p) r.parent[i] = j;
            if (r.parent[i] >= i) throw new System.Exception("Bone order: " + r.names[i] + " comes before its parent");
        }
        var jm = smr.transform.worldToLocalMatrix * joints.localToWorldMatrix;
        r.jointsPos = jm.GetColumn(3); r.jointsRot = jm.rotation;
        return r;
    }

    // ------------------------------------------------------------------ one cycle's settings
    class G
    {
        public string name; public ZombieGaitSet.Tier tier; public bool armsUp; public bool run;
        public float duty, drop, sFrac, width, lift, toeOff, kneeOut, turnL, turnR, cross;
        public float limp; public int limpSide;
        public float lean, sideLean, hunch, twist, headPitch, headRoll, headYaw, jitter, jitterSeed;
        public float sway, bob, weave, weavePhase, pelvisYaw, pelvisRoll, spineTwist;
        public float armBase, armSwing, armSpread, elbow, elbowSwing, wrist, curl, armLag;
        public int deadArm; public float lowArm;          // deadArm: side whose arm hangs limp; lowArm: arms-up, how much lower one arm is
        public float claw;                                 // arms up: alternating reach
        // filled in when built
        public float S, T, speed;
    }

    static float R(System.Random rng, float a, float b) => a + (float)rng.NextDouble() * (b - a);
    static bool Chance(System.Random rng, float p) => rng.NextDouble() < p;

    static G Make(ZombieGaitSet.Tier tier, bool armsUp, int index, System.Random rng)
    {
        var g = new G { tier = tier, armsUp = armsUp };
        g.name = "Zombie_" + tier + "_" + (armsUp ? "ArmsUp" : "ArmsDown") + "_" + (index + 1).ToString("00");
        g.run = tier != ZombieGaitSet.Tier.Walk;
        float k = tier == ZombieGaitSet.Tier.Walk ? 0f : tier == ZombieGaitSet.Tier.Run ? 0.4f : tier == ZombieGaitSet.Tier.Sprint ? 0.75f : 1f;

        g.duty = g.run ? R(rng, 0.42f - 0.12f * k, 0.46f - 0.12f * k) : R(rng, 0.58f, 0.68f);
        g.drop = g.run ? R(rng, 0.6f, 1.2f) : R(rng, 0.8f, 1.7f);
        g.sFrac = R(rng, 0.78f, 0.95f);
        g.width = R(rng, -0.05f, 0.35f);
        g.cross = Chance(rng, g.run ? 0.15f : 0.3f) ? R(rng, 0.1f, 0.35f) : 0f;            // feet landing towards the middle: a stagger
        g.lift = g.run ? R(rng, 0.9f + 0.9f * k, 1.5f + 1.0f * k) : (Chance(rng, 0.35f) ? R(rng, 0.15f, 0.35f) : R(rng, 0.4f, 1.0f));
        g.toeOff = g.run ? R(rng, 20f, 35f) : R(rng, 6f, 25f);
        g.kneeOut = R(rng, 0f, 0.6f);
        g.turnL = R(rng, -4f, 22f); g.turnR = R(rng, -4f, 22f);
        if (Chance(rng, g.run ? 0.12f : 0.35f)) { g.limp = R(rng, 0.4f, 1f); g.limpSide = Chance(rng, 0.5f) ? 1 : -1; }

        g.lean = g.run ? R(rng, 14f + 18f * k, 26f + 16f * k) : R(rng, 6f, 28f);
        g.sideLean = R(rng, -9f, 9f) * (g.run ? 0.5f : 1f);
        g.hunch = R(rng, 0f, g.run ? 10f : 18f);
        g.twist = R(rng, -10f, 10f);
        g.headPitch = R(rng, -18f, 22f);                   // + hangs forward, - thrown back
        g.headRoll = R(rng, -22f, 22f);
        g.headYaw = R(rng, -12f, 12f);
        g.jitter = Chance(rng, 0.5f) ? R(rng, 2f, 7f) : R(rng, 0f, 2f);
        g.jitterSeed = R(rng, 0f, 100f);

        g.sway = g.run ? R(rng, 0.08f, 0.25f) : R(rng, 0.15f, 0.5f);
        g.bob = g.run ? R(rng, 0.15f, 0.35f) : R(rng, 0.06f, 0.25f);
        g.weave = Chance(rng, g.run ? 0.2f : 0.45f) ? R(rng, 0.15f, 0.45f) : 0f;
        g.weavePhase = R(rng, 0f, 1f);
        g.pelvisYaw = R(rng, 4f, g.run ? 14f : 10f);
        g.pelvisRoll = R(rng, 2f, 7f);
        g.spineTwist = R(rng, 0.6f, 1.4f);

        if (!armsUp)
        {
            bool pump = g.run && Chance(rng, 0.65f + 0.3f * k);
            g.armBase = pump ? R(rng, -12f, 8f) : R(rng, -8f, 18f);
            g.armSwing = pump ? R(rng, 28f + 20f * k, 45f + 20f * k) : R(rng, 6f, 28f);
            g.armSpread = R(rng, 0.05f, 0.35f);
            g.elbow = pump ? R(rng, 55f, 95f) : R(rng, 8f, 45f);
            g.elbowSwing = pump ? R(rng, 5f, 20f) : R(rng, 0f, 12f);
            g.wrist = R(rng, 5f, 35f);
            g.curl = R(rng, 15f, 55f);
            g.armLag = pump ? R(rng, 0f, 0.04f) : R(rng, 0.02f, 0.12f);
            if (Chance(rng, g.run ? 0.15f : 0.3f)) g.deadArm = Chance(rng, 0.5f) ? 1 : -1;
        }
        else
        {
            g.armBase = g.run ? R(rng, 0f, 25f + 10f * k) : R(rng, -8f, 22f);     // elevation above level
            g.armSwing = g.run ? R(rng, 4f, 10f) : R(rng, 2f, 8f);                // bob with the steps
            g.claw = g.run ? R(rng, 8f + 15f * k, 18f + 18f * k) : (Chance(rng, 0.4f) ? R(rng, 4f, 14f) : 0f);
            g.armSpread = R(rng, 0.02f, 0.4f);
            g.elbow = R(rng, 5f, g.run ? 45f : 30f);
            g.elbowSwing = g.run ? R(rng, 10f, 30f) : R(rng, 0f, 10f);
            g.wrist = R(rng, 15f, 60f);
            g.curl = R(rng, 25f, 70f);
            g.armLag = R(rng, 0f, 0.05f);
            if (Chance(rng, 0.3f)) g.lowArm = R(rng, 12f, 40f) * (Chance(rng, 0.5f) ? 1 : -1);
        }
        return g;
    }

    // ------------------------------------------------------------------ the pose at one moment of the cycle
    static readonly Vector3 Up = Vector3.up, Fwd = Vector3.back, Left = Vector3.right;   // the model faces -Z, its left is +X

    class Solver
    {
        public Rig rig;
        public int pelvis, stomach, upper, chest, n1, n2, n3, head;
        public int[] thigh = new int[2], shin = new int[2], foot = new int[2], ball = new int[2], toe = new int[2];
        public int[] uarm = new int[2], farm = new int[2], hand = new int[2];
        public List<int[]>[] fingers = { new List<int[]>(), new List<int[]>() };
        public bool[][] thumb = new bool[2][];
        public float thighLen, shinLen, ankleY;

        public Solver(Rig r)
        {
            rig = r;
            pelvis = r.Idx("Main_Joint"); stomach = r.Idx("Stomach"); upper = r.Idx("Upper_Stomach"); chest = r.Idx("Chest");
            n1 = r.Idx("Neck1"); n2 = r.Idx("Neck2"); n3 = r.Idx("Neck3"); head = r.Idx("Neck4");
            string[,] legs = { { "Real_Left_Leg3", "Real_Left_Leg2", "Real_L_ANkie", "Real_L_Ball", "Real_L_Toe" },
                               { "REAL_R_Leg3", "REAL_R_Leg2", "REAL_R_Ankie", "REAL_R_Ball", "REAL_R_Toe" } };
            string[] side = { "L_", "R_" };
            for (int s = 0; s < 2; s++)
            {
                thigh[s] = r.Idx(legs[s, 0]); shin[s] = r.Idx(legs[s, 1]); foot[s] = r.Idx(legs[s, 2]); ball[s] = r.Idx(legs[s, 3]); toe[s] = r.Idx(legs[s, 4]);
                uarm[s] = r.Idx(side[s] + "Upper_Arm"); farm[s] = r.Idx(side[s] + "Forearm"); hand[s] = r.Idx(side[s] + "Fingers");
                var th = new List<bool>();
                for (int i = 0; i < r.names.Length; i++)
                {
                    if (r.parent[i] != hand[s]) continue;
                    var chain = new List<int> { i };
                    for (int j = i + 1; j < r.names.Length; j++) if (r.parent[j] == chain[chain.Count - 1]) chain.Add(j);
                    fingers[s].Add(chain.ToArray()); th.Add(r.names[i].ToLowerInvariant().Contains("thumb"));
                }
                thumb[s] = th.ToArray();
            }
            thighLen = (r.pos[shin[0]] - r.pos[thigh[0]]).magnitude;
            shinLen = (r.pos[foot[0]] - r.pos[shin[0]]).magnitude;
            ankleY = (r.pos[foot[0]].y + r.pos[foot[1]].y) * 0.5f;
            MarkSet();
        }

        public float HipY => (rig.pos[thigh[0]].y + rig.pos[thigh[1]].y) * 0.5f;

        // Widest step the legs can make with the hips this low.
        public float MaxStance(float drop)
        {
            float reach = 0.985f * (thighLen + shinLen), vert = HipY - drop - ankleY;
            return 2f * Mathf.Sqrt(Mathf.Max(0.01f, reach * reach - vert * vert));
        }

        static float Frac(float x) => x - Mathf.Floor(x);
        static float Smooth(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static Quaternion AA(float deg, Vector3 axis) => Quaternion.AngleAxis(deg, axis);
        static Vector3 Perp(Vector3 v, Vector3 to) { var p = v - to * Vector3.Dot(v, to); return p.sqrMagnitude < 1e-6f ? Vector3.zero : p.normalized; }

        // A twitch made of whole-cycle harmonics, so it loops.
        static float Twitch(float phi, float seed)
        {
            return 0.5f * Mathf.Sin(2f * Mathf.PI * (3f * phi + seed)) + 0.3f * Mathf.Sin(2f * Mathf.PI * (5f * phi + seed * 1.7f)) + 0.2f * Mathf.Sin(2f * Mathf.PI * (7f * phi + seed * 2.3f));
        }

        public void Pose(G g, float phi, Vector3[] P, Quaternion[] D)
        {
            int n = rig.names.Length;
            for (int i = 0; i < n; i++) D[i] = Quaternion.identity;
            float tau = 2f * Mathf.PI;
            float midL = g.duty * 0.5f;                                   // left foot's mid-stance (left strikes at phi 0, right at 0.5)

            // ---- pelvis
            float bobWave = Mathf.Cos(2f * tau * (phi - midL));          // + at each mid-stance
            float bob = (g.run ? -1f : 1f) * g.bob * bobWave - g.bob;      // never above the hips' set height (keeps the reach)
            if (g.limp > 0f)
            {
                float midLimp = g.limpSide > 0 ? midL : midL + 0.5f;
                bob -= g.limp * 0.45f * 0.5f * (1f + Mathf.Cos(tau * (phi - midLimp)));
            }
            float sway = g.sway * Mathf.Cos(tau * (phi - midL)) + g.weave * Mathf.Sin(tau * (phi + g.weavePhase));
            Vector3 pelvisPos = rig.pos[pelvis] + new Vector3(sway, -g.drop + bob, 0f);
            float yaw = g.pelvisYaw * Mathf.Cos(tau * phi);
            float roll = g.pelvisRoll * Mathf.Cos(tau * (phi - midL)) + (g.limp > 0f ? -g.limpSide * g.limp * 4f * (0.5f + 0.5f * Mathf.Cos(tau * (phi - (g.limpSide > 0 ? midL : midL + 0.5f)))) : 0f);
            D[pelvis] = AA(yaw, Up) * AA(roll, Fwd * -1f);              // roll about the forward axis: + lifts the left hip

            // ---- spine: lean, hunch, side lean, counter twist, the weave's roll
            float lean = g.lean + (g.run ? 3f : 2f) * Mathf.Cos(2f * tau * (phi - midL));
            float weaveRoll = g.weave * 14f * Mathf.Sin(tau * (phi + g.weavePhase + 0.08f));
            float[] share = { 0.4f, 0.35f, 0.25f }; int[] spine = { stomach, upper, chest };
            Quaternion prev = D[pelvis];
            for (int k = 0; k < 3; k++)
            {
                float pitch = lean * share[k] + (k == 2 ? g.hunch : 0f);
                float twist = (-yaw * g.spineTwist + g.twist) * share[k];
                float side = (g.sideLean + weaveRoll) * share[k] - roll * 0.5f * share[k];
                D[spine[k]] = AA(twist, Up) * AA(side, Vector3.forward) * AA(-pitch, Left) * prev;
                prev = D[spine[k]];
            }
            // ---- neck and head: look back up part of the lean, then hang, tilt and twitch
            float tw = g.jitter * Twitch(phi, g.jitterSeed);
            float headUp = lean * 0.55f + g.hunch * 0.6f;
            int[] neck = { n1, n2, n3, head }; float[] ns = { 0.25f, 0.25f, 0.25f, 0.25f };
            for (int k = 0; k < 4; k++)
            {
                float pitch = (headUp - g.headPitch) * ns[k] + (k == 3 ? tw : 0f) + (g.run ? 0f : 2f * Mathf.Cos(2f * tau * (phi - midL - 0.1f))) * ns[k];
                float rl = (g.headRoll + (k == 3 ? tw * 0.6f : 0f)) * ns[k];
                float yw = (g.headYaw + yaw * 0.6f) * ns[k];
                D[neck[k]] = AA(yw, Up) * AA(rl, Vector3.forward) * AA(pitch, Left) * prev;
                prev = D[neck[k]];
            }

            // positions down the trunk (needed for the hips)
            P[pelvis] = pelvisPos;
            Place(pelvis, P, D);

            // ---- legs
            for (int s = 0; s < 2; s++)
            {
                float sg = s == 0 ? 1f : -1f;                             // +1 left
                bool limping = g.limp > 0f && g.limpSide == (int)sg;
                float S = g.S * (limping ? 1f - 0.35f * g.limp : 1f);
                float duty = g.duty * S / g.S;
                float lift = g.lift * (limping ? 1f - 0.75f * g.limp : 1f);
                float pf = Frac(phi + (s == 0 ? 0f : 0.5f));
                Vector3 rest = rig.pos[foot[s]];
                float f, y = 0f, pitch;                                     // f: how far ahead of the rest spot the ankle is
                if (pf < duty)
                {
                    float u = pf / duty;
                    f = S * 0.5f - S * u;
                    pitch = -g.toeOff * Smooth(0.65f, 1f, u);             // heel comes up before the foot leaves
                    if (!g.run && u < 0.12f) pitch += 8f * (1f - u / 0.12f);   // heel first, toes lowering
                }
                else
                {
                    float v = (pf - duty) / (1f - duty);
                    float e = v - Mathf.Sin(tau * v) / tau;                 // slow at both ends
                    f = -S * 0.5f + S * e;
                    y = lift * Mathf.Pow(Mathf.Sin(Mathf.PI * Mathf.Pow(v, g.run ? 0.7f : 1f)), 0.9f);
                    float drag = limping ? 20f * g.limp : 0f;
                    pitch = Mathf.Lerp(-g.toeOff - drag, g.run ? 5f : 10f, Smooth(0.1f, 0.85f, v));
                }
                if (pitch < 0f)                                            // heel up, rolling over the ball
                {
                    float q = -pitch * Mathf.Deg2Rad;
                    y += 0.29f * Mathf.Cos(q) + 0.75f * Mathf.Sin(q) - 0.29f;
                }
                float lateral = sg * (g.width - g.cross) + g.weave * 0.35f * Mathf.Sin(tau * (phi + g.weavePhase));
                Vector3 A = new Vector3(rest.x + lateral, rest.y + y, rest.z) + Fwd * f;

                // two-bone IK, knee towards the front and a little out
                Vector3 H = P[thigh[s]];
                float a = thighLen, b = shinLen;
                Vector3 toA = A - H; float d = Mathf.Clamp(toA.magnitude, Mathf.Abs(a - b) + 0.01f, a + b - 0.01f);
                Vector3 u2 = toA.normalized;
                Vector3 pole = Perp((Fwd + Left * sg * g.kneeOut).normalized, u2);
                if (pole == Vector3.zero) pole = Perp(Fwd, u2);
                float cosA = Mathf.Clamp((a * a + d * d - b * b) / (2f * a * d), -1f, 1f);
                Vector3 K = H + u2 * (a * cosA) + pole * (a * Mathf.Sqrt(1f - cosA * cosA));
                Vector3 tdir = (K - H).normalized, sdir = ((H + u2 * d) - K).normalized;
                D[thigh[s]] = Frame(tdir, pole) * Quaternion.Inverse(Frame((rig.pos[shin[s]] - rig.pos[thigh[s]]).normalized, Fwd));
                D[shin[s]] = Frame(sdir, pole) * Quaternion.Inverse(Frame((rig.pos[foot[s]] - rig.pos[shin[s]]).normalized, Fwd));
                float turn = (s == 0 ? g.turnL : g.turnR) + (limping ? 12f * g.limp : 0f);
                D[foot[s]] = AA(-sg * turn, Up) * AA(pitch, Left);
                float toeBend = pitch < 0f && pf < duty ? pitch * 0.8f : 0f;   // the toes stay flat while the heel is up
                D[ball[s]] = AA(-toeBend, Left) * D[foot[s]];
                D[toe[s]] = D[ball[s]];
            }

            // ---- arms
            Quaternion C = D[chest];
            for (int s = 0; s < 2; s++)
            {
                float sg = s == 0 ? 1f : -1f;
                Vector3 outward = Left * sg;
                float armPhase = Frac(phi - (s == 0 ? 0.5f : 0f) - g.armLag);   // the left arm comes forward with the right leg
                float wave = Mathf.Cos(tau * armPhase);
                Vector3 du, df, dh;
                if (!g.armsUp)
                {
                    bool dead = g.deadArm == (int)sg;
                    float swing = dead ? g.armSwing * 0.6f + 6f : g.armSwing;
                    float th = (dead ? 2f : g.armBase) + swing * wave;
                    du = (Vector3.down * Mathf.Cos(th * Mathf.Deg2Rad) + Fwd * Mathf.Sin(th * Mathf.Deg2Rad) + outward * (g.armSpread + (dead ? 0.12f : 0f))).normalized;
                    float be = dead ? 4f : g.elbow + g.elbowSwing * Mathf.Max(0f, wave);
                    Vector3 bendTo = Perp(Fwd + Up * 0.15f, du); if (bendTo == Vector3.zero) bendTo = Perp(Up, du);
                    df = (du * Mathf.Cos(be * Mathf.Deg2Rad) + bendTo * Mathf.Sin(be * Mathf.Deg2Rad)).normalized;
                    Vector3 wristTo = Perp(-outward + Fwd * 0.5f, df); if (wristTo == Vector3.zero) wristTo = Perp(Fwd, df);
                    float wr = dead ? g.wrist * 1.3f : g.wrist;
                    dh = (df * Mathf.Cos(wr * Mathf.Deg2Rad) + wristTo * Mathf.Sin(wr * Mathf.Deg2Rad)).normalized;
                }
                else
                {
                    float el = g.armBase + g.armSwing * Mathf.Cos(2f * tau * (phi - midL)) + g.claw * wave + (g.lowArm * sg > 0f ? -Mathf.Abs(g.lowArm) : 0f);
                    float er = el * Mathf.Deg2Rad;
                    du = (Fwd * Mathf.Cos(er) + Up * Mathf.Sin(er) + outward * g.armSpread).normalized;
                    float be = g.elbow + g.elbowSwing * Mathf.Max(0f, -wave);           // pulls back and bends, then reaches
                    Vector3 bendTo = Perp(Vector3.down * 0.6f - outward * 0.4f, du); if (bendTo == Vector3.zero) bendTo = Perp(Vector3.down, du);
                    df = (du * Mathf.Cos(be * Mathf.Deg2Rad) + bendTo * Mathf.Sin(be * Mathf.Deg2Rad)).normalized;
                    Vector3 droop = Perp(Vector3.down, df); if (droop == Vector3.zero) droop = Perp(Fwd, df);
                    dh = (df * Mathf.Cos(g.wrist * Mathf.Deg2Rad) + droop * Mathf.Sin(g.wrist * Mathf.Deg2Rad)).normalized;
                }
                du = C * du; df = C * df; dh = C * dh;
                var restU = (rig.pos[farm[s]] - rig.pos[uarm[s]]).normalized;
                var restF = (rig.pos[hand[s]] - rig.pos[farm[s]]).normalized;
                var restH = (Center(fingers[s], thumb[s]) - rig.pos[hand[s]]).normalized;
                D[uarm[s]] = Quaternion.FromToRotation(restU, du);
                D[farm[s]] = Quaternion.FromToRotation(D[uarm[s]] * restF, df) * D[uarm[s]];
                D[hand[s]] = Quaternion.FromToRotation(D[farm[s]] * restH, dh) * D[farm[s]];
                // fingers curl towards the palm (palm down in the rest pose, fingers spread along Z)
                Vector3 axis = D[hand[s]] * Vector3.forward;
                float cl = g.curl + (g.armsUp ? 8f * wave : 0f);
                for (int c = 0; c < fingers[s].Count; c++)
                {
                    var chain = fingers[s][c]; float amt = thumb[s][c] ? 0.35f : 1f;
                    Quaternion q = D[hand[s]];
                    for (int j = 0; j < chain.Length; j++)
                    {
                        float ang = cl * amt * (j == 0 ? 0.8f : 1.1f);
                        q = AA(-sg * ang, axis) * q;
                        D[chain[j]] = q;
                    }
                }
            }

            // everything not set follows its parent rigidly
            for (int i = 0; i < n; i++)
                if (rig.parent[i] >= 0 && !isSet[i]) D[i] = D[rig.parent[i]];
            Place(pelvis, P, D);
        }

        public bool[] isSet;
        public void MarkSet()
        {
            isSet = new bool[rig.names.Length];
            for (int i = 0; i < isSet.Length; i++) isSet[i] = Set(i);
        }

        bool Set(int i)
        {
            if (i == pelvis || i == stomach || i == upper || i == chest || i == n1 || i == n2 || i == n3 || i == head) return true;
            for (int s = 0; s < 2; s++)
            {
                if (i == thigh[s] || i == shin[s] || i == foot[s] || i == ball[s] || i == toe[s] || i == uarm[s] || i == farm[s] || i == hand[s]) return true;
                foreach (var ch in fingers[s]) foreach (var j in ch) if (j == i) return true;
            }
            return false;
        }

        Vector3 Center(List<int[]> fs, bool[] th)
        {
            Vector3 c = Vector3.zero; int k = 0;
            for (int i = 0; i < fs.Count; i++) if (!th[i]) { c += rig.pos[fs[i][0]]; k++; }
            return k > 0 ? c / k : rig.pos[fs[0][0]];
        }

        static Quaternion Frame(Vector3 dir, Vector3 pole) => Quaternion.LookRotation(dir, Perp(pole, dir) == Vector3.zero ? Vector3.up : Perp(pole, dir));

        // Positions of every bone below the root, from the rotations (bones are rigid).
        void Place(int root, Vector3[] P, Quaternion[] D)
        {
            for (int i = 0; i < rig.names.Length; i++)
            {
                if (i == root) continue;
                int p = rig.parent[i]; if (p < 0) continue;
                P[i] = P[p] + D[p] * (rig.pos[i] - rig.pos[p]);
            }
        }
    }

    // ------------------------------------------------------------------ build
    [MenuItem("House Always Wins/Build Zombie Gaits")]
    public static void Build()
    {
        var rig = ReadRig();
        var solver = new Solver(rig);
        Directory.CreateDirectory(Folder);
        Directory.CreateDirectory("Assets/Resources");

        var list = new List<ZombieGaitSet.Gait>();
        var rng = new System.Random(48514);                     // fixed: building again gives the same 74 cycles
        foreach (var c in Counts)
            for (int arms = 0; arms < 2; arms++)
            {
                int count = arms == 0 ? c.down : c.up;
                for (int i = 0; i < count; i++)
                {
                    var g = Make(c.tier, arms == 1, i, rng);
                    float vTarget = c.speed / MetresPerUnit;    // rig units per second
                    g.S = g.sFrac * solver.MaxStance(g.drop + g.bob * 2f);
                    g.T = Mathf.Clamp(g.S / (g.duty * vTarget), 0.42f, 1.3f);
                    g.speed = g.S / (g.duty * g.T);
                    var clip = MakeClip(solver, g);
                    string path = Folder + "/" + g.name + ".anim";
                    var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
                    if (old != null) { EditorUtility.CopySerialized(clip, old); clip = old; }
                    else AssetDatabase.CreateAsset(clip, path);
                    list.Add(new ZombieGaitSet.Gait { name = g.name, tier = c.tier, armsUp = arms == 1, clip = clip, groundSpeed = g.speed, stepLength = g.speed * g.T * 0.5f });
                }
            }

        var set = AssetDatabase.LoadAssetAtPath<ZombieGaitSet>(SetPath);
        if (set == null) { set = ScriptableObject.CreateInstance<ZombieGaitSet>(); AssetDatabase.CreateAsset(set, SetPath); }
        foreach (var g in set.gaits) if (g != null && g.handMade) list.Add(g);         // keep the Blender ones
        set.gaits = list.ToArray();
        EditorUtility.SetDirty(set);

        WireController();
        AssetDatabase.SaveAssets();
        Debug.Log("[ZombieGaitBuilder] " + list.Count + " movement cycles in " + Folder + ".");
    }

    // ------------------------------------------------------------------ hand-made cycles from Blender
    // dealer_anim.blend (HouseAlwaysWins_Source) exports each Walk_/Run_/Sprint_/SuperSprint_ action to
    // Assets/Art/ZombieAnims/Blender/<name>.json: per frame, every bone's rotation from its rest pose and the hips'
    // position, already in the mesh's (Unity) space. This turns them into clips next to the JSON and lists them in the set.
    const string BlenderFolder = "Assets/Art/ZombieAnims/Blender";

#pragma warning disable 0649      // filled in by JsonUtility
    [System.Serializable]
    class Exported { public string name, tier; public bool armsUp; public float fps, groundSpeed; public int frames; public string[] bones; public float[] pelvis, rot, travel; }
#pragma warning restore 0649

    [MenuItem("House Always Wins/Import Blender Gaits")]
    public static void ImportBlender()
    {
        var rig = ReadRig();
        if (!Directory.Exists(BlenderFolder)) { Debug.LogWarning("[ZombieGaitBuilder] Nothing in " + BlenderFolder + ": export from dealer_anim.blend first."); return; }
        var made = new List<ZombieGaitSet.Gait>(); var log = new System.Text.StringBuilder();
        foreach (var file in Directory.GetFiles(BlenderFolder, "*.json"))
        {
            var e = JsonUtility.FromJson<Exported>(File.ReadAllText(file));
            if (e == null || e.frames < 2 || e.bones == null) { log.AppendLine(Path.GetFileName(file) + ": unreadable"); continue; }
            if (!System.Enum.TryParse<ZombieGaitSet.Tier>(e.tier, out var tier)) { log.AppendLine(e.name + ": name must start with Walk_, Run_, Sprint_ or SuperSprint_"); continue; }
            int n = rig.names.Length; var map = new int[e.bones.Length];
            for (int b = 0; b < e.bones.Length; b++) map[b] = System.Array.IndexOf(rig.names, e.bones[b]);
            float T = e.frames / Mathf.Max(1f, e.fps);
            var clip = ClipFromPoses(rig, e.name, T, e.frames, (f, P, D) =>
            {
                for (int i = 0; i < n; i++) D[i] = Quaternion.identity;
                for (int b = 0; b < e.bones.Length; b++)
                {
                    int i = map[b]; if (i < 0) continue;
                    int k = (b * e.frames + f) * 4;
                    D[i] = new Quaternion(e.rot[k + 1], e.rot[k + 2], e.rot[k + 3], e.rot[k + 0]);
                }
                int pel = System.Array.IndexOf(rig.names, "Main_Joint");
                P[pel] = new Vector3(e.pelvis[f * 3], e.pelvis[f * 3 + 1], e.pelvis[f * 3 + 2]);
                for (int i = 0; i < n; i++)
                {
                    if (i == pel) continue; int p = rig.parent[i]; if (p < 0) continue;
                    P[i] = P[p] + D[p] * (rig.pos[i] - rig.pos[p]);
                }
            });
            string path = BlenderFolder + "/" + e.name + ".anim";
            var old = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (old != null) { EditorUtility.CopySerialized(clip, old); clip = old; } else AssetDatabase.CreateAsset(clip, path);
            float speed = e.groundSpeed > 0.01f ? e.groundSpeed : 15f;
            var pace = Pace(e.travel, e.frames);
            made.Add(new ZombieGaitSet.Gait { name = e.name, tier = tier, armsUp = e.armsUp, clip = clip, groundSpeed = speed, stepLength = speed * T * 0.5f, handMade = true, pace = pace });
            log.AppendLine(e.name + ": " + tier + (e.armsUp ? " arms up" : " arms down") + ", " + e.frames + " frames, " + (speed * MetresPerUnit).ToString("F2") + " m/s on average"
                           + (pace != null ? ", moves at its own pace (slowest " + Mathf.Min(pace).ToString("F2") + "x, fastest " + Mathf.Max(pace).ToString("F2") + "x)" : ", steady speed"));
        }
        var set = AssetDatabase.LoadAssetAtPath<ZombieGaitSet>(SetPath);
        if (set == null) { set = ScriptableObject.CreateInstance<ZombieGaitSet>(); AssetDatabase.CreateAsset(set, SetPath); }
        var list = new List<ZombieGaitSet.Gait>();
        foreach (var g in set.gaits) if (g != null && !g.handMade) list.Add(g);
        list.AddRange(made);
        set.gaits = list.ToArray();
        EditorUtility.SetDirty(set);
        WireController();
        AssetDatabase.SaveAssets();
        Debug.Log("[ZombieGaitBuilder] Imported " + made.Count + " animation(s) from Blender:\n" + log);
    }

    // How fast the body moves on each frame, as a share of its average speed (from the root's in-place keys in Blender).
    // Slightly smoothed so the zombie doesn't jerk between frames. Null: no in-place travel was exported.
    static float[] Pace(float[] travel, int frames)
    {
        if (travel == null || travel.Length != frames + 1) return null;
        float total = travel[frames] - travel[0];
        if (total < 0.05f) return null;
        var v = new float[frames];
        for (int f = 0; f < frames; f++) v[f] = Mathf.Max(0f, travel[f + 1] - travel[f]);
        var p = new float[frames]; float mean = total / frames;
        for (int f = 0; f < frames; f++)
            p[f] = (0.25f * v[(f - 1 + frames) % frames] + 0.5f * v[f] + 0.25f * v[(f + 1) % frames]) / mean;
        return p;
    }

    // A looping clip from a pose for each frame (P: bone positions, D: rotations from the rest pose, both in mesh space).
    static AnimationClip ClipFromPoses(Rig rig, string name, float T, int frames, System.Action<int, Vector3[], Quaternion[]> pose)
    {
        int n = rig.names.Length;
        var P = new Vector3[n]; var D = new Quaternion[n];
        var curves = new List<Keyframe>[n * 7];
        for (int i = 0; i < curves.Length; i++) curves[i] = new List<Keyframe>(frames + 1);
        var last = new Quaternion[n];
        for (int f = 0; f <= frames; f++)
        {
            pose(f % frames, P, D);
            float t = T * f / frames;
            for (int i = 0; i < n; i++)
            {
                int p = rig.parent[i];
                Vector3 pp = p < 0 ? rig.jointsPos : P[p];
                Quaternion pr = p < 0 ? rig.jointsRot : D[p] * rig.rot[p];
                Vector3 lp = Quaternion.Inverse(pr) * (P[i] - pp);
                Quaternion lr = Quaternion.Inverse(pr) * (D[i] * rig.rot[i]);
                if (f > 0 && Quaternion.Dot(lr, last[i]) < 0f) lr = new Quaternion(-lr.x, -lr.y, -lr.z, -lr.w);
                last[i] = lr;
                curves[i * 7 + 0].Add(new Keyframe(t, lp.x)); curves[i * 7 + 1].Add(new Keyframe(t, lp.y)); curves[i * 7 + 2].Add(new Keyframe(t, lp.z));
                curves[i * 7 + 3].Add(new Keyframe(t, lr.x)); curves[i * 7 + 4].Add(new Keyframe(t, lr.y)); curves[i * 7 + 5].Add(new Keyframe(t, lr.z)); curves[i * 7 + 6].Add(new Keyframe(t, lr.w));
            }
        }
        return CurvesToClip(rig, name, T, frames, curves);
    }

    static AnimationClip CurvesToClip(Rig rig, string name, float T, int frames, List<Keyframe>[] curves)
    {
        int n = rig.names.Length;
        var clip = new AnimationClip { name = name, frameRate = 30f };
        string[] props = { "localPosition.x", "localPosition.y", "localPosition.z", "localRotation.x", "localRotation.y", "localRotation.z", "localRotation.w" };
        for (int i = 0; i < n; i++)
        {
            var q0 = new Quaternion(curves[i * 7 + 3][0].value, curves[i * 7 + 4][0].value, curves[i * 7 + 5][0].value, curves[i * 7 + 6][0].value);
            var qn = new Quaternion(curves[i * 7 + 3][frames].value, curves[i * 7 + 4][frames].value, curves[i * 7 + 5][frames].value, curves[i * 7 + 6][frames].value);
            float seam = Quaternion.Dot(q0, qn) >= 0f ? 1f : -1f;
            for (int c = 0; c < 7; c++)
            {
                var keys = curves[i * 7 + c].ToArray(); int m = keys.Length;
                float sg = c >= 3 ? seam : 1f;
                keys[m - 1].value = keys[0].value * sg;
                float dt = 2f * T / frames;
                for (int k = 0; k < m; k++)
                {
                    float va = k == 0 ? keys[m - 2].value * sg : keys[k - 1].value;
                    float vb = k == m - 1 ? keys[1].value * sg : keys[k + 1].value;
                    float slope = (vb - va) / dt; keys[k].inTangent = slope; keys[k].outTangent = slope;
                }
                clip.SetCurve(rig.paths[i], typeof(Transform), props[c], new AnimationCurve(keys));
            }
            var one = AnimationCurve.Constant(0f, T, 1f);
            clip.SetCurve(rig.paths[i], typeof(Transform), "localScale.x", one);
            clip.SetCurve(rig.paths[i], typeof(Transform), "localScale.y", one);
            clip.SetCurve(rig.paths[i], typeof(Transform), "localScale.z", one);
        }
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true; settings.stopTime = T;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }

    static AnimationClip MakeClip(Solver solver, G g)
    {
        var rig = solver.rig; int n = rig.names.Length;
        int frames = Mathf.Max(16, Mathf.RoundToInt(g.T * 30f));
        var P = new Vector3[n]; var D = new Quaternion[n];
        var curves = new List<Keyframe>[n * 7];
        for (int i = 0; i < curves.Length; i++) curves[i] = new List<Keyframe>(frames + 1);
        var last = new Quaternion[n];
        for (int f = 0; f <= frames; f++)
        {
            float phi = (float)f / frames, t = phi * g.T;
            solver.Pose(g, phi % 1f, P, D);
            for (int i = 0; i < n; i++)
            {
                int p = rig.parent[i];
                Vector3 pp = p < 0 ? rig.jointsPos : P[p];
                Quaternion pr = p < 0 ? rig.jointsRot : D[p] * rig.rot[p];
                Quaternion r = D[i] * rig.rot[i];
                Vector3 lp = Quaternion.Inverse(pr) * (P[i] - pp);
                Quaternion lr = Quaternion.Inverse(pr) * r;
                if (f > 0 && Quaternion.Dot(lr, last[i]) < 0f) lr = new Quaternion(-lr.x, -lr.y, -lr.z, -lr.w);
                last[i] = lr;
                curves[i * 7 + 0].Add(new Keyframe(t, lp.x)); curves[i * 7 + 1].Add(new Keyframe(t, lp.y)); curves[i * 7 + 2].Add(new Keyframe(t, lp.z));
                curves[i * 7 + 3].Add(new Keyframe(t, lr.x)); curves[i * 7 + 4].Add(new Keyframe(t, lr.y)); curves[i * 7 + 5].Add(new Keyframe(t, lr.z)); curves[i * 7 + 6].Add(new Keyframe(t, lr.w));
            }
        }
        var clip = new AnimationClip { name = g.name, frameRate = 30f };
        string[] props = { "localPosition.x", "localPosition.y", "localPosition.z", "localRotation.x", "localRotation.y", "localRotation.z", "localRotation.w" };
        for (int i = 0; i < n; i++)
        {
            // rotation: the last key is the first rotation again, possibly with the opposite sign (same rotation)
            var q0 = new Quaternion(curves[i * 7 + 3][0].value, curves[i * 7 + 4][0].value, curves[i * 7 + 5][0].value, curves[i * 7 + 6][0].value);
            var qn = new Quaternion(curves[i * 7 + 3][frames].value, curves[i * 7 + 4][frames].value, curves[i * 7 + 5][frames].value, curves[i * 7 + 6][frames].value);
            float seam = Quaternion.Dot(q0, qn) >= 0f ? 1f : -1f;
            for (int c = 0; c < 7; c++)
            {
                var keys = curves[i * 7 + c].ToArray();
                int m = keys.Length;
                float sg = c >= 3 ? seam : 1f;
                keys[m - 1].value = keys[0].value * sg;
                float dt = 2f * g.T / frames;
                for (int k = 0; k < m; k++)                      // smooth tangents that wrap around the loop
                {
                    float va = k == 0 ? keys[m - 2].value * sg : keys[k - 1].value;
                    float vb = k == m - 1 ? keys[1].value * sg : keys[k + 1].value;
                    float slope = (vb - va) / dt;
                    keys[k].inTangent = slope; keys[k].outTangent = slope;
                }
                clip.SetCurve(rig.paths[i], typeof(Transform), props[c], new AnimationCurve(keys));
            }
            var one = AnimationCurve.Constant(0f, g.T, 1f);
            clip.SetCurve(rig.paths[i], typeof(Transform), "localScale.x", one);
            clip.SetCurve(rig.paths[i], typeof(Transform), "localScale.y", one);
            clip.SetCurve(rig.paths[i], typeof(Transform), "localScale.z", one);
        }
        clip.EnsureQuaternionContinuity();
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true; settings.stopTime = g.T;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        return clip;
    }

    // The zombie Animator: a MoveRate parameter that sets how fast the Walk1 and Run states play.
    static void WireController()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null) { Debug.LogWarning("[ZombieGaitBuilder] No " + ControllerPath); return; }
        bool has = false;
        foreach (var p in ctrl.parameters) if (p.name == "MoveRate") has = true;
        if (!has) ctrl.AddParameter(new AnimatorControllerParameter { name = "MoveRate", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
        foreach (var layer in ctrl.layers)
            foreach (var s in layer.stateMachine.states)
                if (s.state.name == "Walk1" || s.state.name == "Run")
                {
                    s.state.speedParameter = "MoveRate"; s.state.speedParameterActive = true;
                    EditorUtility.SetDirty(s.state);
                }
        EditorUtility.SetDirty(ctrl);
    }
}
