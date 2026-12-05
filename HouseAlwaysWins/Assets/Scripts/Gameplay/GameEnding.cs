using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/* The ending: buy your way out of the casino.
   From round 25 the boarded-up front doors at the entrance (G_EndingDoor_Blocker in the map) can be bought for 50,000
   points. Before that the prompt says which round they open at. Paying ends the game with a win: the zombies are gone,
   the screen floods with daylight, and the final numbers are shown. R (or the confirm button on a controller) plays again.

   Nothing has to be added to the scene: when the game starts this finds the front doors by name and makes them usable.
   To change the round or the price, add this script to any object in the scene yourself and set the numbers there. */
public class GameEnding : MonoBehaviour, IInteractable, IBuyable
{
    public static GameEnding Instance { get; private set; }
    /// True once the player has bought the ending. Nothing can hurt the player and nothing more spawns.
    public static bool Won { get; private set; }

    [Tooltip("The ending can be bought from this round on.")]
    public int fromRound = 25;
    public int cost = 50000;
    [Tooltip("The object in the map that is the way out. Its collider is what the player presses the Use key on.")]
    public string doorObjectName = "G_EndingDoor_Blocker";

    float wonAt; int wonRound;
    GUIStyle big, mid, small;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Instance = null; Won = false; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded; SceneManager.sceneLoaded += OnSceneLoaded;
        Attach();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) { Won = false; Instance = null; Attach(); }

    // Puts the ending on the front doors (unless the scene already has a GameEnding of its own, which is then moved there).
    static void Attach()
    {
        var existing = FindAnyObjectByType<GameEnding>();
        string doorName = existing != null ? existing.doorObjectName : "G_EndingDoor_Blocker";
        var door = GameObject.Find(doorName);
        if (door == null) { if (existing != null) Instance = existing; return; }       // not the casino scene
        var ending = door.GetComponent<GameEnding>();
        if (ending == null)
        {
            ending = door.AddComponent<GameEnding>();
            if (existing != null) { ending.fromRound = existing.fromRound; ending.cost = existing.cost; ending.doorObjectName = existing.doorObjectName; existing.enabled = false; }
        }
        // something to press the Use key on: the doors' own solid box, or one made from their shape if they have none
        if (door.GetComponent<Collider>() == null)
        {
            var box = door.AddComponent<BoxCollider>();
            var mf = door.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                var b = mf.sharedMesh.bounds;
                box.center = b.center; box.size = new Vector3(Mathf.Max(b.size.x, 0.4f), Mathf.Max(b.size.y, 0.4f), Mathf.Max(b.size.z, 0.4f));
            }
        }
        Instance = ending;
    }

    int Round => ZombieDirector.Instance != null ? ZombieDirector.Instance.Round : 0;
    bool Open => Round >= fromRound;

    public string GetPrompt(PlayerInteractor who)
    {
        if (Won) return null;
        if (!Open) return $"The way out opens in round {fromRound} [Cost: {cost}]";
        var pts = PlayerPoints.Instance;
        if (pts != null && !pts.CanAfford(cost)) return $"Not enough points to escape the casino [Cost: {cost}]";
        return $"Press F to escape the casino [Cost: {cost}]";
    }

    public bool CanInteract(PlayerInteractor who) => !Won && Open && (PlayerPoints.Instance == null || PlayerPoints.Instance.CanAfford(cost));

    public bool TooExpensive(PlayerInteractor who) => !Won && Open && PlayerPoints.Instance != null && !PlayerPoints.Instance.CanAfford(cost);

    public void Interact(PlayerInteractor who)
    {
        if (!CanInteract(who)) return;
        if (PlayerPoints.Instance != null && !PlayerPoints.Instance.TrySpend(cost)) return;
        Win();
    }

    void Win()
    {
        Won = true; wonAt = Time.time; wonRound = Round;
        if (ZombieDirector.Instance != null) ZombieDirector.Instance.EndGame();
        var mover = FindAnyObjectByType<FirstPersonController>();
        if (mover != null) mover.enabled = false;                    // the player stops where they are
        GameSfx.Play("Purchase", GameSfx.PurchaseVolume, 0.35f);     // one more cha-ching for luck
    }

    void Update()
    {
        if (!Won || Instance != this || Time.time - wonAt < 2.5f) return;
        if ((Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
            || (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame)) Restart();
    }

    void Restart()
    {
        var scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
        UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path, new LoadSceneParameters(LoadSceneMode.Single));
#else
        SceneManager.LoadScene(scene.buildIndex);
#endif
    }

    // Daylight floods in through the doors, then the result.
    void OnGUI()
    {
        if (!Won || Instance != this || Event.current.type != EventType.Repaint) return;
        GUI.depth = -50;                                             // over the rest of the HUD
        float t = Time.time - wonAt;
        Hud.Fill(new Rect(0, 0, Screen.width, Screen.height), new Color(1f, 0.97f, 0.9f, Mathf.SmoothStep(0f, 1f, t / 1.6f)));
        float a = Mathf.SmoothStep(0f, 1f, (t - 1.4f) / 1.2f);
        if (a <= 0f) return;

        var m = Hud.Begin();
        if (big == null)
        {
            big = new GUIStyle(GUI.skin.label) { fontSize = 96, alignment = TextAnchor.MiddleCenter };
            mid = new GUIStyle(big) { fontSize = 34 };
            small = new GUIStyle(big) { fontSize = 26 };
            if (Hud.Display != null) { big.font = mid.font = small.font = Hud.Display; } else { big.fontStyle = mid.fontStyle = small.fontStyle = FontStyle.Bold; }
        }
        Color ink = new Color(0.10f, 0.05f, 0.04f, a), red = new Color(0.62f, 0.05f, 0.04f, a);
        float y = Hud.H * 0.26f;
        big.normal.textColor = red; GUI.Label(new Rect(0, y, Hud.W, 120), "YOU ESCAPED", big);
        mid.normal.textColor = ink; GUI.Label(new Rect(0, y + 122, Hud.W, 46), "This time, the house didn't win.", mid);
        var dir = ZombieDirector.Instance; var hp = PlayerHealth.Instance; var pts = PlayerPoints.Instance;
        small.normal.textColor = ink;
        GUI.Label(new Rect(0, y + 200, Hud.W, 36), "Out in round " + wonRound, small);
        if (dir != null)
            GUI.Label(new Rect(0, y + 240, Hud.W, 36), $"Score {(pts != null ? pts.TotalEarned : 0)}     Kills {dir.Kills}     Headshots {dir.Headshots}     Downs {(hp != null ? hp.Downs : 0)}", small);
        if (t > 2.5f)
        {
            small.normal.textColor = new Color(ink.r, ink.g, ink.b, a * (0.6f + 0.4f * Mathf.Sin(Time.time * 3f)));
            GUI.Label(new Rect(0, y + 310, Hud.W, 36), GameSettings.UsingGamepad ? "Press " + GameSettings.PadConfirmName + " to play again" : "Press R to play again", small);
        }
        Hud.End(m);
    }
}
