using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Mentor playtest: "some things look a bit too big or too small next to the player". Measured against the 1.8 m
/// crew (MentorChecks.Props): the big barrel stood 2.0 m, the fridge and the standing lamp 2.5 m, the sea chest 1.3 m,
/// the bunks 3 m long and 1 m high, the "small" bedside cabinets 1.6 m; in the galley a 2 x 3 m table with a 1 m top,
/// its food the size of a head, and vegetable crates 1.5 m square. On Ship and MainMenu load those kit pieces are
/// shrunk to everyday sizes, kept on the floor and against the hull wall they stood against (the side further from
/// the centre line stays where it was). Anything else, and every station, keeps its size. Scenes untouched.
/// </summary>
public static class PropScale
{
    static readonly (string name, float scale)[] Sizes =
    {
        ("barrel_large", 0.45f),            // 2.0 m tall, 1.8 m round -> 0.9 x 0.8 m (0.6 still read as a vat)
        // The galley (playtest screenshot: "this place has some serious scaling issue"):
        ("kitchentable_A_large_decorated", 0.65f), // 2 x 3 m, top at 1 m, food the size of heads -> 1.3 x 1.95 m, top 0.65 m
        ("chair_stool", 0.7f),              // 0.75 m wide -> 0.5 m, seat 0.5 m -> 0.35 m, to suit the lower table
        ("crate_potatoes", 0.5f),           // 1.5 m square -> 0.75 m
        ("crate_carrots", 0.5f),
        ("fridge_A_decorated", 0.76f),      // 2.5 m -> 1.9 m
        ("lamp_standing", 0.7f),            // 2.5 m -> 1.75 m
        ("chest", 0.6f),                    // 1.3 m -> 0.8 m
        ("barrel_small_stack", 0.8f),       // 1.8 m pile -> 1.4 m
        ("bed_single_A", 0.75f),            // 3 x 1 m -> 2.25 x 0.75 m
        ("bed_single_B", 0.75f),
        ("cabinet_small_decorated", 0.7f),  // 1.6 m -> 1.15 m
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Ship" && scene.name != "MainMenu") return;
        // One frame later: UpperDecksOpen finds (and hides) some bunks by where they stand during Start.
        new GameObject("[PropScale]").AddComponent<Runner>();
    }

    sealed class Runner : MonoBehaviour
    {
        System.Collections.IEnumerator Start()
        {
            yield return null;
            var mood = FindAnyObjectByType<PartMood>();
            if (mood != null) Apply(mood.transform);
            Destroy(gameObject);
        }
    }

    /// <summary>Returns how many pieces were resized. Marked, so a second call does nothing.</summary>
    public static int Apply(Transform ship)
    {
        if (ship.Find("PropsScaled") != null) return 0;
        new GameObject("PropsScaled").transform.SetParent(ship, false);
        int count = 0;
        foreach (var t in ship.GetComponentsInChildren<Transform>(true))
        {
            float s = ScaleFor(t.name);
            if (s >= 1f || t.parent == null || ScaleFor(t.parent.name) < 1f) continue;
            var before = LocalBox(ship, t);
            if (before.size == Vector3.zero) continue;
            t.localScale *= s;
            var after = LocalBox(ship, t);
            // Keep the hull-side face and the bottom where they were.
            float dx = Mathf.Abs(before.max.x) > Mathf.Abs(before.min.x) ? before.max.x - after.max.x : before.min.x - after.min.x;
            float dy = before.min.y - after.min.y;
            t.position += ship.TransformVector(new Vector3(dx, dy, 0f));
            count++;
        }
        TuckStools(ship);
        return count;
    }

    /// <summary>The galley stools back along the long side of the (now smaller) table, evenly spaced.</summary>
    static void TuckStools(Transform ship)
    {
        Transform table = null;
        foreach (var t in ship.GetComponentsInChildren<Transform>(true))
            if (t.name == "kitchentable_A_large_decorated") { table = t; break; }
        if (table == null || table.parent == null) return;
        var tb = LocalBox(ship, table);
        var stools = new System.Collections.Generic.List<Transform>();
        foreach (Transform t in table.parent) if (t.name == "chair_stool") stools.Add(t);
        stools.Sort((a, b) => LocalBox(ship, a).center.z.CompareTo(LocalBox(ship, b).center.z));
        bool hullRight = Mathf.Abs(tb.max.x) > Mathf.Abs(tb.min.x); // the table stands against this side
        for (int i = 0; i < stools.Count; i++)
        {
            var sb = LocalBox(ship, stools[i]);
            // Half under the table's edge, as stools are pushed in.
            float x = hullRight ? tb.min.x - sb.extents.x * 0.4f : tb.max.x + sb.extents.x * 0.4f;
            float z = tb.center.z + (i - (stools.Count - 1) * 0.5f) * Mathf.Min(0.62f, tb.size.z / Mathf.Max(1, stools.Count));
            stools[i].position += ship.TransformVector(new Vector3(x - sb.center.x, 0f, z - sb.center.z));
        }
    }

    static float ScaleFor(string name)
    {
        foreach (var (n, s) in Sizes) if (name == n) return s;
        return 1f;
    }

    static Bounds LocalBox(Transform ship, Transform t)
    {
        bool any = false;
        var box = new Bounds();
        foreach (var r in t.GetComponentsInChildren<Renderer>(true))
        {
            var w = r.bounds;
            for (int k = 0; k < 8; k++)
            {
                var p = ship.InverseTransformPoint(new Vector3((k & 1) != 0 ? w.max.x : w.min.x, (k & 2) != 0 ? w.max.y : w.min.y, (k & 4) != 0 ? w.max.z : w.min.z));
                if (!any) { box = new Bounds(p, Vector3.zero); any = true; } else box.Encapsulate(p);
            }
        }
        return box;
    }
}
