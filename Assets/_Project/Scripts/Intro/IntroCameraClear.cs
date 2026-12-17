using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Mentor, twice: "in the intro the camera goes inside the ship". The opening flew in over the bow, through the
/// bridge, the wireless room, under the Purser's stair and down the whole promenade, brushing doorways and furniture
/// and sliding under ceilings all the way. On MainMenu load this replaces that stretch (29 to 46 s): the camera stays
/// outside, sweeps down the starboard side over the water to look into the open boiler room from the stern, dips to
/// black, and comes up in the corridor behind the newcomer for the last walk-in, which was always fine. Timing, lines,
/// and the final pose (the handover to Ship's camera) are unchanged. The scene and the route builder are untouched:
/// delete this file to get the old flight back.
/// Checked by MentorChecks.IntroFrames (every 0.05 s, nothing within 19 cm of the camera).
/// </summary>
[DefaultExecutionOrder(200)] // after OpeningDirector has set its own fade
public class IntroCameraClear : MonoBehaviour
{
    /// <summary>The old flight-through: keys inside it go.</summary>
    const float FlightFrom = 26f, FlightTo = 49f;
    /// <summary>The cut, hidden in black.</summary>
    public const float CutAt = 42.6f;
    const float Cut = 0.04f, DipSeconds = 0.9f;

    OpeningDirector director;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "MainMenu") return;
        var path = FindAnyObjectByType<CinematicPath>();
        if (path != null && Apply(path) > 0) new GameObject("[IntroCameraClear]").AddComponent<IntroCameraClear>();
    }

    void Start() => director = FindAnyObjectByType<OpeningDirector>();

    void LateUpdate()
    {
        if (director == null || director.State != OpeningDirector.Phase.Intro || director.menu == null) return;
        float away = Mathf.Abs(director.IntroTime - CutAt);
        if (away < DipSeconds + 0.2f) director.menu.SetFade(1f - Mathf.SmoothStep(0f, 1f, (away - 0.1f) / DipSeconds));
    }

    /// <summary>Swaps the flight through the rooms for the outside run. Returns how many keys went in; 0 if the route
    /// isn't the one this knows, or it was already swapped.</summary>
    public static int Apply(CinematicPath path)
    {
        foreach (var k in path.keys) if (Mathf.Abs(k.time - CutAt) < 0.1f) return 0;
        int old = path.keys.RemoveAll(k => k.time > FlightFrom && k.time < FlightTo);
        if (old == 0) return 0;

        static CinematicPath.Key K(float t, Vector3 pos, Vector3 look, float fov, bool hold = false) =>
            new CinematicPath.Key { time = t, position = pos, lookAt = look, fov = fov, hold = hold };
        var add = new List<CinematicPath.Key>
        {
            K(29f, new Vector3(13f, 7f, 86f), new Vector3(0f, 2.5f, 66f), 48f),    // off the bow, the bridge in view
            K(33f, new Vector3(21f, 7.5f, 66f), new Vector3(2f, 4f, 50f), 48f),    // down the starboard side
            K(37.5f, new Vector3(21f, 9f, 34f), new Vector3(1f, 3.5f, 20f), 47f),
            K(CutAt, new Vector3(12.5f, 10.5f, 5f), new Vector3(0f, 0.8f, 4.6f), 45f, true), // over the open boiler room
            // Black. Then the corridor, with nothing but open doorway ahead.
            K(CutAt + Cut, new Vector3(0f, 2.4f, 15f), new Vector3(-0.4f, 1.5f, 5.8f), 48f, true),
        };
        path.keys.AddRange(add);
        path.keys.Sort((x, y) => x.time.CompareTo(y.time));

        // The engine hum and the closed-in roofs belong to the indoor part, which now starts at the cut.
        var director = FindAnyObjectByType<OpeningDirector>();
        if (director != null) { director.indoorsFrom = CutAt - 1f; director.indoorsTo = CutAt + 1.5f; director.roomsFrom = CutAt; }
        return add.Count;
    }
}
