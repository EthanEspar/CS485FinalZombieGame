using System.Collections.Generic;
using UnityEngine;

/* Makes the slot machine screens play: reels spin, stop, and now and then land a win.
   Each theme's screen texture is a flipbook, 8 frames in a 4 x 2 sheet (painted by tools/texture_gen/slots/slot_art.py),
   and this script slides the texture across each screen material to show one frame at a time.
   Cheap by design: there is one material per theme (6 in all), shared by every machine of that theme, so the whole
   casino floor is animated by changing 6 numbers a few times a second. No extra draw calls, no per-machine scripts.
   Machines of one theme play in step; each theme runs on its own clock.
   It makes itself when a scene starts: nothing to add to the scene. */
public class SlotScreenAnimator : MonoBehaviour
{
    public const int Columns = 4, Rows = 2;
    // the frames of the sheet, left to right, top row first
    const int Rest0 = 0, SpinA = 1, SpinB = 2, Rest1 = 3, SpinC = 4, Rest2 = 5, Win = 6, BigWin = 7;
    static readonly int[] Spin = { SpinA, SpinB, SpinC };

    [Tooltip("Reel frames per second while spinning.")]
    public float spinRate = 14f;
    [Tooltip("Multiplies every pause. Higher = lazier machines.")]
    public float pace = 1f;

    static readonly int BaseMap = Shader.PropertyToID("_BaseMap");

    class Screen
    {
        public Material mat; public System.Random rnd;
        public int step; public float until, nextFlip; public int frame = -1, spinAt;
    }
    readonly List<Screen> _screens = new List<Screen>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Make()
    {
        if (FindAnyObjectByType<SlotScreenAnimator>() != null) return;
        var mats = FindScreens();
        if (mats.Count == 0) return;
        var go = new GameObject("Slot Screen Animator");
        go.AddComponent<SlotScreenAnimator>().Use(mats);
    }

    public static bool IsScreen(Material m) => m != null && m.name.Contains("SlotScreen_") && !m.name.Contains("Dead");

    /// The size and position of one frame on the sheet, for a material's texture scale and offset.
    public static Vector2 FrameScale => new Vector2(1f / Columns, 1f / Rows);
    public static Vector2 FrameOffset(int frame) => new Vector2((frame % Columns) / (float)Columns, 1f - (frame / Columns + 1) / (float)Rows);

    static List<Material> FindScreens()
    {
        var found = new List<Material>();
        foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Include))
            foreach (var m in r.sharedMaterials)
                if (IsScreen(m) && !found.Contains(m)) found.Add(m);
        return found;
    }

    void Use(List<Material> mats)
    {
        int i = 0;
        foreach (var m in mats)
        {
            var s = new Screen { mat = m, rnd = new System.Random(m.name.GetHashCode() + 17 * i++) };
            s.step = s.rnd.Next(0, 3) * 2;                              // themes start at different points
            s.until = Time.time + (float)s.rnd.NextDouble() * 3f;
            m.SetTextureScale(BaseMap, FrameScale);
            Show(s, s.step == 0 ? Rest0 : s.step == 2 ? Rest1 : Rest2);
            _screens.Add(s);
        }
    }

    void Show(Screen s, int frame)
    {
        if (s.frame == frame) return;
        s.frame = frame;
        s.mat.SetTextureOffset(BaseMap, FrameOffset(frame));
    }

    static float Range(Screen s, float a, float b) => a + (float)s.rnd.NextDouble() * (b - a);

    // One machine's loop:  rest - spin - rest - spin - result with a winning row - blink - BIG WIN - spin - (again)
    //   step 0 rest0   1 spin   2 rest1   3 spin   4 rest2 (short)   5 blink win   6 big win   7 win held   8 spin
    void Update()
    {
        float t = Time.time;
        foreach (var s in _screens)
        {
            bool spinning = s.step == 1 || s.step == 3 || s.step == 8;
            if (spinning && t >= s.nextFlip)
            {
                s.spinAt = (s.spinAt + 1 + s.rnd.Next(0, 2)) % Spin.Length;
                Show(s, Spin[s.spinAt]);
                s.nextFlip = t + 1f / Mathf.Max(1f, spinRate);
            }
            if (s.step == 5 && t >= s.nextFlip) { Show(s, s.frame == Win ? Rest2 : Win); s.nextFlip = t + 0.2f; }
            if (t < s.until) continue;

            s.step = (s.step + 1) % 9;
            switch (s.step)
            {
                case 0: Show(s, Rest0); s.until = t + Range(s, 2.5f, 6f) * pace; break;
                case 2: Show(s, Rest1); s.until = t + Range(s, 2.5f, 6f) * pace; break;
                case 1: case 3: case 8: s.until = t + Range(s, 0.9f, 1.5f); s.nextFlip = 0f; break;
                case 4: Show(s, Rest2); s.until = t + 0.35f; break;
                case 5: Show(s, Win); s.until = t + 1.4f; s.nextFlip = t + 0.2f; break;
                case 6: Show(s, BigWin); s.until = t + Range(s, 2f, 3f); break;
                case 7: Show(s, Win); s.until = t + Range(s, 1f, 2.5f) * pace; break;
            }
        }
    }

    // Leave the materials on the first frame, so the editor shows a normal screen after Play mode.
    void OnDestroy()
    {
        foreach (var s in _screens) if (s.mat != null) s.mat.SetTextureOffset(BaseMap, FrameOffset(Rest0));
    }
}
