using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// Mentor playtest: "the NPC path goes over some chairs and tables; walking, an NPC climbs onto a chair".
/// Ship has no baked NavMesh, so CrewRoster bakes one at Start from every collider, and the default agent steps up
/// 0.75 m: seats and table tops became floor the bots could walk onto. On Ship load (before that bake) every piece
/// of furniture gets a NavMeshModifier marking it Not Walkable, so the bake leaves it out and paths go round it.
/// Rugs, floors, stairs and decks are left walkable. Nothing in the scene or CrewRoster changes.
/// Checked by MentorChecks.PlayTour (no NavMesh on any furniture top, no bot standing on furniture).
/// </summary>
public static class NavFurniture
{
    // Kit and built furniture, by name (case-insensitive substring).
    static readonly string[] Pieces =
    {
        "chair", "stool", "bench", "table", "desk", "couch", "sofa", "armchair", "bed", "cabinet", "shelf", "barrel",
        "crate", "chest", "counter", "stove", "sink", "fridge", "oven", "lamp", "trunk", "cask", "bucket", "coil",
        "piano", "dresser", "wardrobe", "box", "sack", "pot", "plant", "keg", "cart", "bookcase", "nightstand",
    };

    static readonly string[] Walkable = { "rug", "floor", "deck", "stair", "step", "tread", "ramp", "landing", "slab", "runner" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == "Ship") Apply();
    }

    /// <summary>Marks every furniture piece with a collider as Not Walkable. Returns how many pieces.</summary>
    public static int Apply()
    {
        int notWalkable = NavMesh.GetAreaFromName("Not Walkable");
        int count = 0;
        foreach (var col in Object.FindObjectsByType<Collider>(FindObjectsSortMode.None))
        {
            if (col.isTrigger || col is CharacterController) continue;
            var piece = PieceOf(col.transform);
            if (piece == null || piece.GetComponent<NavMeshModifier>() != null) continue;
            var mod = piece.gameObject.AddComponent<NavMeshModifier>();
            mod.overrideArea = true;
            mod.area = notWalkable;
            count++;
        }
        return count;
    }

    /// <summary>The topmost furniture-named transform at or above t (the whole kit model), or null.</summary>
    static Transform PieceOf(Transform t)
    {
        Transform found = null;
        for (var q = t; q != null && q.parent != null; q = q.parent)
        {
            string n = q.name.ToLowerInvariant();
            if (Has(n, Pieces)) found = q;       // "DeckChair" is a chair, not a deck
            else if (Has(n, Walkable)) return found; // a floor or stair (or anything under one) stays walkable
            if (q.GetComponent<PartMood>() != null) break;
        }
        return found;
    }

    static bool Has(string name, string[] words)
    {
        foreach (var w in words) if (name.Contains(w)) return true;
        return false;
    }
}
