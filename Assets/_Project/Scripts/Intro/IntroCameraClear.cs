using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Mentor playtest: "in the intro the camera goes inside the ship". The opening's camera run down the promenade was
/// laid out before the Purser's stair went in, and at about 40 s it flew straight through the stair's treads and
/// handrail. On MainMenu load this moves the run's keys that pass the stair to the port side of the walkway, clear of
/// it, keeping their height and timing. The scene and the route builder are untouched.
/// Checked by MentorChecks.IntroFrames (every 0.05 s, nothing within 19 cm of the camera).
/// </summary>
public static class IntroCameraClear
{
    const float Margin = 6f, PortOfStair = 0.85f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "MainMenu") return;
        var path = Object.FindAnyObjectByType<CinematicPath>();
        if (path != null) Apply(path);
    }

    /// <summary>Where the run crosses the stair (ship-local z within the stair run plus a margin, below the floor
    /// above, right of its port edge), adds keys on the port side of it, same height, view and timing. Returns how
    /// many keys went in. Safe to call twice: a cleared path has nothing left to move.</summary>
    public static int Apply(CinematicPath path)
    {
        var deck = Object.FindAnyObjectByType<RecordsDeck>(FindObjectsInactive.Include);
        if (deck == null || path.keys.Count < 2) return 0;
        var ship = deck.transform;
        float limit = RecordsDeck.OpeningLeft - PortOfStair;
        var add = new System.Collections.Generic.List<CinematicPath.Key>();
        float lastAdded = -99f;
        for (float t = 0f; t <= path.Duration; t += 0.1f)
        {
            path.Evaluate(t, out var pos, out var rot, out var fov);
            var p = ship.InverseTransformPoint(pos);
            if (p.y > RecordsDeck.Floor || p.z < RecordsDeck.StairStart - Margin || p.z > RecordsDeck.StairEnd + Margin || p.x <= limit) continue;
            if (t - lastAdded < 0.6f) continue;
            lastAdded = t;
            var look = ship.InverseTransformPoint(pos + rot * Vector3.forward * 8f);
            float dx = limit - p.x;
            p.x = limit; look.x += dx;
            add.Add(new CinematicPath.Key { time = t, position = ship.TransformPoint(p), lookAt = ship.TransformPoint(look), fov = fov });
        }
        if (add.Count == 0) return 0;
        path.keys.AddRange(add);
        path.keys.Sort((x, y) => x.time.CompareTo(y.time));
        return add.Count;
    }
}
