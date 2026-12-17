using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The three floors stacked over the deck you play on were scenery only: no colliders and no way up except the Purser's
/// office. This opens them at runtime, without touching the ShipDeck prefab (Samprity's):
///   Floor 2, the passenger deck: a door from the office landing into the cabin corridor. Every cabin can be walked
///     into. One cabin by the office door is a broom closet (the Stanley Parable's broom closet, see StanleyEvents).
///   Floor 3, the officers' deck: up a stair built into the port stern cabin of floor 2. The Captain's cabin is at the
///     bow end, port side.
///   The top deck: up a stair in the starboard stern cabin of floor 3. Railings all round, lifeboats, the funnel.
/// The colliders are added two frames in, after CrewRoster has baked the NavMesh from the scene's colliders, so the
/// bots keep to the deck. RoofFade is told which floor each group stands on, so the floor you are on stays drawn.
/// Also tidies the faces OverlapScan found lying on top of each other upstairs (walls flush with the floors, the
/// partitions inside the end walls) and a few big ones on the deck.
/// Coordinates are ship-local, as ShipDeckBuilder lays them out: cabin floors at 3.6 and 6.5 and the top deck at 9.4
/// (0.2 m slabs), bays every 8 m from z 8 to z 64, cabin walls 2.7 m high.
/// </summary>
public class UpperDecksOpen : MonoBehaviour
{
    /// <summary>The walking surfaces, ship-local Y.</summary>
    public const float Floor2 = 3.7f, Floor3 = 6.6f, Top = 9.5f;
    const float From = 8f, To = 64f, Half = 6.6f, FloorHalf = 6.59f, TopHalf = 6.75f;
    static readonly float[] Bays = { 8f, 16f, 24f, 32f, 40f, 48f, 56f };

    public const string CabinsRoom = "Cabins", OfficersRoom = "OfficersDeck", TopRoom = "TopDeck",
        ClosetRoom = "BroomCloset", CaptainCabinRoom = "CaptainCabin";

    // Ship-local spots the narration and the props use.
    public static readonly Vector3 OfficeDoor = new Vector3(0.84f, Floor2, 52.7f);
    public static readonly Vector3 StairAFoot = new Vector3(-5.9f, Floor2, 9.1f), StairATop = new Vector3(-1.9f, Floor3, 9.1f);
    public static readonly Vector3 StairBFoot = new Vector3(5.9f, Floor3, 9.1f), StairBTop = new Vector3(1.9f, Top, 9.1f);
    /// <summary>The broom closet: floor 2, port, the cabin opposite the office door, walled down to 1.5 m.</summary>
    public static readonly Vector3 ClosetMin = new Vector3(-2.65f, Floor2, 48.11f), ClosetMax = new Vector3(-1.11f, Floor2 + 2.7f, 51.99f);
    /// <summary>The Captain's cabin: floor 3, port, the bow end.</summary>
    public static readonly Vector3 CabinMin = new Vector3(-6.36f, Floor3, 56.11f), CabinMax = new Vector3(-1.11f, Floor3 + 2.7f, 59.99f);
    public static readonly Vector3 CaptainDesk = new Vector3(-2.3f, Floor3, 56.5f);

    public static UpperDecksOpen Instance { get; private set; }
    public static bool Ready => Instance != null && Instance.ready;
    public Transform Ship => ship;

    bool ready;
    Transform ship, upper, root;
    Material wood, cream, brass, paint;
    Font font;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || Instance != null) return;
        new GameObject("[UpperDecksOpen]").AddComponent<UpperDecksOpen>();
    }

    void Awake() => Instance = this;
    void OnDestroy() { if (Instance == this) Instance = null; }

    /// <summary>0 the deck you play on, 1 floor 2, 2 floor 3, 3 the top deck.</summary>
    public static int FloorAt(Vector3 world)
    {
        if (Instance == null || Instance.ship == null) return 0;
        var p = Instance.ship.InverseTransformPoint(world);
        if (p.z < From - 1f || p.z > To + 1f || Mathf.Abs(p.x) > TopHalf + 0.4f) return 0;
        if (p.y >= Top - 0.6f) return 3;
        if (p.y >= Floor3 - 0.6f) return 2;
        if (p.y >= Floor2 - 0.45f) return 1;
        return 0;
    }

    public static bool IsUpstairsRoom(string room) =>
        room == CabinsRoom || room == OfficersRoom || room == TopRoom || room == ClosetRoom || room == CaptainCabinRoom;

    /// <summary>A ship-local point in the world, or the point itself before the ship is found.</summary>
    public static Vector3 World(Vector3 local) => Instance != null && Instance.ship != null ? Instance.ship.TransformPoint(local) : local;

    public static Vector3 Local(Vector3 world) => Instance != null && Instance.ship != null ? Instance.ship.InverseTransformPoint(world) : world;

    IEnumerator Start()
    {
        // CrewRoster bakes the NavMesh from the scene's colliders in its Start. These floors stay off it.
        yield return null;
        yield return null;
        var mood = FindAnyObjectByType<PartMood>();
        if (mood == null || !Build(mood.transform)) yield break;
        ready = true;
        Debug.Log("[UpperDecks] Floor 2, floor 3 and the top deck are open.");
    }

    /// <summary>Opens the floors on this ship. Also used in edit mode by UpperDecksScan (OverlapScan on the result).</summary>
    public bool Build(Transform shipRoot)
    {
        ship = shipRoot;
        upper = ship.Find("UpperDecks");
        if (upper == null) { Debug.LogWarning("[UpperDecks] No UpperDecks under the ship: the upper floors stay closed."); return false; }

        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        root = new GameObject("UpperDecksOpen").transform;
        root.SetParent(ship, false);
        PickMaterials();
        Tidy(ship);
        CutStairs();
        MakeWalkable();
        OpenOfficeDoor();
        BuildBroomCloset();
        BuildCaptainCabin();
        BuildTopDeckEnds();
        BuildRooms();
        BuildLights();
        BuildSigns();
        foreach (var fade in upper.GetComponentsInChildren<RoofFade>(true))
        {
            fade.standY = fade.name == "Cabins" ? Floor2 : fade.name.StartsWith("Cabins") ? Floor3 : fade.name == "TopDeck" ? Top : float.PositiveInfinity;
            fade.Refresh();
        }
        return true;
    }

    Transform Bay(float z, string group) => upper.Find($"Bay_{z:0}/{group}");

    void PickMaterials()
    {
        var cabins = Bay(8f, "Cabins");
        wood = MaterialOf(cabins, "Floor");
        cream = MaterialOf(cabins, "Partition");
        paint = MaterialOf(cabins, "OuterWall");
        brass = MaterialOf(Bay(8f, "TopDeck"), "Rail");
        if (cream == null) cream = paint;
        if (wood == null) wood = cream;
        if (brass == null) brass = wood;
    }

    static Material MaterialOf(Transform group, string child)
    {
        var t = group != null ? group.Find(child) : null;
        var r = t != null ? t.GetComponent<Renderer>() : null;
        return r != null ? r.sharedMaterial : null;
    }

    // ---------- Overlaps (OverlapScan) ----------

    /// <summary>Parts that sat inside each other or shared a face (OverlapScan), on this ship. Also run on the main
    /// menu's ship (ShipTidy) and by UpperDecksScan. Safe to call once per ship.</summary>
    public static void Tidy(Transform ship)
    {
        if (ship == null || ship.Find("UpperDecksTidied") != null) return;
        new GameObject("UpperDecksTidied").transform.SetParent(ship, false);
        var upper = ship.Find("UpperDecks");
        Transform Bay(float z, string group) => upper != null ? upper.Find($"Bay_{z:0}/{group}") : null;
        ShipTidy.MainDeck(ship);
        foreach (float z in Bays)
            foreach (var name in new[] { "Cabins", "Cabins_2" })
            {
                var g = Bay(z, name);
                if (g == null) continue;
                foreach (Transform c in g)
                {
                    switch (c.name)
                    {
                        case "Partition":
                            // The stern bay's first partition sat inside the end wall.
                            if (Mathf.Abs(c.localPosition.z - (From + 0.05f)) < 0.02f) { c.gameObject.SetActive(false); break; }
                            // From the corridor wall to the outer wall's inside face, so it no longer pokes through either.
                            float side = Mathf.Sign(c.localPosition.x);
                            const float x0 = 1.12f, x1 = 6.34f;
                            c.localPosition = new Vector3(side * (x0 + x1) * 0.5f, c.localPosition.y, c.localPosition.z);
                            c.localScale = new Vector3(x1 - x0, c.localScale.y, c.localScale.z);
                            Shrink(c, 0.008f);
                            break;
                        case "CorridorWall":
                        case "OuterWall":
                            // 4 mm clear of the floor below and the ceiling above: their faces met exactly.
                            Shrink(c, 0.008f);
                            break;
                        case "EndWall":
                            // Ends inside the side walls, and a few mm lower than them, so the tops don't fight.
                            Shrink(c, 0.034f);
                            c.localScale = new Vector3(13f, c.localScale.y, c.localScale.z);
                            break;
                        case "Fascia":
                            // Its top met the cabin floor's ends: stop it just under the slab.
                            bool end = c.localScale.x > 1f;
                            if (end) c.localScale = new Vector3(13f, c.localScale.y, c.localScale.z);
                            SetTop(c, end ? 3.48f : 3.496f);
                            break;
                    }
                }
            }

        var walls = ship.Find("RecordsDeck/Walls");
        if (walls != null)
        {
            foreach (Transform c in walls) if (c.name == "OuterWall") Shrink(c, 0.008f);
            // The office bulkheads ran into the outer wall and the shaft guard.
            SpanX(walls.Find("ForwardBulkhead"), 0.92f, 6.34f);
            SpanX(walls.Find("AftBulkhead"), 2.92f, 6.34f);
        }

        foreach (float z in Bays)
        {
            var stack = Bay(z, "TopDeck")?.Find("Funnel2/Stack");
            if (stack != null) stack.localPosition += new Vector3(0f, 0.015f, 0f); // its bottom sat on the base's bottom
        }

        // On the deck: the grate pit sat a few mm under the grate and the stern deck.
        var floors = ship.Find("Floors");
        if (floors != null)
            foreach (Transform c in floors)
                if (c.name == "GratePit") c.localPosition += new Vector3(0f, -0.02f, 0f);

        // Floor 2 (UpperDecksScan.CheckClutter): the cabin rugs ran under the bed ends, the corridor runner ran into the
        // Purser's stair handrail and the office door's jambs, and the slab aft of his stairwell cut into the stair.
        foreach (float z in Bays)
        {
            var g = Bay(z, "Cabins");
            if (g == null) continue;
            foreach (Transform c in g)
            {
                if (!c.name.StartsWith("rug_")) continue;
                var p = c.localPosition;
                if (Mathf.Abs(p.x) < 0.5f)
                {
                    // Runner: narrower across the corridor (whichever of its own axes lies across the ship).
                    var across = c.InverseTransformDirection(ship.right);
                    var sc = c.localScale;
                    if (Mathf.Abs(across.x) > Mathf.Abs(across.z)) sc.x *= 0.72f; else sc.z *= 0.72f;
                    c.localScale = sc;
                }
                else c.position += ship.forward * 0.45f; // cabin rug: its corner sat under the bed's foot
            }
        }
        // Top deck chairs: the back rest was tilted the wrong way (its high end on the seat, sloping down to the deck),
        // so from a distance it read as a loose plank lying beside the chair (mentor: props floating). Lean it back.
        foreach (float z in Bays)
        {
            var top = Bay(z, "TopDeck");
            if (top == null) continue;
            foreach (Transform c in top)
            {
                if (c.name != "DeckChair") continue;
                var back = c.Find("Back");
                if (back != null) back.localRotation = Quaternion.Euler(35f, 0f, 0f);
            }
        }
        var stair = ship.Find("RecordsDeck/RecordsStair");
        var aft = Bay(40f, "Cabins")?.Find("AftCeiling");
        if (stair != null && aft != null) TrimClear(ship, aft, stair);
        // Furniture standing where the Purser's stair comes up through floor 2 goes.
        if (stair != null)
            foreach (float z in Bays)
            {
                var g = Bay(z, "Cabins");
                if (g == null) continue;
                foreach (Transform c in g)
                {
                    if (!(c.name.StartsWith("rug_") || c.name.StartsWith("bed_") || c.name.StartsWith("cabinet_"))) continue;
                    var r = c.GetComponentInChildren<Renderer>();
                    if (r == null) continue;
                    var box = ShipBox(ship, r);
                    foreach (var o in stair.GetComponentsInChildren<Renderer>())
                    {
                        var sb = ShipBox(ship, o);
                        if (box.max.x > sb.min.x && box.min.x < sb.max.x && box.max.z > sb.min.z && box.min.z < sb.max.z
                            && box.max.y > sb.min.y && box.min.y < sb.max.y) { c.gameObject.SetActive(false); break; }
                    }
                }
            }
    }

    /// <summary>Cuts a box-shaped part back along its shortest overlap with another group's parts, 1 cm clear.</summary>
    static void TrimClear(Transform ship, Transform part, Transform others)
    {
        var r = part.GetComponent<Renderer>();
        if (r == null) return;
        for (int pass = 0; pass < 3; pass++)
            foreach (var o in others.GetComponentsInChildren<Renderer>())
            {
                Bounds a = ShipBox(ship, r), b = ShipBox(ship, o);
                float best = float.MaxValue; int axis = -1; float sign = 0f;
                for (int k = 0; k < 3; k++)
                {
                    float cut = Mathf.Min(a.max[k], b.max[k]) - Mathf.Max(a.min[k], b.min[k]);
                    if (cut <= 0.005f) { axis = -1; break; }
                    if (k == 1) continue; // never in height: these are floors
                    if (cut < best) { best = cut; axis = k; sign = a.center[k] < b.center[k] ? 1f : -1f; }
                }
                if (axis < 0 || best > 0.4f) continue;
                // Shrink along that ship axis, keeping the far side where it is.
                var local = part.localScale;
                var along = part.parent.InverseTransformVector(ship.TransformVector(Vector3.right * (axis == 0 ? 1 : 0) + Vector3.forward * (axis == 2 ? 1 : 0)));
                int li = Mathf.Abs(along.x) > Mathf.Abs(along.z) ? 0 : 2;
                float size = a.size[axis], keep = size - best - 0.01f;
                if (keep < 0.1f) continue;
                local[li] *= keep / size;
                part.localScale = local;
                var shift = Vector3.zero;
                shift[axis] = -sign * (best + 0.01f) * 0.5f;
                part.position += ship.TransformVector(shift);
            }
    }

    static Bounds ShipBox(Transform ship, Renderer r)
    {
        var w = r.bounds;
        var box = new Bounds(ship.InverseTransformPoint(w.min), Vector3.zero);
        for (int k = 1; k < 8; k++)
            box.Encapsulate(ship.InverseTransformPoint(new Vector3((k & 1) != 0 ? w.max.x : w.min.x, (k & 2) != 0 ? w.max.y : w.min.y, (k & 4) != 0 ? w.max.z : w.min.z)));
        return box;
    }

    static void Shrink(Transform t, float by) => t.localScale = new Vector3(t.localScale.x, t.localScale.y - by, t.localScale.z);

    static void SetTop(Transform t, float top)
    {
        float bottom = t.localPosition.y - t.localScale.y * 0.5f;
        if (top <= bottom) return;
        t.localScale = new Vector3(t.localScale.x, top - bottom, t.localScale.z);
        t.localPosition = new Vector3(t.localPosition.x, (top + bottom) * 0.5f, t.localPosition.z);
    }

    static void SpanX(Transform t, float x0, float x1)
    {
        if (t == null) return;
        t.localPosition = new Vector3((x0 + x1) * 0.5f, t.localPosition.y, t.localPosition.z);
        t.localScale = new Vector3(x1 - x0, t.localScale.y, t.localScale.z);
    }

    // ---------- Stairs ----------

    void CutStairs()
    {
        // Floor 2 to floor 3: the port stern cabin. Floor 3's slab opens over it.
        var f2 = Bay(8f, "Cabins");
        var f3 = Bay(8f, "Cabins_2");
        var top = Bay(8f, "TopDeck");
        if (f2 == null || f3 == null || top == null) return;

        HideAt(f2, "bed_", -4.6f, 9.2f);
        HideAt(f3, "bed_", -4.6f, 9.2f);
        HideAt(f3, "rug_", -2.9f, 10.2f);
        HideAt(f2, "cabinet_", -5.2f, 11.3f); // it stood in the way to the foot of the stair
        var floor3 = f3.Find("Floor");
        if (floor3 != null) floor3.gameObject.SetActive(false);
        float y3 = Floor3 - 0.1f;
        Slab(f3, "Floor_Bow", -FloorHalf, FloorHalf, 10f, 16f, y3);
        Slab(f3, "Floor_Starboard", -1.95f, FloorHalf, From, 10f, y3);
        Slab(f3, "Floor_UnderWall", -FloorHalf, -6.36f, From, 10f, y3);
        Slab(f3, "Floor_UnderEnd", -6.36f, -1.95f, From, 8.12f, y3);
        Stair(f2, "Stair_ToFloor3", new Vector3(-6.3f, Floor2, 9.1f), new Vector3(-1.9f, Floor3, 9.1f), 1.6f, +1f);
        Rail(f3, "StairwellRail", new Vector3(-6.36f, Floor3, 10.05f), new Vector3(-1.95f, Floor3, 10.05f), wood);

        // Floor 3 to the top deck: the starboard stern cabin. The top deck opens over it.
        HideAt(f3, "bed_", 4.6f, 9.2f);
        HideAt(f3, "cabinet_", 5.2f, 11.3f);
        foreach (Transform c in top)
            if (c.name == "DeckChair" && Mathf.Abs(c.localPosition.x - 2.6f) < 0.1f && Mathf.Abs(c.localPosition.z - 9.5f) < 0.1f)
                c.gameObject.SetActive(false);
        var deck = top.Find("Deck");
        if (deck != null) deck.gameObject.SetActive(false);
        float yt = Top - 0.1f;
        Slab(top, "Deck_Bow", -TopHalf, TopHalf, 10f, 16f, yt);
        Slab(top, "Deck_Port", -TopHalf, 1.95f, From, 10f, yt);
        Slab(top, "Deck_Rail", 6.3f, TopHalf, From, 10f, yt);
        Slab(top, "Deck_Stern", 1.95f, 6.3f, From, 8.15f, yt);
        Stair(f3, "Stair_ToTopDeck", new Vector3(6.3f, Floor3, 9.1f), new Vector3(1.9f, Top, 9.1f), 1.6f, +1f);
        Rail(top, "HatchRail", new Vector3(1.95f, Top, 10.05f), new Vector3(6.3f, Top, 10.05f), brass);
    }

    static void HideAt(Transform group, string prefix, float x, float z)
    {
        foreach (Transform c in group)
            if (c.name.StartsWith(prefix) && Mathf.Abs(c.localPosition.x - x) < 0.15f && Mathf.Abs(c.localPosition.z - z) < 0.15f)
                c.gameObject.SetActive(false);
    }

    /// <summary>A floor slab (0.2 m) between two X and two Z, with a collider. y: its centre.</summary>
    void Slab(Transform parent, string name, float x0, float x1, float z0, float z1, float y)
    {
        Box(parent, name, new Vector3((x0 + x1) * 0.5f, y, (z0 + z1) * 0.5f), new Vector3(x1 - x0, 0.2f, z1 - z0), wood, true);
    }

    /// <summary>
    /// A stair like the Records flight: one hidden ramp to walk on, visible treads, stringers, a handrail and an
    /// invisible barrier on each side. openSide: the side (+1 = +Z) whose lower quarter stays open, so you can step on
    /// from beside the foot when it starts against a wall.
    /// </summary>
    void Stair(Transform parent, string name, Vector3 bottom, Vector3 top, float width, float openSide)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        Vector3 flat = top - bottom; flat.y = 0f;
        float run = flat.magnitude, rise = top.y - bottom.y, len = Mathf.Sqrt(run * run + rise * rise);
        var yaw = Quaternion.LookRotation(flat / run);
        var slope = yaw * Quaternion.Euler(-Mathf.Atan2(rise, run) * Mathf.Rad2Deg, 0f, 0f);
        var centre = (bottom + top) * 0.5f;
        var normal = slope * Vector3.up;

        var ramp = Box(t, "Ramp", centre - normal * 0.08f, new Vector3(width, 0.16f, len + 0.02f), wood, true, slope);
        ramp.GetComponent<Renderer>().enabled = false;
        int steps = Mathf.Max(4, Mathf.RoundToInt(rise / 0.18f));
        for (int i = 0; i < steps; i++)
        {
            var p = Vector3.Lerp(bottom, top, (i + 0.5f) / steps);
            Box(t, "Tread", p - Vector3.up * 0.08f, new Vector3(width, 0.16f, run / steps + 0.01f), wood, false, yaw);
        }
        var right = yaw * Vector3.right;
        foreach (float s in new[] { -1f, 1f })
        {
            // Which world side this is: +1 when it points to +Z.
            float worldSide = Mathf.Sign(Vector3.Dot(right * s, Vector3.forward));
            float from = worldSide == Mathf.Sign(openSide) ? 0.25f : 0f;
            var a = Vector3.Lerp(bottom, top, from);
            var c = (a + top) * 0.5f;
            float l = len * (1f - from);
            var edge = right * s * (width * 0.5f + 0.05f);
            Box(t, "Stringer", c + edge - normal * 0.1f, new Vector3(0.1f, 0.3f, l - 0.12f), brass, false, slope);
            Box(t, "Handrail", c + edge + Vector3.up * 0.95f, new Vector3(0.08f, 0.08f, l), wood, false, slope);
            var barrier = Box(t, "Barrier", c + edge + Vector3.up * 0.5f, new Vector3(0.1f, 1f, l), wood, true, slope);
            barrier.GetComponent<Renderer>().enabled = false;
            for (int k = 0; k <= 3; k++)
            {
                var post = Vector3.Lerp(a, top, (k + 0.15f) / 3.3f);
                Box(t, "Post", post + edge + Vector3.up * 0.47f, new Vector3(0.06f, 0.94f, 0.06f), brass, false);
            }
        }
    }

    /// <summary>A guard rail along the floor from a to b: posts, a top bar, a mid bar and a 1 m invisible barrier.</summary>
    void Rail(Transform parent, string name, Vector3 a, Vector3 b, Material mat)
    {
        var t = new GameObject(name).transform;
        t.SetParent(parent, false);
        var d = b - a;
        float len = d.magnitude;
        var rot = Quaternion.LookRotation(d / len);
        var mid = (a + b) * 0.5f;
        Box(t, "Bar", mid + Vector3.up * 0.95f, new Vector3(0.07f, 0.07f, len), mat, false, rot);
        Box(t, "MidBar", mid + Vector3.up * 0.5f, new Vector3(0.04f, 0.04f, len), mat, false, rot);
        int posts = Mathf.Max(2, Mathf.CeilToInt(len / 1f) + 1);
        for (int i = 0; i < posts; i++)
            Box(t, "Post", Vector3.Lerp(a, b, i / (posts - 1f)) + Vector3.up * 0.46f, new Vector3(0.06f, 0.92f, 0.06f), mat, false);
        var wall = Box(t, "Barrier", mid + Vector3.up * 0.55f, new Vector3(0.1f, 1.1f, len), mat, true, rot);
        wall.GetComponent<Renderer>().enabled = false;
    }

    // ---------- Colliders ----------

    void MakeWalkable()
    {
        foreach (float z in Bays)
        {
            foreach (var name in new[] { "Cabins", "Cabins_2" })
            {
                var g = Bay(z, name);
                if (g == null) continue;
                foreach (Transform c in g)
                {
                    if (!c.gameObject.activeSelf) continue;
                    switch (c.name)
                    {
                        case "Floor": case "OuterWall": case "CorridorWall": case "Partition": case "EndWall":
                            AddBox(c);
                            break;
                        default:
                            if (c.name.StartsWith("bed_") || c.name.StartsWith("cabinet_")) FitBox(c);
                            break;
                    }
                }
            }
            var top = Bay(z, "TopDeck");
            if (top == null) continue;
            foreach (Transform c in top)
            {
                if (!c.gameObject.activeSelf) continue;
                switch (c.name)
                {
                    case "Deck": case "SkylightBase": case "Deckhouse": AddBox(c); break;
                    case "Lifeboat": case "Ventilator": case "DeckChair": case "Funnel2": FitBox(c); break;
                    case "PitchedRoof": // solid, or the follow camera swings up inside the deckhouse roof
                        foreach (var r in c.GetComponentsInChildren<MeshRenderer>(true))
                            if (r.name == "Slab" || r.name == "EaveTrim") AddBox(r.transform);
                            else if (r.name == "Gable" && r.GetComponent<Collider>() == null) r.gameObject.AddComponent<MeshCollider>();
                        break;
                }
            }
        }
        // The top deck's sides: the brass rails are only a bar, so an invisible wall keeps you aboard.
        foreach (float side in new[] { -1f, 1f })
        {
            var w = Box(root, "TopDeckSide", new Vector3(side * 6.68f, Top + 0.6f, (From + To) * 0.5f), new Vector3(0.1f, 1.2f, To - From), wood, true);
            w.GetComponent<Renderer>().enabled = false;
        }
    }

    static void AddBox(Transform t)
    {
        if (t.GetComponent<Collider>() == null) t.gameObject.AddComponent<BoxCollider>();
    }

    /// <summary>A box collider round everything a model draws, in its own space.</summary>
    static void FitBox(Transform t)
    {
        if (t.GetComponent<Collider>() != null) return;
        bool any = false;
        var b = new Bounds();
        foreach (var mf in t.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var p = t.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!any) { b = new Bounds(p, Vector3.zero); any = true; }
                else b.Encapsulate(p);
            }
        }
        if (!any) return;
        var box = t.gameObject.AddComponent<BoxCollider>();
        box.center = b.center;
        box.size = b.size;
    }

    // ---------- The office door ----------

    void OpenOfficeDoor()
    {
        var bulk = ship.Find("RecordsDeck/Walls/PortBulkhead");
        if (bulk == null) return;
        var parent = bulk.parent;
        var r = bulk.GetComponent<Renderer>();
        var mat = r != null ? r.sharedMaterial : cream;
        Vector3 c = bulk.localPosition, s = bulk.localScale;
        float z0 = c.z - s.z * 0.5f, z1 = c.z + s.z * 0.5f, y0 = c.y - s.y * 0.5f, y1 = c.y + s.y * 0.5f;
        const float d0 = 52.2f, d1 = 53.2f, doorTop = Floor2 + 2.1f;
        bulk.gameObject.SetActive(false);
        int layer = bulk.gameObject.layer;
        var a = Box(parent, "PortBulkhead_Aft", new Vector3(c.x, c.y, (z0 + d0) * 0.5f), new Vector3(s.x, s.y, d0 - z0), mat, true);
        var b = Box(parent, "PortBulkhead_Bow", new Vector3(c.x, c.y, (d1 + z1) * 0.5f), new Vector3(s.x, s.y, z1 - d1), mat, true);
        var l = Box(parent, "PortBulkhead_Lintel", new Vector3(c.x, (doorTop + y1) * 0.5f, (d0 + d1) * 0.5f), new Vector3(s.x, y1 - doorTop, d1 - d0), mat, true);
        // A dark wood frame, a little proud of the wall each side, so the doorway reads as a door.
        var j0 = Box(parent, "DoorJamb", new Vector3(c.x, (y0 + doorTop) * 0.5f, d0 + 0.05f), new Vector3(s.x + 0.06f, doorTop - y0, 0.1f), wood, false);
        var j1 = Box(parent, "DoorJamb", new Vector3(c.x, (y0 + doorTop) * 0.5f, d1 - 0.05f), new Vector3(s.x + 0.06f, doorTop - y0, 0.1f), wood, false);
        var head = Box(parent, "DoorHead", new Vector3(c.x, doorTop - 0.05f, (d0 + d1) * 0.5f), new Vector3(s.x + 0.06f, 0.1f, d1 - d0 - 0.2f), wood, false);
        foreach (var go in new[] { a, b, l, j0, j1, head }) go.layer = layer;
    }

    // ---------- The broom closet ----------

    void BuildBroomCloset()
    {
        var g = Bay(48f, "Cabins");
        if (g == null) return;
        HideAt(g, "rug_", -2.9f, 50.65f); // where Tidy left it (moved 0.45 m forward off the bed)
        var t = new GameObject("BroomCloset").transform;
        t.SetParent(g, false);
        float F = Floor2;
        // The wall that makes a cabin a closet: into the partitions at both ends, 4 mm clear of the floor and ceiling.
        Box(t, "ClosetWall", new Vector3(-2.7f, F + 1.35f, 50.05f), new Vector3(0.1f, 2.692f, 3.88f), cream, true); // between the partitions, not into them
        Box(t, "Shelf", new Vector3(-2.47f, F + 1.45f, 50.05f), new Vector3(0.36f, 0.04f, 2.2f), wood, true);
        var grey = Tint(cream, new Color(0.45f, 0.47f, 0.5f));
        var straw = Tint(cream, new Color(0.78f, 0.63f, 0.33f));
        foreach (float z in new[] { 49.3f, 50.6f })
            Cyl(t, "Bucket", new Vector3(-2.47f, F + 1.57f, z), new Vector3(0.24f, 0.1f, 0.24f), grey, Quaternion.identity);
        Cyl(t, "MopBucket", new Vector3(-1.75f, F + 0.18f, 48.7f), new Vector3(0.42f, 0.18f, 0.42f), grey, Quaternion.identity);
        Cyl(t, "MopHandle", new Vector3(-1.85f, F + 0.85f, 48.75f), new Vector3(0.035f, 0.7f, 0.035f), wood, Quaternion.Euler(0f, 0f, 14f));
        // The broom, leaning in the corner. SideJobs puts its "Inspect the broom" on it.
        Cyl(t, "BroomHandle", new Vector3(-2.38f, F + 0.78f, 51.55f), new Vector3(0.035f, 0.72f, 0.035f), wood, Quaternion.Euler(-10f, 0f, 0f));
        Box(t, "BroomHead", new Vector3(-2.38f, F + 0.1f, 51.68f), new Vector3(0.32f, 0.2f, 0.09f), straw, false);
        var bulb = new GameObject("ClosetBulb").AddComponent<Light>();
        bulb.transform.SetParent(t, false);
        bulb.transform.localPosition = new Vector3(-1.9f, F + 2.3f, 50f);
        bulb.type = LightType.Point;
        bulb.color = new Color(1f, 0.85f, 0.6f);
        bulb.range = 2.6f;
        bulb.intensity = 0.9f;
        bulb.shadows = LightShadows.None;
    }

    // ---------- The Captain's cabin ----------

    void BuildCaptainCabin()
    {
        var g = Bay(56f, "Cabins_2");
        if (g == null) return;
        var t = new GameObject("CaptainCabin").transform;
        t.SetParent(g, false);
        var d = CaptainDesk;
        Box(t, "Desk", d + new Vector3(0f, 0.38f, 0f), new Vector3(1.2f, 0.76f, 0.6f), wood, true);
        var bottle = Tint(cream, new Color(0.16f, 0.36f, 0.2f));
        Cyl(t, "Bottle", d + new Vector3(0.38f, 0.9f, 0.05f), new Vector3(0.08f, 0.14f, 0.08f), bottle, Quaternion.identity);
        // The bottle is full. The seal is unbroken.
        Cyl(t, "Seal", d + new Vector3(0.38f, 1.055f, 0.05f), new Vector3(0.05f, 0.015f, 0.05f), Tint(cream, new Color(0.62f, 0.12f, 0.1f)), Quaternion.identity);
        Box(t, "Chair", d + new Vector3(0f, 0.25f, 0.65f), new Vector3(0.48f, 0.5f, 0.48f), wood, true);
        var lamp = new GameObject("CabinLamp").AddComponent<Light>();
        lamp.transform.SetParent(t, false);
        lamp.transform.localPosition = new Vector3(-3.4f, Floor3 + 2.2f, 58f);
        lamp.type = LightType.Point;
        lamp.color = new Color(1f, 0.74f, 0.48f);
        lamp.range = 3.6f;
        lamp.intensity = 1.1f;
        lamp.shadows = LightShadows.None;
    }

    // ---------- The top deck ----------

    void BuildTopDeckEnds()
    {
        // Rails across the stern and bow ends: the sides had them, the ends dropped straight to the deck below.
        Rail(root, "SternRail", new Vector3(-6.62f, Top, From + 0.08f), new Vector3(6.62f, Top, From + 0.08f), brass);
        Rail(root, "BowRail", new Vector3(-6.62f, Top, To - 0.08f), new Vector3(6.62f, Top, To - 0.08f), brass);
    }

    // ---------- Rooms, lights, signs ----------

    void BuildRooms()
    {
        // Smallest first: RoomVolume.RoomAt answers with the first room that contains the spot.
        Room(ClosetRoom, ClosetMin, ClosetMax);
        Room(CaptainCabinRoom, CabinMin, CabinMax);
        Room(CabinsRoom, new Vector3(-Half, Floor2 - 0.3f, From), new Vector3(Half, Floor3 - 0.6f, To));
        Room(OfficersRoom, new Vector3(-Half, Floor3 - 0.6f, From), new Vector3(Half, Top - 0.6f, To));
        Room(TopRoom, new Vector3(-TopHalf, Top - 0.6f, From), new Vector3(TopHalf, Top + 3f, To));
    }

    void Room(string id, Vector3 min, Vector3 max)
    {
        var go = new GameObject("Room_" + id);
        go.SetActive(false);
        go.transform.SetParent(root, false);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.center = (min + max) * 0.5f;
        box.size = max - min;
        go.AddComponent<RoomVolume>().roomId = id;
        go.SetActive(true);
    }

    void BuildLights()
    {
        foreach (float y in new[] { Floor2, Floor3 })
            foreach (float z in new[] { 12f, 28f, 44f, 60f })
            {
                var l = new GameObject("CorridorLamp").AddComponent<Light>();
                l.transform.SetParent(root, false);
                l.transform.localPosition = new Vector3(0f, y + 2.2f, z);
                l.type = LightType.Point;
                l.color = new Color(1f, 0.82f, 0.6f);
                l.range = 5f;
                l.intensity = 1.2f;
                l.shadows = LightShadows.None;
            }
    }

    void BuildSigns()
    {
        // Beside the doorways (the cabin doors are open gaps, nothing over them). The port corridor wall's face is at
        // x -0.99, the starboard one's at +0.99, the office bulkhead's landing face at +0.91.
        Sign(Bay(48f, "Cabins"), "BROOM CLOSET", new Vector3(-0.98f, Floor2 + 1.9f, 50.6f), -90f, 0.9f);
        Sign(Bay(48f, "Cabins"), "<<  STAIRS UP  (STERN)", new Vector3(-0.98f, Floor2 + 1.45f, 49.0f), -90f, 1.5f);
        Sign(Bay(48f, "Cabins"), "PASSENGER DECK", new Vector3(0.92f, Floor2 + 2.3f, 52.7f), -90f, 1.1f);
        Sign(Bay(8f, "Cabins"), "STAIRS UP", new Vector3(-0.98f, Floor2 + 1.8f, 10.6f), -90f, 0.8f);
        Sign(Bay(8f, "Cabins_2"), "TOP DECK", new Vector3(0.98f, Floor3 + 1.8f, 10.6f), 90f, 0.8f);
        Sign(Bay(56f, "Cabins_2"), "CAPTAIN", new Vector3(-0.98f, Floor3 + 1.8f, 58.6f), -90f, 0.8f);
    }

    /// <summary>A brass plate with black capitals. yaw -90 faces +X (read from the corridor on a port wall).</summary>
    void Sign(Transform parent, string text, Vector3 at, float yaw, float width)
    {
        var t = new GameObject("Sign_" + text).transform;
        t.SetParent(parent != null ? parent : root, false);
        t.localPosition = at;
        t.localRotation = Quaternion.Euler(0f, yaw, 0f);
        Box(t, "Plate", Vector3.zero, new Vector3(width, 0.2f, 0.02f), brass, false);
        var label = new GameObject("Text").AddComponent<TextMesh>();
        label.transform.SetParent(t, false);
        label.transform.localPosition = new Vector3(0f, 0f, -0.012f);
        label.font = font;
        label.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        label.text = text;
        label.fontSize = 64;
        label.characterSize = 0.018f;
        label.anchor = TextAnchor.MiddleCenter;
        label.alignment = TextAlignment.Center;
        label.color = new Color(0.08f, 0.07f, 0.06f);
    }

    // ---------- Building blocks ----------

    GameObject Box(Transform parent, string name, Vector3 local, Vector3 size, Material mat, bool solid, Quaternion? rot = null)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localRotation = rot ?? Quaternion.identity;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        if (!solid) Kill(go.GetComponent<Collider>());
        return go;
    }

    void Cyl(Transform parent, string name, Vector3 local, Vector3 size, Material mat, Quaternion rot)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localRotation = rot;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        Kill(go.GetComponent<Collider>());
    }

    static void Kill(Object o)
    {
        if (Application.isPlaying) Destroy(o);
        else DestroyImmediate(o);
    }

    /// <summary>A copy of a material in another colour (both colour names the stylized shaders use).</summary>
    static Material Tint(Material from, Color c)
    {
        var m = new Material(from);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", null);
        return m;
    }
}
