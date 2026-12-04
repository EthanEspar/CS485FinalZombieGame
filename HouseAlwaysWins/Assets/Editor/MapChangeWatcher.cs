using System.IO;
using UnityEditor;
using UnityEngine;

/* Notices when the map's FBX files have changed since the two setup menus were last run, and offers to run them.

   Why: a new export from Blender does nothing for zombies until the NavMesh is baked again, and nothing for new
   materials until the builder runs. Both are easy to forget (the theater fix of 2026-12-03 sat unbaked that way).

   It asks once per export, when Unity is not playing. "Later" keeps quiet until Unity is restarted or the map is
   exported again; the menus under House Always Wins still work by hand. */
[InitializeOnLoad]
public static class MapChangeWatcher
{
    public const string SetupKey = "setup", BuilderKey = "builder";
    static readonly string[] MapFiles =
    {
        "Assets/Art/Casino_Building.fbx", "Assets/Art/Casino_Gameplay.fbx", "Assets/Art/Casino_Destroyed.fbx", "Assets/Art/Casino_PlayerClip.fbx",
    };

    static MapChangeWatcher() { EditorApplication.delayCall += Check; }

    class Imports : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string path in imported)
                if (System.Array.IndexOf(MapFiles, path) >= 0) { EditorApplication.delayCall += Check; return; }
        }
    }

    static string Pref(string key) => "haw.mapStamp." + key + "." + Application.dataPath.GetHashCode();

    // The newest change time among the map files, or "" if there are none.
    static string Stamp()
    {
        long newest = 0;
        foreach (string path in MapFiles)
            if (File.Exists(path)) newest = System.Math.Max(newest, File.GetLastWriteTimeUtc(path).Ticks);
        return newest == 0 ? "" : newest.ToString();
    }

    /// The two menus call this when they finish.
    public static void MarkDone(string key) { EditorPrefs.SetString(Pref(key), Stamp()); }

    static void Check()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        string stamp = Stamp();
        if (stamp == "") return;
        if (Object.FindAnyObjectByType<ZombieDirector>() == null || GameObject.Find("Casino_Building") == null) return;     // not the casino scene
        bool setup = EditorPrefs.GetString(Pref(SetupKey), "") != stamp;
        bool builder = EditorPrefs.GetString(Pref(BuilderKey), "") != stamp;
        if (!setup && !builder) return;
        if (SessionState.GetString("haw.mapAsked", "") == stamp) return;
        SessionState.SetString("haw.mapAsked", stamp);

        string what = setup && builder ? "Build Lights + Hell FX, then Set Up Zombies, Barriers, Doors And Quest (which bakes the NavMesh again)"
                    : setup ? "Set Up Zombies, Barriers, Doors And Quest (which bakes the NavMesh again)" : "Build Lights + Hell FX";
        if (!EditorUtility.DisplayDialog("House Always Wins: the map changed",
                "The map models have changed since the scene was last set up. Until it is set up again, zombies walk on the old NavMesh "
                + "and new materials don't show.\n\nRun " + what + " now?\n\nWait for the NavMesh bake to finish, then save the scene (Cmd+S).",
                "Run now", "Later")) return;
        if (builder) HellSceneBuilder.Build();
        if (setup) GameplaySetup.Run();          // last: it starts the NavMesh bake
    }
}
