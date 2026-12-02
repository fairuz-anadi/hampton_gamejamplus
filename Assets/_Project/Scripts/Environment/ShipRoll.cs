using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The ship rides the swell: the gameplay camera rolls and pitches a little, slowly, on top of whatever the follow
/// camera and the iceberg shake did this frame, so the deck never feels like solid ground. Barely there in Part 1,
/// heavier as the night goes wrong. Visual only; nothing moves but the view. (Incubation polish: the deck felt static.)
/// Spawns itself in gameplay scenes. Turn it off with ShipRoll.Enabled = false (e.g. a reduce-motion setting).
/// Owner: Samprity.
/// </summary>
[DefaultExecutionOrder(150)] // after AutoFollowCamera (0) and GameplayCameraRig (100), before ClueCloseUp (200)
public class ShipRoll : MonoBehaviour
{
    public static bool Enabled = true;

    [Tooltip("Degrees of roll in each part: Part 1, Part 2, Part 3, the iceberg.")]
    public Vector4 rollByPart = new Vector4(0.45f, 0.8f, 1.2f, 0.6f);
    [Tooltip("Seconds for one roll from side to side and back.")]
    public float rollPeriod = 9f;
    [Tooltip("Pitch as a share of the roll, on its own slower rhythm.")]
    public float pitchShare = 0.4f;
    public float pitchPeriod = 13f;

    Transform cam;
    Quaternion lastOffset = Quaternion.identity, lastResult;
    float strength;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name)) return;
        if (FindAnyObjectByType<ShipRoll>() != null) return;
        new GameObject("[ShipRoll]").AddComponent<ShipRoll>();
    }

    void LateUpdate()
    {
        var main = Camera.main;
        if (main == null) return;
        if (main.transform != cam) { cam = main.transform; lastOffset = Quaternion.identity; }

        // Nobody else posed the camera this frame (it still holds our last result): take our old sway off first,
        // so it never piles up.
        if (cam.rotation == lastResult) cam.rotation = cam.rotation * Quaternion.Inverse(lastOffset);

        float target = Enabled ? Target() : 0f;
        strength = Mathf.MoveTowards(strength, target, Time.deltaTime * 0.3f);
        float t = Time.time;
        float roll = Mathf.Sin(t * Mathf.PI * 2f / rollPeriod) * strength;
        float pitch = Mathf.Sin(t * Mathf.PI * 2f / pitchPeriod + 1.3f) * strength * pitchShare;
        lastOffset = Quaternion.Euler(pitch, 0f, roll);
        cam.rotation = cam.rotation * lastOffset;
        lastResult = cam.rotation;
    }

    float Target()
    {
        var gm = GameManager.Instance;
        if (gm == null) return 0f;
        return gm.State switch
        {
            GameState.Part1 => rollByPart.x,
            GameState.Part2 => rollByPart.y,
            GameState.Part3 => rollByPart.z,
            GameState.Iceberg => rollByPart.w,
            _ => 0f,
        };
    }
}
