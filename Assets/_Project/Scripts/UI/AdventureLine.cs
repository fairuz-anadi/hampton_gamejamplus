using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// The Promised Port Adventure Line (after The Stanley Parable's Adventure Line). It addresses the playtest note that
/// players don't know where to go. While a player has an order in Parts 1-2, a painted line runs along the deck from
/// their feet to the order's station, following the NavMesh through doorways and up stairs. Carry orders lead to the
/// pickup first, then to the delivery, which is the same target as TaskPointer. A bright band slides along it toward
/// the station. The line fades out within a few metres of the station, where the station's own prompt takes over.
/// The Captain introduces it once ("Follow the line. It's yellow.").
/// On an off order in Part 2 the line still leads to the station, but a faint pencil-grey branch peels off toward the
/// rail on Grey Cove's bearing. The first time it shows, the player thinks "Why does it run north?". The Captain never
/// mentions it. There is no line in Part 3 or at the iceberg, because by then he has stopped guiding anyone.
/// Spawns itself in gameplay scenes and touches no scene, prefab or shared script.
/// Set AdventureLine.Enabled = false to turn it off.
/// </summary>
public class AdventureLine : MonoBehaviour
{
    /// <summary>Turns the line off everywhere (it hides at once).</summary>
    public static bool Enabled = true;

    [Tooltip("Metres from the station where the line has faded out and the station prompt takes over.")]
    public float hideWithin = 3.2f;
    public float width = 0.16f;
    [Tooltip("Height above the NavMesh, enough to stay clear of the floor without floating.")]
    public float lift = 0.05f;
    [Tooltip("Seconds between path refreshes.")]
    public float repath = 0.25f;
    [Tooltip("Metres per second the bright band travels toward the station.")]
    public float bandSpeed = 4f;
    [Tooltip("Furthest the Grey Cove branch reaches before stopping at the deck's edge.")]
    public float branchLength = 7f;
    [Tooltip("Matches GreyCoveOnHorizon.bearing: degrees off the bow.")]
    public float greyCoveBearing = 48f;

    public const string IntroLine = "Lost, {seat}? Follow the line. It's yellow. I picked yellow myself.\nYou're welcome.";
    public const string BranchThought = "Why does it run north?";

    static readonly Color Paint = new Color(1f, 0.8f, 0.28f);
    static readonly Color Shine = new Color(1f, 0.97f, 0.82f);
    static readonly Color Pencil = new Color(0.55f, 0.56f, 0.6f);

    static AdventureLine instance;
    static bool introducedThisSession;

    class Trail
    {
        public LineRenderer main, branch;
        public NavMeshPath path;
        public float nextPath, shown, travelled;
        public int orderId;
        public bool hasPath;
        public readonly List<Vector3> points = new List<Vector3>(16);
    }

    readonly List<Trail> trails = new List<Trail>(4);
    readonly List<ICrewActor> humans = new List<ICrewActor>(4);
    Material paintMat;
    Transform ship;
    bool thoughtShown;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[AdventureLine]").AddComponent<AdventureLine>();
    }

    void Awake()
    {
        instance = this;
        // The same shader BetterTogetherLink already ships with, so it's in the build. Opaque, coloured by vertex colour.
        paintMat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
    }

    void Start()
    {
        var mood = FindAnyObjectByType<PartMood>();
        ship = mood != null ? mood.transform : null;
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (paintMat != null) Destroy(paintMat);
    }

    void LateUpdate()
    {
        humans.Clear();
        foreach (var c in CrewRegistry.All) if (!c.IsBot) humans.Add(c);
        while (trails.Count < humans.Count) trails.Add(MakeTrail(trails.Count));

        var gm = GameManager.Instance;
        bool guiding = Enabled && gm != null && (gm.State == GameState.Part1 || gm.State == GameState.Part2);
        bool covered = Time.timeScale == 0f || PartCard.IsShowing || ChartView.IsOpen || ClueCloseUp.IsOpen || CaptainTalk.IsOpen;

        for (int i = 0; i < trails.Count; i++)
        {
            var t = trails[i];
            ActiveOrder order = null;
            Vector3? target = null;
            if (guiding && i < humans.Count) target = Target(humans[i], out order);

            bool far = target.HasValue && Flat(target.Value - humans[i].Position) > hideWithin;
            if (target.HasValue && far && (t.orderId != order.Id || Time.time >= t.nextPath))
            {
                t.orderId = order.Id;
                t.nextPath = Time.time + repath;
                t.hasPath = BuildPath(t, humans[i].Position, target.Value);
            }
            bool show = far && t.hasPath && !covered;
            t.shown = Mathf.MoveTowards(t.shown, show ? 1f : 0f, Time.unscaledDeltaTime * 4f);

            if (t.shown <= 0f || !t.hasPath)
            {
                t.main.enabled = t.branch.enabled = false;
                continue;
            }

            DrawMain(t);
            bool offOrder = order != null && order.Data.kind == OrderKind.Off && gm.State == GameState.Part2;
            DrawBranch(t, offOrder && show);
            if (show) MaybeSpeak(humans[i], offOrder && t.branch.enabled);
        }
    }

    /// <summary>Where the player's own order wants them now: the pickup, then the delivery once they hold the item.</summary>
    static Vector3? Target(ICrewActor actor, out ActiveOrder order)
    {
        order = OrderDirector.Instance != null ? OrderDirector.Instance.GetOrderFor(actor) : null;
        if (order == null || order.IsResolved || order.Data == null) return null;
        var type = order.Data.station;
        if (order.Data.isCarry)
        {
            var interactor = (actor as Component)?.GetComponent<Interactor>();
            if (interactor != null && interactor.IsCarrying) type = order.Data.deliverTo;
        }
        var station = StationRegistry.Get(type);
        return station != null ? station.Position : (Vector3?)null;
    }

    bool BuildPath(Trail t, Vector3 from, Vector3 to)
    {
        if (!NavMesh.SamplePosition(from, out var a, 1.5f, NavMesh.AllAreas)) return false;
        if (!NavMesh.SamplePosition(to, out var b, 2.5f, NavMesh.AllAreas)) return false;
        if (!NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, t.path) || t.path.status == NavMeshPathStatus.PathInvalid)
            return false;
        var corners = t.path.corners;
        if (corners.Length < 2) return false;
        t.points.Clear();
        foreach (var c in corners) t.points.Add(c + Vector3.up * lift);
        return true;
    }

    void DrawMain(Trail t)
    {
        var line = t.main;
        line.enabled = true;
        line.positionCount = t.points.Count;
        for (int i = 0; i < t.points.Count; i++) line.SetPosition(i, t.points[i]);
        line.widthMultiplier = width * Smooth(t.shown);

        // A bright band that keeps sliding from the player toward the station.
        float length = 0f;
        for (int i = 1; i < t.points.Count; i++) length += Vector3.Distance(t.points[i - 1], t.points[i]);
        t.travelled += Time.deltaTime * bandSpeed;
        float head = length > 0.01f ? Mathf.Repeat(t.travelled, length + 3f) / Mathf.Max(length, 0.01f) : 0f;
        float half = length > 0.01f ? Mathf.Min(0.5f, 1.2f / length) : 0.5f;
        var g = new Gradient();
        g.SetKeys(new[]
            {
                new GradientColorKey(Paint, 0f),
                new GradientColorKey(Paint, Mathf.Clamp01(head - half)),
                new GradientColorKey(Shine, Mathf.Clamp01(head)),
                new GradientColorKey(Paint, Mathf.Clamp01(head + half)),
                new GradientColorKey(Paint, 1f),
            },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        line.colorGradient = g;
    }

    /// <summary>The pencil branch: from a third of the way along, toward the rail on Grey Cove's bearing.</summary>
    void DrawBranch(Trail t, bool wanted)
    {
        if (!wanted || t.points.Count < 2)
        {
            t.branch.enabled = false;
            return;
        }
        Vector3 start = PointAlong(t.points, 0.33f);
        Quaternion heading = ship != null ? ship.rotation : Quaternion.identity;
        Vector3 dir = heading * (Quaternion.Euler(0f, greyCoveBearing, 0f) * Vector3.forward);
        dir.y = 0f;
        dir.Normalize();
        Vector3 ground = start - Vector3.up * lift;
        Vector3 end = NavMesh.Raycast(ground, ground + dir * branchLength, out var hit, NavMesh.AllAreas)
            ? hit.position
            : ground + dir * branchLength;
        if (Flat(end - ground) < 1f)
        {
            t.branch.enabled = false;
            return;
        }
        var line = t.branch;
        line.enabled = true;
        line.positionCount = 2;
        line.SetPosition(0, start);
        line.SetPosition(1, end + Vector3.up * lift);
        line.widthMultiplier = width * 0.55f * Smooth(t.shown);
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Pencil, 0f), new GradientColorKey(Pencil * 0.8f, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 1f) });
        line.colorGradient = g;
    }

    void MaybeSpeak(ICrewActor player, bool branchShowing)
    {
        if (!introducedThisSession && GameManager.Instance.State == GameState.Part1)
        {
            var captain = CaptainDirector.Instance;
            if (captain != null && captain.OpeningDone)
            {
                introducedThisSession = true;
                captain.SayTutorial(IntroLine.Replace("{seat}", CrewRegistry.SeatName(player.Seat)), player.Seat);
            }
        }
        if (branchShowing && !thoughtShown)
        {
            thoughtShown = true;
            PlayerThought.Think(BranchThought, "adventure-line-north");
        }
    }

    Trail MakeTrail(int index)
    {
        return new Trail
        {
            main = MakeLine("AdventureLine_" + (index + 1)),
            branch = MakeLine("AdventureLine_" + (index + 1) + "_GreyCove"),
            path = new NavMeshPath(),
        };
    }

    LineRenderer MakeLine(string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.sharedMaterial = paintMat;
        line.alignment = LineAlignment.TransformZ; // lies flat on the deck, like paint
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        line.numCornerVertices = 3;
        line.numCapVertices = 3;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.enabled = false;
        return line;
    }

    static Vector3 PointAlong(List<Vector3> pts, float fraction)
    {
        float total = 0f;
        for (int i = 1; i < pts.Count; i++) total += Vector3.Distance(pts[i - 1], pts[i]);
        float want = total * fraction;
        for (int i = 1; i < pts.Count; i++)
        {
            float seg = Vector3.Distance(pts[i - 1], pts[i]);
            if (want <= seg) return Vector3.Lerp(pts[i - 1], pts[i], seg > 0f ? want / seg : 0f);
            want -= seg;
        }
        return pts[pts.Count - 1];
    }

    static float Smooth(float k) => k * k * (3f - 2f * k);
    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }
}
