using UnityEngine;

// Stops the game from drawing frames as fast as the computer possibly can, which is what makes a laptop run hot.
// Unity's own guidance: with vSync off, Application.targetFrameRate caps the frame rate (in the editor it caps the Game view).
// AI used for this part
public class PerformanceSettings : MonoBehaviour
{
    [Tooltip("Frames per second the game is held to. 60 is plenty; 30 runs cooler still. 0 = no cap.")]
    public int targetFrameRate = 60;

    int applied = int.MinValue;

    void Awake() { Apply(); }
    void Update() { if (applied != targetFrameRate) Apply(); }

    void Apply()
    {
        applied = targetFrameRate;
        QualitySettings.vSyncCount = 0; // targetFrameRate is ignored while vSync is on
        Application.targetFrameRate = targetFrameRate > 0 ? targetFrameRate : -1;
    }
}
