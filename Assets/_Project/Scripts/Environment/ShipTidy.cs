using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Main-deck parts that sat inside each other or shared a face, found by Port > QA > Scan For Overlapping Surfaces.
/// Moved a little at load, so nobody's scene or prefab changes:
///   the big pot pushed half into the aft wainscot, counters / beds / cabinets / couches / the fridge sunk into the
///   wainscot along the side walls, the walls standing on the floor tiles' edges, and the furnace cap on its lintel.
/// Runs on the Ship (through UpperDecksOpen.Tidy) and on the main menu's ship (the menu shows the same deck).
/// </summary>
public static class ShipTidy
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "MainMenu") return;
        var mood = Object.FindAnyObjectByType<PartMood>();
        if (mood != null) UpperDecksOpen.Tidy(mood.transform);
    }

    /// <summary>Called once per ship by UpperDecksOpen.Tidy.</summary>
    public static void MainDeck(Transform ship)
    {
        var props = ship.Find("Props");
        if (props != null)
        {
            var panels = WainscotBoxes(ship, props);
            foreach (var r in props.GetComponentsInChildren<Renderer>(true))
            {
                var t = r.transform;
                if (t.parent != null && t.parent.name == "Craft") continue; // the wainscot, skirting and plate joints
                if (InsideMovedPiece(t, props)) continue;
                for (int pass = 0; pass < 2; pass++)
                    foreach (var box in panels) PushOut(ship, t, r, box);
            }
        }

        // The deck's walls stood on the floor tiles' outer edges (their faces met for the first 2 cm): 21 mm up,
        // so they start just above the tiles.
        var walls = ship.Find("Walls");
        if (walls != null) foreach (Transform w in walls) w.position += Vector3.up * 0.021f;

        // The furnace's brass cap sat 10 mm over its lintel: lift it clear.
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (t.name == "HousingCap" && t.parent != null && t.parent.name == "Furnace") t.position += Vector3.up * 0.006f;
    }

    const float Clear = 0.015f;

    /// <summary>Each board and rail piece of the combined wainscot meshes, as a ship-local box (ShipDeckBuilder
    /// combines cube primitives: 24 vertices each).</summary>
    static System.Collections.Generic.List<Bounds> WainscotBoxes(Transform ship, Transform props)
    {
        var boxes = new System.Collections.Generic.List<Bounds>();
        foreach (var f in props.GetComponentsInChildren<MeshFilter>(true))
        {
            if (f.name != "Wainscot" && f.name != "WainscotRail") continue;
            var mesh = f.sharedMesh;
            if (mesh == null || !mesh.isReadable) continue;
            var v = mesh.vertices;
            if (v.Length % 24 != 0) continue;
            var toShip = ship.worldToLocalMatrix * f.transform.localToWorldMatrix;
            for (int i = 0; i < v.Length; i += 24)
            {
                var box = new Bounds(toShip.MultiplyPoint3x4(v[i]), Vector3.zero);
                for (int k = 1; k < 24; k++) box.Encapsulate(toShip.MultiplyPoint3x4(v[i + k]));
                boxes.Add(box);
            }
        }
        return boxes;
    }

    /// <summary>A piece whose parent piece is drawn too moves with it: only the outermost drawn piece is pushed.</summary>
    static bool InsideMovedPiece(Transform t, Transform props)
    {
        for (var p = t.parent; p != null && p != props; p = p.parent)
            if (p.GetComponent<Renderer>() != null && p.parent != null && p.parent.name != "Craft") return true;
        return false;
    }

    static Bounds ShipBox(Transform ship, Renderer r)
    {
        var b = r.bounds;
        var box = new Bounds(ship.InverseTransformPoint(b.min), Vector3.zero);
        for (int k = 1; k < 8; k++)
            box.Encapsulate(ship.InverseTransformPoint(new Vector3((k & 1) != 0 ? b.max.x : b.min.x,
                (k & 2) != 0 ? b.max.y : b.min.y, (k & 4) != 0 ? b.max.z : b.min.z)));
        return box;
    }

    /// <summary>If the piece sinks into this board or rail (or comes within 15 mm of its face), slide it straight out
    /// into the room along the board's thin side.</summary>
    static void PushOut(Transform ship, Transform t, Renderer r, Bounds panel)
    {
        var piece = ShipBox(ship, r);
        int axis = panel.size.x < panel.size.z ? 0 : 2;
        int other = 2 - axis;
        // Must really share the board's area (not just touch its edge), and overlap it in height.
        if (piece.max[other] <= panel.min[other] + 0.01f || piece.min[other] >= panel.max[other] - 0.01f) return;
        if (piece.max.y <= panel.min.y + 0.002f || piece.min.y >= panel.max.y - 0.002f) return;
        if (piece.max[axis] <= panel.min[axis] - Clear || piece.min[axis] >= panel.max[axis] + Clear) return;
        float side = Mathf.Sign(piece.center[axis] - panel.center[axis]);
        float by = side > 0f ? panel.max[axis] + Clear - piece.min[axis] : piece.max[axis] - (panel.min[axis] - Clear);
        if (by <= 0f || by > 0.6f) return;
        var move = Vector3.zero;
        move[axis] = side * by;
        t.position += ship.TransformVector(move);
    }

    /// <summary>Toward the ship's centre line by this many metres.</summary>
    static void Inboard(Transform ship, Transform t, float by)
    {
        var local = ship.InverseTransformPoint(t.position);
        local.x -= Mathf.Sign(local.x) * by;
        t.position = ship.TransformPoint(local);
    }
}
