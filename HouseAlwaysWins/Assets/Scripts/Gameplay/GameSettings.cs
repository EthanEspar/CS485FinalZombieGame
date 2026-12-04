using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

/// The things a player can bind a key or mouse button to.
public enum GameAction { Forward, Back, Left, Right, Sprint, Jump, Crouch, Interact, Throw }

/* The player's own settings: key binds, field of view, mouse and controller sensitivity and sprint style.
   They are saved on the player's computer (PlayerPrefs) and changed in the pause menu (SettingsMenu, Esc or Options).

   Every script that reads a key asks here, so a rebind works everywhere, and so does a controller:
       GameSettings.Held(GameAction.Sprint)       is it down right now (key, mouse button or controller button)?
       GameSettings.Pressed(GameAction.Jump)      did it go down this frame?
       GameSettings.Move()                        WASD and the left stick as one direction
       GameSettings.PadLook()                     the right stick as a turn rate
       GameSettings.PromptName(GameAction.Interact)   what to call it in a prompt ("F", or "Square" on a controller)

   Controller layout (fixed, the Black Ops 3 default). The names shown follow the controller that is plugged in:
       left stick move      right stick look      L3 sprint      Cross jump      Circle crouch / slide
       Square use / buy / repair (hold to repair)      R2 throw card      Options pause
       Create or the touchpad (hold) scoreboard, the same as Tab on the keyboard
   UsingGamepad says which the player touched last, so prompts and the menu can show the right names. */
public static class GameSettings
{
    public const float FovMin = 60f, FovMax = 110f, FovDefault = 90f;
    public const float SensMin = 1f, SensMax = 20f, SensDefault = 5f;
    public const float PadSensMin = 1f, PadSensMax = 20f, PadSensDefault = 5f;

    /// One key or one mouse button.
    public struct Binding : IEquatable<Binding>
    {
        public Key key;
        public int mouse;        // 0 left, 1 right, 2 middle, 3 back, 4 forward; -1 = a keyboard key

        public static Binding Of(Key k) => new Binding { key = k, mouse = -1 };
        public static Binding OfMouse(int button) => new Binding { key = Key.None, mouse = button };
        public bool Equals(Binding o) => key == o.key && mouse == o.mouse;
        public override string ToString() => mouse >= 0 ? "M:" + mouse : "K:" + key;

        public static bool TryParse(string s, out Binding b)
        {
            b = default;
            if (string.IsNullOrEmpty(s) || s.Length < 3) return false;
            if (s.StartsWith("M:") && int.TryParse(s.Substring(2), out int m) && m >= 0 && m <= 4) { b = OfMouse(m); return true; }
            if (s.StartsWith("K:") && Enum.TryParse(s.Substring(2), out Key k) && k != Key.None) { b = Of(k); return true; }
            return false;
        }
    }

    static readonly string[] labels =
        { "Move forward", "Move back", "Move left", "Move right", "Sprint", "Jump", "Crouch / slide", "Use / buy / repair", "Throw card" };

    static readonly Binding[] defaults =
    {
        Binding.Of(Key.W), Binding.Of(Key.S), Binding.Of(Key.A), Binding.Of(Key.D),
        Binding.Of(Key.LeftShift), Binding.Of(Key.Space), Binding.Of(Key.C), Binding.Of(Key.F), Binding.OfMouse(0),
    };

    public static int ActionCount => defaults.Length;
    public static string Label(GameAction a) => labels[(int)a];

    /// True while the pause menu is up. Gameplay scripts ignore keys then.
    public static bool MenuOpen;
    /// A click on this frame was used to grab the mouse back or to close the menu, so it shouldn't also throw a card.
    public static int IgnoreClicksFrame = -1;

    static Binding[] binds;
    static float fov = FovDefault, sensitivity = SensDefault;
    static float padSensitivity = PadSensDefault;
    static bool holdToSprint, invertPadLook, aimAssist = true;
    static bool loaded;
    static int tickFrame = -1;

    /// True when the last thing the player touched was a controller (false: keyboard or mouse).
    public static bool UsingGamepad { get; private set; }

    // the Input System controls behind the binds, looked up once per keyboard / mouse
    static ButtonControl[] controls;
    static Keyboard controlsKeyboard;
    static Mouse controlsMouse;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { loaded = false; controls = null; MenuOpen = false; IgnoreClicksFrame = -1; UsingGamepad = false; tickFrame = -1; }

    // ---------------------------------------------------------------- the settings themselves
    /// Field of view the way Call of Duty counts it: degrees side to side on a 16:9 screen.
    public static float Fov
    {
        get { Load(); return fov; }
        set { Load(); fov = Mathf.Clamp(value, FovMin, FovMax); }
    }

    /// The same field of view as Unity's camera wants it (degrees top to bottom).
    public static float VerticalFov => Camera.HorizontalToVerticalFieldOfView(Fov, 16f / 9f);

    /// 1 to 20; 5 is the speed the game shipped with.
    public static float Sensitivity
    {
        get { Load(); return sensitivity; }
        set { Load(); sensitivity = Mathf.Clamp(value, SensMin, SensMax); }
    }

    /// What to multiply the first-person controller's own mouse look speed by.
    public static float SensitivityScale => Sensitivity / SensDefault;

    /// Right stick look speed, 1 to 20; 5 is the default.
    public static float PadSensitivity
    {
        get { Load(); return padSensitivity; }
        set { Load(); padSensitivity = Mathf.Clamp(value, PadSensMin, PadSensMax); }
    }

    public static float PadSensitivityScale => PadSensitivity / PadSensDefault;

    /// Controller only: the view slows down over a zombie and is nudged toward it (FirstPersonController). Never applies to the mouse.
    public static bool AimAssist
    {
        get { Load(); return aimAssist; }
        set { Load(); aimAssist = value; }
    }

    /// True: pushing the right stick up looks down.
    public static bool InvertPadLook
    {
        get { Load(); return invertPadLook; }
        set { Load(); invertPadLook = value; }
    }

    /// False (the default): press Sprint once and keep running. True: sprint only while it is held.
    public static bool HoldToSprint
    {
        get { Load(); return holdToSprint; }
        set { Load(); holdToSprint = value; }
    }

    // ---------------------------------------------------------------- reading the keys
    public static bool Held(GameAction a)
    {
        var c = Control(a);
        if (c != null && c.isPressed) return true;
        c = PadControl(a);
        return c != null && c.isPressed;
    }

    public static bool Pressed(GameAction a)
    {
        var c = Control(a);
        if (c != null && c.wasPressedThisFrame) return true;
        // the controller press that closed the menu doesn't also jump or crouch
        if (Time.frameCount == IgnoreClicksFrame) return false;
        c = PadControl(a);
        return c != null && c.wasPressedThisFrame;
    }

    /// The move keys and the left stick together: x is right, y is forward, each -1 to 1.
    /// A stick pushed part of the way gives part of the speed.
    public static Vector2 Move()
    {
        float x = (Held(GameAction.Right) ? 1f : 0f) - (Held(GameAction.Left) ? 1f : 0f);
        float y = (Held(GameAction.Forward) ? 1f : 0f) - (Held(GameAction.Back) ? 1f : 0f);
        var pad = Gamepad.current;
        if (pad != null)
        {
            Vector2 s = pad.leftStick.ReadValue();          // the Input System has already taken the dead zone out
            if (s.sqrMagnitude > 1f) s.Normalize();
            x += s.x; y += s.y;
        }
        return new Vector2(Mathf.Clamp(x, -1f, 1f), Mathf.Clamp(y, -1f, 1f));
    }

    /// The right stick as a turn rate: x is right, y is up, each -1 to 1 (already inverted if the player asked).
    /// Eased, so a small push turns slowly for aiming and a full push turns at full speed.
    public static Vector2 PadLook()
    {
        var pad = Gamepad.current;
        if (pad == null) return Vector2.zero;
        Vector2 s = pad.rightStick.ReadValue();
        float m = s.magnitude;
        if (m < 0.06f) return Vector2.zero;                 // a little extra dead zone for a worn stick
        float k = Mathf.InverseLerp(0.06f, 1f, Mathf.Min(m, 1f));
        s *= Mathf.Pow(k, 1.7f) / m;
        Load();
        if (invertPadLook) s.y = -s.y;
        return s;
    }

    /// Call once a frame (SettingsMenu does): works out whether the player is on a controller or on keyboard and mouse.
    public static void Tick()
    {
        if (tickFrame == Time.frameCount) return;
        tickFrame = Time.frameCount;
        var pad = Gamepad.current;
        if (pad == null) { UsingGamepad = false; return; }
        if (PadTouched(pad)) { UsingGamepad = true; return; }
        var kb = Keyboard.current; var m = Mouse.current;
        if ((kb != null && kb.anyKey.wasPressedThisFrame)
            || (m != null && (m.delta.ReadValue().sqrMagnitude > 9f || m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame)))
            UsingGamepad = false;
    }

    static bool PadTouched(Gamepad p) =>
        p.leftStick.ReadValue().sqrMagnitude > 0.2f || p.rightStick.ReadValue().sqrMagnitude > 0.2f
        || p.buttonSouth.wasPressedThisFrame || p.buttonEast.wasPressedThisFrame || p.buttonWest.wasPressedThisFrame || p.buttonNorth.wasPressedThisFrame
        || p.leftShoulder.wasPressedThisFrame || p.rightShoulder.wasPressedThisFrame || p.leftTrigger.wasPressedThisFrame || p.rightTrigger.wasPressedThisFrame
        || p.leftStickButton.wasPressedThisFrame || p.rightStickButton.wasPressedThisFrame || p.startButton.wasPressedThisFrame || p.selectButton.wasPressedThisFrame
        || p.dpad.up.wasPressedThisFrame || p.dpad.down.wasPressedThisFrame || p.dpad.left.wasPressedThisFrame || p.dpad.right.wasPressedThisFrame;

    public static Binding Get(GameAction a) { Load(); return binds[(int)a]; }

    /// Binds an action. If another action already uses that key, the two swap, so nothing is left sharing a key.
    public static void Set(GameAction a, Binding b)
    {
        Load();
        int i = (int)a;
        for (int j = 0; j < binds.Length; j++)
            if (j != i && binds[j].Equals(b)) binds[j] = binds[i];
        binds[i] = b;
        controls = null;
        Save();
    }

    public static void ResetToDefaults()
    {
        Load();
        Array.Copy(defaults, binds, defaults.Length);
        fov = FovDefault; sensitivity = SensDefault; holdToSprint = false;
        padSensitivity = PadSensDefault; invertPadLook = false; aimAssist = true;
        controls = null;
        Save();
    }

    public static string Name(GameAction a) => Name(Get(a));

    public static string Name(Binding b)
    {
        if (b.mouse >= 0)
            return b.mouse == 0 ? "Left Mouse" : b.mouse == 1 ? "Right Mouse" : b.mouse == 2 ? "Middle Mouse" : b.mouse == 3 ? "Mouse 4" : "Mouse 5";
        var k = FindKey(Keyboard.current, b.key);
        string n = k != null ? k.displayName : null;
        if (string.IsNullOrEmpty(n)) n = b.key.ToString();
        return n.Length == 1 ? n.ToUpperInvariant() : n;
    }

    /// What to call an action in a prompt: the controller button if the player is on a controller, otherwise the key.
    public static string PromptName(GameAction a)
    {
        if (UsingGamepad) { string n = PadName(a); if (!string.IsNullOrEmpty(n)) return n; }
        return Name(a);
    }

    /// Prompts are written "Press F to ..." and "Hold F to ...". This swaps in the key the player actually chose,
    /// or the controller button ("Press Square to ...").
    public static string PromptText(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string name = PromptName(GameAction.Interact);
        if (name == "F") return text;
        if (text.StartsWith("Press F ")) return "Press " + name + text.Substring(7);
        if (text.StartsWith("Hold F ")) return "Hold " + name + text.Substring(6);
        return text;
    }

    /// Hold to see the scoreboard: Tab, or Create / Share / View on a controller (the touchpad too on a PlayStation one).
    /// This one is fixed, it isn't in the key bind list.
    public static bool ScoreboardHeld
    {
        get
        {
            var k = Keyboard.current;
            if (k != null && k.tabKey.isPressed) return true;
            var p = Gamepad.current;
            if (p == null) return false;
            if (p.selectButton.isPressed) return true;
            return p is UnityEngine.InputSystem.DualShock.DualShockGamepad ds && ds.touchpadButton.isPressed;
        }
    }

    // ---------------------------------------------------------------- the controller
    /// The controller button for an action. The move actions have none: they are the left stick (see Move).
    static ButtonControl PadControl(GameAction a)
    {
        var p = Gamepad.current;
        if (p == null) return null;
        switch (a)
        {
            case GameAction.Sprint: return p.leftStickButton;
            case GameAction.Jump: return p.buttonSouth;
            case GameAction.Crouch: return p.buttonEast;
            case GameAction.Interact: return p.buttonWest;
            case GameAction.Throw: return p.rightTrigger;
            default: return null;
        }
    }

    /// "Square", "L3", "R2"... for the controller that is plugged in; "Left Stick" for the move actions; "" with no controller.
    public static string PadName(GameAction a)
    {
        if (Gamepad.current == null) return "";
        return a <= GameAction.Right ? "Left Stick" : PadName(PadControl(a));
    }

    /// The buttons the menu and the game-over screen use.
    public static string PadConfirmName => Gamepad.current != null ? PadName(Gamepad.current.buttonSouth) : "";
    public static string PadBackName => Gamepad.current != null ? PadName(Gamepad.current.buttonEast) : "";
    public static string PadPauseName => Gamepad.current != null ? PadName(Gamepad.current.startButton) : "";

    static bool IsPlayStation(Gamepad p)
    {
        if (p is UnityEngine.InputSystem.DualShock.DualShockGamepad) return true;
        string product = (p.description.product ?? "") + " " + (p.description.manufacturer ?? "");
        return product.IndexOf("DualSense", StringComparison.OrdinalIgnoreCase) >= 0
            || product.IndexOf("DualShock", StringComparison.OrdinalIgnoreCase) >= 0
            || product.IndexOf("Sony", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    static string PadName(ButtonControl c)
    {
        var p = Gamepad.current;
        if (c == null || p == null) return "";
        if (IsPlayStation(p))
        {
            if (c == p.buttonSouth) return "Cross";
            if (c == p.buttonEast) return "Circle";
            if (c == p.buttonWest) return "Square";
            if (c == p.buttonNorth) return "Triangle";
            if (c == p.leftStickButton) return "L3";
            if (c == p.rightStickButton) return "R3";
            if (c == p.leftTrigger) return "L2";
            if (c == p.rightTrigger) return "R2";
            if (c == p.startButton) return "Options";
        }
        string n = c.shortDisplayName;
        if (string.IsNullOrEmpty(n)) n = c.displayName;
        return string.IsNullOrEmpty(n) ? c.name : n;
    }

    /// For the "press a key" step of rebinding: any key (except Esc) or mouse button that went down this frame.
    public static bool TryCapture(out Binding b)
    {
        var kb = Keyboard.current;
        if (kb != null)
            foreach (var k in kb.allKeys)
                if (k != null && k.wasPressedThisFrame && k.keyCode != Key.Escape && k.keyCode != Key.None) { b = Binding.Of(k.keyCode); return true; }
        var m = Mouse.current;
        if (m != null)
            for (int i = 0; i <= 4; i++)
                if (MouseButton(m, i).wasPressedThisFrame) { b = Binding.OfMouse(i); return true; }
        b = default;
        return false;
    }

    // ---------------------------------------------------------------- saving
    public static void Save()
    {
        if (!loaded) return;
        PlayerPrefs.SetFloat("haw.fov", fov);
        PlayerPrefs.SetFloat("haw.sensitivity", sensitivity);
        PlayerPrefs.SetInt("haw.holdToSprint", holdToSprint ? 1 : 0);
        PlayerPrefs.SetFloat("haw.padSensitivity", padSensitivity);
        PlayerPrefs.SetInt("haw.invertPadLook", invertPadLook ? 1 : 0);
        PlayerPrefs.SetInt("haw.aimAssist", aimAssist ? 1 : 0);
        for (int i = 0; i < binds.Length; i++) PlayerPrefs.SetString("haw.bind." + (GameAction)i, binds[i].ToString());
        PlayerPrefs.Save();
    }

    static void Load()
    {
        if (loaded) return;
        loaded = true;
        binds = new Binding[defaults.Length];
        fov = Mathf.Clamp(PlayerPrefs.GetFloat("haw.fov", FovDefault), FovMin, FovMax);
        sensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("haw.sensitivity", SensDefault), SensMin, SensMax);
        holdToSprint = PlayerPrefs.GetInt("haw.holdToSprint", 0) == 1;
        padSensitivity = Mathf.Clamp(PlayerPrefs.GetFloat("haw.padSensitivity", PadSensDefault), PadSensMin, PadSensMax);
        invertPadLook = PlayerPrefs.GetInt("haw.invertPadLook", 0) == 1;
        aimAssist = PlayerPrefs.GetInt("haw.aimAssist", 1) == 1;
        for (int i = 0; i < binds.Length; i++)
            binds[i] = Binding.TryParse(PlayerPrefs.GetString("haw.bind." + (GameAction)i, ""), out var b) ? b : defaults[i];
        controls = null;
    }

    // ---------------------------------------------------------------- the Input System side
    static ButtonControl Control(GameAction a)
    {
        Load();
        var kb = Keyboard.current; var m = Mouse.current;
        if (controls == null || kb != controlsKeyboard || m != controlsMouse)
        {
            controls = new ButtonControl[binds.Length];
            controlsKeyboard = kb; controlsMouse = m;
            for (int i = 0; i < binds.Length; i++)
                controls[i] = binds[i].mouse >= 0 ? (m != null ? MouseButton(m, binds[i].mouse) : null) : FindKey(kb, binds[i].key);
        }
        return controls[(int)a];
    }

    static KeyControl FindKey(Keyboard kb, Key key)
    {
        if (kb == null || key == Key.None) return null;
        foreach (var k in kb.allKeys)
            if (k != null && k.keyCode == key) return k;
        return null;
    }

    static ButtonControl MouseButton(Mouse m, int i) =>
        i == 0 ? m.leftButton : i == 1 ? m.rightButton : i == 2 ? m.middleButton : i == 3 ? m.backButton : m.forwardButton;
}
