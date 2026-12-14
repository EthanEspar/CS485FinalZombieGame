using UnityEditor;
using UnityEngine;

// House Always Wins - debug commands for Play mode (2026-12-14). The same as the in-game editor keys:
//   F1  +1000 points (PlayerPoints)      F2  kill the nearest zombie (ZombieDirector)
//   F5  skip to the next round (ZombieDirector.SkipRound)
public static class DebugMenu
{
    [MenuItem("House Always Wins/Debug: Skip Round (F5) %#k", false, 900)]
    static void SkipRound()
    {
        if (ZombieDirector.Instance != null) ZombieDirector.Instance.SkipRound();
    }

    [MenuItem("House Always Wins/Debug: Skip Round (F5) %#k", true)]
    static bool CanSkip() => EditorApplication.isPlaying && ZombieDirector.Instance != null;
}
