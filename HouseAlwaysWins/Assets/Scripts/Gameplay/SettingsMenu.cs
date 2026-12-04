using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/* The pause and settings menu. Esc (or Options on a controller) opens and closes it; the game is paused while it is up.
     - field of view (60 to 110), mouse sensitivity and controller sensitivity sliders
     - sprint style: press once, or hold; controller look: normal or inverted; controller aim assist: on or off
     - a key or mouse button for every action: click the box, then press the key you want (Esc cancels).
       Choosing a key another action already uses swaps the two.
   The values live in GameSettings and are saved on the player's computer.

   On a controller: D-pad or left stick up and down picks a row, left and right moves a slider or flips a switch,
   Cross presses a button, Circle or Options closes the menu. The CONTROLS list then shows the controller's
   buttons, which are fixed (see GameSettings).

   Nothing has to be added to a scene: the menu makes itself when the game starts, and only does anything in a
   scene that has a FirstPersonController.

   Drawn with OnGUI like the rest of the HUD. Clicks are read from the Input System instead of OnGUI's own events,
   because this project has the old Input Manager switched off and OnGUI gets no clicks without it in a built game. */
public class SettingsMenu : MonoBehaviour
{
    static SettingsMenu instance;

    bool open;
    float timeScaleBefore = 1f;
    FirstPersonController player;
    float nextPlayerLook;

    int listening = -1, listenFrame;    // which action is waiting for a key, and the frame it started on
    bool waitForMouseUp;                // after a mouse button was bound: ignore the rest of that click
    int hot = -1;                       // the button or slider the mouse went down on
    Vector2 mouse;                      // in menu units (the menu is laid out 1080 units tall)
    bool mouseDown;

    // widget ids
    const int IdFov = 100, IdSens = 101, IdSprint = 102, IdResume = 103, IdReset = 104, IdPadSens = 105, IdInvert = 106, IdAssist = 107;   // binds are 0..ActionCount-1
    Rect panel, rFov, rSens, rPadSens, rSprint, rInvert, rAssist, rResume, rReset;

    // controller: the row that is picked, and the timing for holding a direction down
    static readonly int[] padOrder = { IdFov, IdSens, IdPadSens, IdSprint, IdInvert, IdAssist, IdResume, IdReset };
    int sel = IdResume;
    Vector2Int navHeld;
    float navNext;
    Rect[] rBind;
    float scale = 1f;

    GUIStyle sTitle, sHeader, sLabel, sValue, sButton, sHint;
    Texture2D tDim, tPanel, tLine, tBox, tBoxHover, tBoxDown, tTrack, tFill, tKnob;
    static readonly Color Gold = new Color(1f, 0.85f, 0.35f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { instance = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (instance != null) return;
        var go = new GameObject("Settings Menu (made at run time)");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<SettingsMenu>();
    }

    void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        if (open) { Time.timeScale = timeScaleBefore; AudioListener.pause = false; GameSettings.MenuOpen = false; open = false; }
    }

    void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        // a restart: never carry a pause over into the new game
        if (open) { open = false; GameSettings.MenuOpen = false; AudioListener.pause = false; }
        Time.timeScale = 1f;
        player = null; nextPlayerLook = 0f; listening = -1; hot = -1;
    }

    void Update()
    {
        if (player == null && Time.unscaledTime >= nextPlayerLook)
        {
            player = FindAnyObjectByType<FirstPersonController>();
            nextPlayerLook = Time.unscaledTime + 1f;
        }
        if (player == null) return;                     // not a gameplay scene
        GameSettings.Tick();                            // keyboard and mouse, or controller?

        // field of view, kept on the camera all the time so a restart or a new camera picks it up
        var cam = Camera.main;
        if (cam != null)
        {
            float v = GameSettings.VerticalFov;
            if (Mathf.Abs(cam.fieldOfView - v) > 0.01f) cam.fieldOfView = v;
        }

        var kb = Keyboard.current; var m = Mouse.current; var pad = Gamepad.current;
        bool esc = kb != null && kb.escapeKey.wasPressedThisFrame;
        bool options = pad != null && pad.startButton.wasPressedThisFrame;

        if (!open)
        {
            if (esc || options) { Open(); return; }
            // on a controller there is no click to take the mouse back with, so any face button does it
            if (Cursor.lockState != CursorLockMode.Locked && pad != null && Application.isFocused
                && (pad.buttonSouth.wasPressedThisFrame || pad.buttonWest.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame))
            {
                Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
                GameSettings.IgnoreClicksFrame = Time.frameCount;
            }
            // the mouse got away (alt-tab, or Esc in the Unity editor): a click takes it back, and doesn't throw a card
            if (Cursor.lockState != CursorLockMode.Locked && m != null && m.leftButton.wasPressedThisFrame && Application.isFocused)
            {
                Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
                GameSettings.IgnoreClicksFrame = Time.frameCount;
            }
            return;
        }

        // ---------------------------------------------------------------- the menu is up
        if (listening >= 0)
        {
            if (esc || options || (pad != null && pad.buttonEast.wasPressedThisFrame)) { listening = -1; return; }
            if (Time.frameCount > listenFrame && GameSettings.TryCapture(out var b))
            {
                GameSettings.Set((GameAction)listening, b);
                listening = -1;
                waitForMouseUp = b.mouse >= 0;
            }
            return;
        }
        if (esc || options) { Close(); return; }

        Layout();
        if (pad != null && GameSettings.UsingGamepad) { PadMenu(pad); return; }
        if (m == null) return;
        Vector2 p = m.position.ReadValue();
        mouse = new Vector2(p.x / scale, (Screen.height - p.y) / scale);
        mouseDown = m.leftButton.isPressed;
        if (waitForMouseUp)
        {
            if (!m.leftButton.isPressed && !m.rightButton.isPressed && !m.middleButton.isPressed) waitForMouseUp = false;
            return;
        }

        if (m.leftButton.wasPressedThisFrame) hot = WidgetAt(mouse);
        if (hot == IdFov && mouseDown) GameSettings.Fov = Mathf.Round(SliderValue(rFov, GameSettings.FovMin, GameSettings.FovMax));
        if (hot == IdSens && mouseDown) GameSettings.Sensitivity = Mathf.Round(SliderValue(rSens, GameSettings.SensMin, GameSettings.SensMax) * 10f) / 10f;
        if (hot == IdPadSens && mouseDown) GameSettings.PadSensitivity = Mathf.Round(SliderValue(rPadSens, GameSettings.PadSensMin, GameSettings.PadSensMax) * 10f) / 10f;
        if (m.leftButton.wasReleasedThisFrame)
        {
            int released = hot; hot = -1;
            if (released == IdFov || released == IdSens || released == IdPadSens) GameSettings.Save();
            else if (released >= 0 && WidgetAt(mouse) == released) Click(released);
        }
    }

    // ---------------------------------------------------------------- the menu on a controller
    void PadMenu(Gamepad pad)
    {
        hot = -1; waitForMouseUp = false;
        if (pad.buttonEast.wasPressedThisFrame) { Close(); return; }

        int at = System.Array.IndexOf(padOrder, sel);
        if (at < 0) { at = System.Array.IndexOf(padOrder, IdResume); sel = IdResume; }
        Vector2Int nav = Nav(pad);
        if (nav.y != 0)
        {
            // up and down the list. Resume and Reset sit side by side at the bottom, so they count as one row
            if (sel == IdReset) { if (nav.y < 0) sel = IdAssist; }
            else sel = padOrder[Mathf.Clamp(at + (nav.y > 0 ? 1 : -1), 0, padOrder.Length - 2)];
        }
        if (nav.x != 0)
        {
            if (sel == IdFov) GameSettings.Fov = Mathf.Round(GameSettings.Fov) + nav.x;
            else if (sel == IdSens) GameSettings.Sensitivity = Mathf.Round(GameSettings.Sensitivity * 2f + nav.x) / 2f;
            else if (sel == IdPadSens) GameSettings.PadSensitivity = Mathf.Round(GameSettings.PadSensitivity * 2f + nav.x) / 2f;
            else if (sel == IdSprint || sel == IdInvert || sel == IdAssist) Click(sel);
            else if (sel == IdResume && nav.x > 0) sel = IdReset;
            else if (sel == IdReset && nav.x < 0) sel = IdResume;
        }
        if (pad.buttonSouth.wasPressedThisFrame && (sel == IdSprint || sel == IdInvert || sel == IdAssist || sel == IdResume || sel == IdReset)) Click(sel);
    }

    // The D-pad or left stick as one step up, down, left or right. Holding it repeats, slowly at first.
    Vector2Int Nav(Gamepad pad)
    {
        Vector2 s = pad.leftStick.ReadValue();
        int x = (pad.dpad.right.isPressed || s.x > 0.6f ? 1 : 0) - (pad.dpad.left.isPressed || s.x < -0.6f ? 1 : 0);
        int y = (pad.dpad.down.isPressed || s.y < -0.6f ? 1 : 0) - (pad.dpad.up.isPressed || s.y > 0.6f ? 1 : 0);
        if (y != 0) x = 0;                               // one direction at a time
        var dir = new Vector2Int(x, y);
        if (dir == Vector2Int.zero) { navHeld = dir; return dir; }
        float now = Time.unscaledTime;
        if (dir != navHeld) { navHeld = dir; navNext = now + 0.4f; return dir; }
        if (now < navNext) return Vector2Int.zero;
        navNext = now + (x != 0 ? 0.05f : 0.14f);        // sliders run faster than the list
        return dir;
    }

    void Click(int id)
    {
        if (id == IdSprint) { GameSettings.HoldToSprint = !GameSettings.HoldToSprint; GameSettings.Save(); }
        else if (id == IdInvert) { GameSettings.InvertPadLook = !GameSettings.InvertPadLook; GameSettings.Save(); }
        else if (id == IdAssist) { GameSettings.AimAssist = !GameSettings.AimAssist; GameSettings.Save(); }
        else if (id == IdResume) Close();
        else if (id == IdReset) GameSettings.ResetToDefaults();
        else if (id < GameSettings.ActionCount) { listening = id; listenFrame = Time.frameCount; }
    }

    void Open()
    {
        open = true; GameSettings.MenuOpen = true;
        listening = -1; hot = -1; waitForMouseUp = false;
        sel = IdResume; navHeld = Vector2Int.zero;
        timeScaleBefore = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        AudioListener.pause = true;
        Cursor.lockState = CursorLockMode.None; Cursor.visible = true;
    }

    void Close()
    {
        open = false; GameSettings.MenuOpen = false;
        Time.timeScale = timeScaleBefore;
        AudioListener.pause = false;
        GameSettings.Save();
        Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false;
        GameSettings.IgnoreClicksFrame = Time.frameCount;
    }

    // ---------------------------------------------------------------- layout (shared by the mouse code and the drawing)
    void Layout()
    {
        int n = GameSettings.ActionCount;
        if (rBind == null || rBind.Length != n) rBind = new Rect[n];
        scale = Mathf.Max(0.4f, Screen.height / 1080f);
        float vw = Screen.width / scale, vh = Screen.height / scale;
        const float w = 660f, row = 42f, pad = 36f;
        float h = 96f + 6f * 46f + 58f + n * row + 26f + 56f + 44f;
        panel = new Rect((vw - w) * 0.5f, Mathf.Max(8f, (vh - h) * 0.5f), w, h);
        float x = panel.x + pad, right = panel.xMax - pad, y = panel.y + 96f;
        const float ctl = 300f;                                      // width of the control column
        rFov = new Rect(right - ctl, y + 6f, ctl - 70f, 30f); y += 46f;
        rSens = new Rect(right - ctl, y + 6f, ctl - 70f, 30f); y += 46f;
        rPadSens = new Rect(right - ctl, y + 6f, ctl - 70f, 30f); y += 46f;
        rSprint = new Rect(right - ctl, y + 3f, ctl, 36f); y += 46f;
        rInvert = new Rect(right - ctl, y + 3f, ctl, 36f); y += 46f;
        rAssist = new Rect(right - ctl, y + 3f, ctl, 36f); y += 46f;
        y += 58f;
        for (int i = 0; i < n; i++) { rBind[i] = new Rect(right - ctl, y + 3f, ctl, row - 8f); y += row; }
        y += 26f;
        float bw = (w - pad * 2f - 16f) * 0.5f;
        rResume = new Rect(x, y, bw, 50f);
        rReset = new Rect(x + bw + 16f, y, bw, 50f);
    }

    int WidgetAt(Vector2 p)
    {
        if (Grow(rFov, 8f).Contains(p)) return IdFov;
        if (Grow(rSens, 8f).Contains(p)) return IdSens;
        if (Grow(rPadSens, 8f).Contains(p)) return IdPadSens;
        if (rSprint.Contains(p)) return IdSprint;
        if (rInvert.Contains(p)) return IdInvert;
        if (rAssist.Contains(p)) return IdAssist;
        if (rResume.Contains(p)) return IdResume;
        if (rReset.Contains(p)) return IdReset;
        for (int i = 0; i < rBind.Length; i++) if (rBind[i].Contains(p)) return i;
        return -1;
    }

    static Rect Grow(Rect r, float by) => new Rect(r.x - by, r.y - by, r.width + by * 2f, r.height + by * 2f);

    float SliderValue(Rect r, float min, float max) => Mathf.Lerp(min, max, Mathf.InverseLerp(r.x + 8f, r.xMax - 8f, mouse.x));

    // ---------------------------------------------------------------- drawing
    void OnGUI()
    {
        if (!open || Event.current.type != EventType.Repaint) return;
        BuildStyles();
        Layout();
        GUI.depth = -1000;                                           // in front of the HUD
        var oldMatrix = GUI.matrix;
        GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

        GUI.DrawTexture(new Rect(0f, 0f, Screen.width / scale, Screen.height / scale), tDim);
        GUI.DrawTexture(panel, tPanel);
        GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, 4f), tLine);

        float x = panel.x + 36f, labelW = panel.width - 72f;
        GUI.Label(new Rect(panel.x, panel.y + 22f, panel.width, 56f), "PAUSED", sTitle);

        Row(rFov, "Field of view");
        Slider(rFov, IdFov, GameSettings.Fov, GameSettings.FovMin, GameSettings.FovMax, GameSettings.Fov.ToString("0"));
        Row(rSens, "Mouse sensitivity");
        Slider(rSens, IdSens, GameSettings.Sensitivity, GameSettings.SensMin, GameSettings.SensMax, GameSettings.Sensitivity.ToString("0.0"));
        Row(rPadSens, "Controller sensitivity");
        Slider(rPadSens, IdPadSens, GameSettings.PadSensitivity, GameSettings.PadSensMin, GameSettings.PadSensMax, GameSettings.PadSensitivity.ToString("0.0"));
        Row(rSprint, "Sprint");
        Button(rSprint, IdSprint, GameSettings.HoldToSprint ? "Hold" : "Press once", false);
        Row(rInvert, "Controller look");
        Button(rInvert, IdInvert, GameSettings.InvertPadLook ? "Inverted" : "Normal", false);
        Row(rAssist, "Controller aim assist");
        Button(rAssist, IdAssist, GameSettings.AimAssist ? "On" : "Off", false);

        bool onPad = PadMode;
        float hy = rAssist.yMax + 22f;
        GUI.Label(new Rect(x, hy, labelW, 30f), onPad ? "CONTROLLER" : "CONTROLS", sHeader);
        GUI.DrawTexture(new Rect(x, hy + 32f, labelW, 1f), tTrack);
        if (onPad)
        {
            // the controller's layout is fixed, so this is a list to read
            PadRow(0, "Move", "Left Stick");
            PadRow(1, "Look", "Right Stick");
            PadRow(2, GameSettings.Label(GameAction.Sprint), GameSettings.PadName(GameAction.Sprint));
            PadRow(3, GameSettings.Label(GameAction.Jump), GameSettings.PadName(GameAction.Jump));
            PadRow(4, GameSettings.Label(GameAction.Crouch), GameSettings.PadName(GameAction.Crouch));
            PadRow(5, GameSettings.Label(GameAction.Interact), GameSettings.PadName(GameAction.Interact));
            PadRow(6, GameSettings.Label(GameAction.Throw), GameSettings.PadName(GameAction.Throw));
            PadRow(7, "Pause", GameSettings.PadPauseName);
        }
        else
            for (int i = 0; i < rBind.Length; i++)
            {
                Row(rBind[i], GameSettings.Label((GameAction)i));
                bool waiting = listening == i;
                Button(rBind[i], i, waiting ? "Press a key..." : GameSettings.Name((GameAction)i), waiting);
            }

        Button(rResume, IdResume, "Resume", false);
        Button(rReset, IdReset, "Reset to defaults", false);
        string hint = onPad ? "D-pad or left stick: pick and change.  " + GameSettings.PadConfirmName + ": select.  " + GameSettings.PadBackName + ": close."
                    : listening >= 0 ? "Press the key or mouse button to use.  Esc cancels."
                                     : "Click a control, then press the key you want.  Esc closes this menu.";
        GUI.Label(new Rect(panel.x, rResume.yMax + 10f, panel.width, 26f), hint, sHint);

        GUI.matrix = oldMatrix;
    }

    bool PadMode => GameSettings.UsingGamepad && Gamepad.current != null && listening < 0;

    void Row(Rect control, string text)
    {
        GUI.Label(new Rect(panel.x + 36f, control.y - 4f, control.x - panel.x - 48f, control.height + 8f), text, sLabel);
    }

    void PadRow(int i, string label, string button)
    {
        if (i >= rBind.Length) return;
        Row(rBind[i], label);
        var old = sButton.normal.textColor;
        sButton.normal.textColor = Gold;
        GUI.Label(rBind[i], button, sButton);
        sButton.normal.textColor = old;
    }

    void Button(Rect r, int id, string text, bool lit)
    {
        bool over = PadMode ? sel == id : listening < 0 && !waitForMouseUp && r.Contains(mouse);
        GUI.DrawTexture(r, lit ? tBoxDown : over ? (hot == id && mouseDown ? tBoxDown : tBoxHover) : tBox);
        if (lit || over) GUI.DrawTexture(new Rect(r.x, r.yMax - 2f, r.width, 2f), tLine);
        var old = sButton.normal.textColor;
        if (lit) sButton.normal.textColor = Gold;
        GUI.Label(r, text, sButton);
        sButton.normal.textColor = old;
    }

    void Slider(Rect r, int id, float value, float min, float max, string shown)
    {
        float t = Mathf.InverseLerp(min, max, value);
        float cy = r.y + r.height * 0.5f, kx = Mathf.Lerp(r.x + 8f, r.xMax - 8f, t);
        GUI.DrawTexture(new Rect(r.x, cy - 3f, r.width, 6f), tTrack);
        GUI.DrawTexture(new Rect(r.x, cy - 3f, kx - r.x, 6f), tFill);
        bool active = PadMode ? sel == id : hot == id || (listening < 0 && Grow(r, 8f).Contains(mouse));
        if (PadMode && sel == id) GUI.DrawTexture(Grow(new Rect(r.x, r.y, r.width + 70f, r.height), 6f), tBox);
        GUI.DrawTexture(new Rect(kx - 7f, cy - 13f, 14f, 26f), active ? tFill : tKnob);
        GUI.Label(new Rect(r.xMax + 12f, r.y - 4f, 58f, r.height + 8f), shown, sValue);
    }

    void BuildStyles()
    {
        if (sTitle != null && tDim != null) return;
        tDim = Tex(new Color(0f, 0f, 0f, 0.6f));
        tPanel = Tex(new Color(0.07f, 0.06f, 0.06f, 0.96f));
        tLine = Tex(Gold);
        tBox = Tex(new Color(1f, 1f, 1f, 0.08f));
        tBoxHover = Tex(new Color(1f, 1f, 1f, 0.16f));
        tBoxDown = Tex(new Color(1f, 0.85f, 0.35f, 0.22f));
        tTrack = Tex(new Color(1f, 1f, 1f, 0.2f));
        tFill = Tex(Gold);
        tKnob = Tex(Color.white);

        sTitle = new GUIStyle(GUI.skin.label) { fontSize = 46, alignment = TextAnchor.MiddleCenter, font = Hud.Display };
        sTitle.normal.textColor = Color.white;
        sHeader = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleLeft };
        sHeader.normal.textColor = Gold;
        sLabel = new GUIStyle(GUI.skin.label) { fontSize = 21, alignment = TextAnchor.MiddleLeft };
        sLabel.normal.textColor = new Color(0.93f, 0.91f, 0.87f);
        sValue = new GUIStyle(sLabel) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
        sButton = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        sButton.normal.textColor = Color.white;
        sHint = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter };
        sHint.normal.textColor = new Color(1f, 1f, 1f, 0.55f);
    }

    static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        t.SetPixel(0, 0, c); t.Apply();
        return t;
    }
}
