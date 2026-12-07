using UnityEngine;

/// A zombie's footsteps: one step sound for every stride it actually travels, from its own position, and only when
/// it is close enough to the player to be heard. Added to every zombie by ZombieStandIn; nothing to set up.
/// The sounds are Resources/Audio/Sfx/ZombieStep1, 2, 3 ... (as many takes as there are).
public class ZombieFootsteps : MonoBehaviour
{
    [Tooltip("Metres travelled per step.")] public float stride = 0.8f;
    [Range(0f, 1f)] public float volume = 0.55f;
    [Tooltip("No step sounds beyond this many metres from the camera.")] public float hearing = 16f;

    AudioSource source; Vector3 last; float travelled; Transform ear;

    void Start()
    {
        last = transform.position;
        travelled = Random.value * stride;              // so a pack doesn't step in time
    }

    void Update()
    {
        Vector3 now = transform.position, moved = now - last; last = now;
        moved.y = 0f;
        float d = moved.magnitude;
        if (d > 2f) return;                             // moved by the director, not walked
        travelled += d;
        if (travelled < stride) return;
        travelled = 0f;
        if (ear == null) { if (Camera.main == null) return; ear = Camera.main.transform; }
        if ((ear.position - now).sqrMagnitude > hearing * hearing) return;
        var clip = GameSfx.AnyClip("ZombieStep");
        if (clip == null) return;
        if (source == null)
        {
            source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false; source.spatialBlend = 1f; source.dopplerLevel = 0f;
            source.rolloffMode = AudioRolloffMode.Linear; source.minDistance = 1.5f; source.maxDistance = hearing;
        }
        source.pitch = Random.Range(0.9f, 1.1f);
        source.PlayOneShot(clip, volume);
    }
}
