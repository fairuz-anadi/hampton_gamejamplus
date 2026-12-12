using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// The Captain narrates where you go, after The Stanley Parable's Narrator and its two doors ("Stanley entered the
/// door on his left"). When a player has an order, the walkable route to its station decides which rooms are on
/// course. Walking through the corridor to the boiler counts as on course. Stepping into any other room, and staying
/// a moment, is wandering off.
///   Wandering off:   he says so, firmer each time on the same order (3 lines at most per order).
///   Coming back:     "There we are. Back where you belong."
///   Going straight:  now and then, "{name} walked to the boiler room, exactly as they were told."
///   Obeying an off order: "And {name} did exactly as they were told." This sets up the "Every 'yes' was yours" ending.
/// Parts 1-2 only. He speaks only when quiet, at most once every 20 s, and never over an order, the opening, a part
/// card or a story line. It changes no meters. The Purser's office is left to the mystery's own reactions.
/// The lines live here, not in CaptainScript, so no shared file changes. They have no recordings, so they play with
/// the typing voice. Spawns itself in Ship. Set CaptainWatch.Enabled = false to turn it off.
/// </summary>
public class CaptainWatch : MonoBehaviour
{
    public static bool Enabled = true;

    [Tooltip("Seconds between any two of these lines.")]
    public float cooldown = 20f;
    [Tooltip("Seconds in an off-course room before he comments.")]
    public float wanderAfter = 2.5f;
    [Tooltip("Chance he remarks on a player going straight to the right room.")]
    [Range(0f, 1f)] public float praiseChance = 0.35f;
    [Tooltip("Seconds between those remarks.")]
    public float praiseCooldown = 60f;

    // {seat} = the player's name, {room} = where they are, {target} = where the order is. Index 0 Part 1, 1 Part 2.
    static readonly string[][] Wander =
    {
        new[] { "That's {room}, {seat}. Your job is in {target}.",
                "{Room}? No, {seat}. {Target}. Do keep up." },
        new[] { "{seat} decided {room} was more interesting than their orders. The Captain made a note of it.",
                "{seat} wandered into {room}, as if the Captain had never spoken. The Captain noticed." },
        new[] { "Still in {room}, {seat}. I'll wait. I'm very good at waiting.",
                "Still in {room}. Fine. Ignore me. Everyone does, eventually." },
    };
    static readonly string[] Back = { "There we are. Back where you belong.", "Back on course, {seat}. I knew you'd come round." };
    static readonly string[] Praise =
    {
        "{seat} walked to {target}, exactly as they were told. Good.",
        "{seat} went straight to {target}. Such a good listener.",
    };
    public const string ObeyedOff = "And {seat} did exactly as they were told.";
    public const string ObeyedOffAgain = "And {seat} did exactly as they were told. Again.";

    static readonly Dictionary<string, string> RoomNames = new Dictionary<string, string>
    {
        { "Boiler", "the boiler room" }, { "Bridge", "the bridge" }, { "Corridor", "the corridor" },
        { "Wireless", "the wireless room" }, { "Galley", "the galley" }, { "Quarters", "the crew quarters" },
        { "Saloon", "the saloon" }, { "Bow", "the bow" }, { "Deck", "the open deck" }, { "Records", "the Purser's office" },
        { "Cabins", "the passenger deck" }, { "OfficersDeck", "the officers' deck" }, { "TopDeck", "the top deck" },
        { "BroomCloset", "the broom closet" }, { "CaptainCabin", "my cabin" },
    };

    class Watch
    {
        public int orderId = -1;
        public StationType target;
        public string targetRoom = "";
        public readonly HashSet<string> onCourse = new HashSet<string>();
        public float nextRoute;
        public string room = "";
        public float roomSince;
        public int wanders;
        public bool wasOff, saidBack, arrived;
    }

    static CaptainWatch instance;
    readonly Dictionary<int, Watch> watches = new Dictionary<int, Watch>();
    readonly Queue<(string text, int seat)> pending = new Queue<(string, int)>();
    NavMeshPath path; // made in Awake: Unity doesn't allow it in a field initializer
    float nextLine, nextPraise, nextTick;
    int offObeyed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || instance != null) return;
        new GameObject("[CaptainWatch]").AddComponent<CaptainWatch>();
    }

    void Awake()
    {
        instance = this;
        path = new NavMeshPath();
    }
    void OnDestroy() { if (instance == this) instance = null; }
    void OnEnable() => GameEvents.OrderResolved += OnResolved;
    void OnDisable() => GameEvents.OrderResolved -= OnResolved;

    int Mood => GameManager.Instance != null && GameManager.Instance.State == GameState.Part2 ? 1 : 0;

    bool Guiding()
    {
        var gm = GameManager.Instance;
        return Enabled && gm != null && !gm.Overboard && (gm.State == GameState.Part1 || gm.State == GameState.Part2);
    }

    void Update()
    {
        if (!Guiding()) { pending.Clear(); return; }
        TrySpeak();
        if (Time.time < nextTick) return;
        nextTick = Time.time + 0.4f;

        foreach (var c in CrewRegistry.All)
        {
            if (c.IsBot) continue;
            if (!watches.TryGetValue(c.Seat, out var w)) watches[c.Seat] = w = new Watch();
            Follow(c, w);
        }
    }

    void Follow(ICrewActor player, Watch w)
    {
        var order = OrderDirector.Instance != null ? OrderDirector.Instance.GetOrderFor(player) : null;
        if (order == null || order.IsResolved || order.Data == null) { w.orderId = -1; return; }

        var type = order.Data.station;
        if (order.Data.isCarry)
        {
            var interactor = (player as Component)?.GetComponent<Interactor>();
            if (interactor != null && interactor.IsCarrying) type = order.Data.deliverTo;
        }
        var station = StationRegistry.Get(type);
        if (station == null) return;

        string room = Rooms.At(player.Position);
        if (w.orderId != order.Id)
        {
            w.orderId = order.Id;
            w.wanders = 0;
            w.wasOff = w.saidBack = w.arrived = false;
            w.nextRoute = 0f;
            w.room = room;
            w.roomSince = Time.time;
        }
        if (w.target != type) { w.target = type; w.nextRoute = 0f; }

        // The route is worked out from wherever they are while on course, so a fair detour stays fair.
        if (Time.time >= w.nextRoute && (w.onCourse.Count == 0 || w.onCourse.Contains(room)))
        {
            w.nextRoute = Time.time + 2f;
            Route(player.Position, station.Position, w);
        }

        if (room != w.room) { w.room = room; w.roomSince = Time.time; }
        if (string.IsNullOrEmpty(room) || w.onCourse.Count == 0) return;
        int seat = player.Seat;

        if (room == w.targetRoom && !w.arrived)
        {
            w.arrived = true;
            if (!w.wasOff && Time.time >= nextPraise && Random.value < praiseChance)
            {
                nextPraise = Time.time + praiseCooldown;
                Queue(Praise[Mood], seat, room, w.targetRoom);
            }
            return;
        }

        // Upstairs, StanleyEvents does the talking (the floors, the broom closet, the countdown).
        bool off = !w.onCourse.Contains(room) && room != RecordsDeck.Room && !UpperDecksOpen.IsUpstairsRoom(room);
        if (off && Time.time - w.roomSince >= wanderAfter && w.wanders < Wander.Length && !w.wasOff)
        {
            Queue(Wander[w.wanders][Mood], seat, room, w.targetRoom);
            w.wanders++;
            w.wasOff = true;
        }
        else if (!off && w.wasOff)
        {
            w.wasOff = false;
            if (!w.saidBack && w.onCourse.Contains(room)) { w.saidBack = true; Queue(Back[Mood], seat, room, w.targetRoom); }
        }
    }

    /// <summary>The rooms the walkable route passes through, plus where they stand and where the station is.</summary>
    void Route(Vector3 from, Vector3 to, Watch w)
    {
        w.targetRoom = Rooms.At(to);
        if (!NavMesh.SamplePosition(from, out var a, 1.5f, NavMesh.AllAreas) || !NavMesh.SamplePosition(to, out var b, 2.5f, NavMesh.AllAreas)
            || !NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) || path.status == NavMeshPathStatus.PathInvalid)
            return;
        w.onCourse.Clear();
        w.onCourse.Add(Rooms.At(from));
        w.onCourse.Add(w.targetRoom);
        var corners = path.corners;
        for (int i = 1; i < corners.Length; i++)
        {
            float length = Vector3.Distance(corners[i - 1], corners[i]);
            int steps = Mathf.Max(1, Mathf.CeilToInt(length / 0.75f));
            for (int s = 0; s <= steps; s++)
                w.onCourse.Add(Rooms.At(Vector3.Lerp(corners[i - 1], corners[i], s / (float)steps) + Vector3.up * 0.5f));
        }
    }

    void OnResolved(ActiveOrder order, Choice choice)
    {
        if (!Guiding() || choice != Choice.Obey || order?.Data == null || order.Data.kind != OrderKind.Off) return;
        if (order.Assignee == null || order.Assignee.IsBot) return;
        string line = offObeyed++ == 0 ? ObeyedOff : ObeyedOffAgain;
        pending.Enqueue((line.Replace("{seat}", CrewRegistry.SeatName(order.Assignee.Seat)), order.Assignee.Seat));
    }

    void Queue(string line, int seat, string room, string target)
    {
        string roomName = Name(room), targetName = Name(target);
        string text = line.Replace("{seat}", CrewRegistry.SeatName(seat))
            .Replace("{Room}", Capital(roomName)).Replace("{room}", roomName)
            .Replace("{Target}", Capital(targetName)).Replace("{target}", targetName);
        // A fresher remark replaces any that's still waiting: he comments on now, not on a minute ago.
        if (pending.Count > 1) pending.Dequeue();
        pending.Enqueue((text, seat));
    }

    void TrySpeak()
    {
        if (pending.Count == 0 || Time.time < nextLine) return;
        var captain = CaptainDirector.Instance;
        if (captain == null || !captain.OpeningDone || !captain.IsQuiet || PartCard.IsShowing || Time.timeScale == 0f
            || CaptainTalk.IsOpen) return;
        var (text, seat) = pending.Dequeue();
        captain.SayTutorial(text, seat);
        nextLine = Time.time + cooldown;
    }

    static string Name(string room) => room != null && RoomNames.TryGetValue(room, out var n) ? n : "there";
    static string Capital(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
}
