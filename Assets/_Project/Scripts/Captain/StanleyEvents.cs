using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// The Stanley Parable's set pieces, on the ship. The Captain narrates you in the third person and reacts when you
/// don't do what he said:
///   Two doors:     at the foot of the office stairs he says you walked past them. Climb them anyway and he sulks;
///                  walk on and he's pleased.
///   The floors:    the first time anyone reaches the passenger deck, the officers' deck, the top deck or his cabin
///                  (UpperDecksOpen), he has something to say about it.
///   Broom closet:  stay in it and he gets more and more worked up, then ends the voyage: THE BROOM CLOSET ENDING.
///   The countdown: in Part 2, linger upstairs with an order waiting and he counts you down from 30. Get back down to
///                  the deck in time, or over the side you go (the Overboard ending).
///   The lifeboat:  lower one on the top deck (SideJobs.Upstairs) and you row off the edge of his story: THE LIFEBOAT
///                  ENDING.
///   The end is never the end: next voyage he remembers how the last one ended (VoyageMemory).
/// Spawns itself in Ship. Lines wait until he's quiet, so they never cut across an order.
/// </summary>
public class StanleyEvents : MonoBehaviour
{
    public static StanleyEvents Instance { get; private set; }
    public static bool Enabled = true;
    /// <summary>The seat being counted down, or -1 (GoalLine shows it).</summary>
    public static int CountdownSeat => Instance != null ? Instance.countdownSeat : -1;

    const float StairNear = 2.4f, StairAway = 7f, ClimbWindow = 25f;
    const float WarnAfter = 30f, CountdownAfter = 45f, CountdownSeconds = 30f, ClosetEnd = 95f;

    static readonly (float at, string line)[] Closet =
    {
        (3f, "{seat} stepped into a broom closet."),
        (14f, "There is nothing in here, {seat}. It's a broom closet. There's a broom. That's the whole closet."),
        (28f, "{seat} stayed in the broom closet. Meanwhile, the rest of the crew kept the ship afloat."),
        (45f, "Are you still in the broom closet? Please leave the broom closet."),
        (62f, "Is {seat} even in there? Has anyone checked? Hello?"),
        (80f, "Right. If {seat} won't leave the broom closet, there's no voyage. There's just a closet."),
    };

    class Watch
    {
        public float closetTime;
        public int closetLines;
        public bool inCloset, thanked;
        public float awaySince = -1f;
        public bool warned;
    }

    readonly Dictionary<int, Watch> watches = new Dictionary<int, Watch>();
    readonly List<(string text, float at)> pending = new List<(string, float)>();
    readonly HashSet<string> said = new HashSet<string>();
    float nextSpeak, voyageStart;
    bool welcomed, countdownUsed;

    // Two doors
    int stairsPhase; // 0 not yet, 1 said "walked past", 2 done
    int stairsSeat;
    float stairsSaidAt;

    // Countdown
    int countdownSeat = -1;
    float countdownEnds;
    Text countdownText, countdownCaption;
    Canvas canvas;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || Instance != null) return;
        new GameObject("[StanleyEvents]").AddComponent<StanleyEvents>();
    }

    void Awake() => Instance = this;
    void OnDestroy() { if (Instance == this) Instance = null; }

    void OnEnable()
    {
        GameEvents.VoyageStarted += OnVoyage;
        GameEvents.StateChanged += OnState;
    }

    void OnDisable()
    {
        GameEvents.VoyageStarted -= OnVoyage;
        GameEvents.StateChanged -= OnState;
    }

    void Start()
    {
        // The run may already be under way by the time this exists.
        var gm = GameManager.Instance;
        if (gm != null && gm.State >= GameState.Part1 && voyageStart <= 0f) OnVoyage();
    }

    void OnVoyage()
    {
        VoyageMemory.BeginVoyage();
        voyageStart = Time.time;
        welcomed = countdownUsed = false;
        stairsPhase = 0;
        countdownSeat = -1;
        watches.Clear();
        pending.Clear();
        said.Clear();
        ShowCountdown(false);
    }

    void OnState(GameState s)
    {
        if (s == GameState.Results && RunRecord.HasEnding) VoyageMemory.RecordEnding(RunRecord.Ending.ToString());
        if (s >= GameState.Iceberg) { countdownSeat = -1; ShowCountdown(false); }
    }

    static bool Running(out GameManager gm)
    {
        gm = GameManager.Instance;
        return Enabled && gm != null && !gm.Overboard && gm.State >= GameState.Part1 && gm.State <= GameState.Part3
            && !StoryEnding.IsShowing;
    }

    void Update()
    {
        if (!Running(out var gm)) return;
        TrySpeak();

        if (!welcomed && Time.time - voyageStart > 6f)
        {
            var captain = CaptainDirector.Instance;
            if (captain != null && captain.OpeningDone && captain.IsQuiet)
            {
                welcomed = true;
                string hello = VoyageMemory.WelcomeBack();
                if (hello != null) Say(hello);
            }
        }

        foreach (var c in CrewRegistry.All)
        {
            if (c.IsBot) continue;
            if (!watches.TryGetValue(c.Seat, out var w)) watches[c.Seat] = w = new Watch();
            TwoDoors(c, gm);
            Floors(c);
            BroomCloset(c, w);
            Countdown(c, w, gm);
        }
        TickCountdown();
    }

    // ---------- Two doors ----------

    void TwoDoors(ICrewActor c, GameManager gm)
    {
        var records = RecordsDeck.Instance;
        if (records == null || stairsPhase == 2 || gm.State > GameState.Part2) return;
        var p = c.Position;
        bool climbing = records.OnFlight(p) || UpperDecksOpen.FloorAt(p) >= 1 || records.Upstairs(p);
        if (stairsPhase == 0)
        {
            if (climbing) { stairsPhase = 2; return; } // already up there: nothing to narrate
            if (Flat(p, records.StairFoot) > StairNear || !HasOrder(c)) return;
            stairsPhase = 1;
            stairsSeat = c.Seat;
            stairsSaidAt = Time.time;
            Say(Fill("{seat} came to a staircase. Their order was down on the deck, so {seat} walked straight past the stairs.", c.Seat), true);
            return;
        }
        if (c.Seat != stairsSeat) return;
        if (climbing)
        {
            stairsPhase = 2;
            Say(Fill("But {seat} did not walk past the stairs. {seat} climbed them.\nFine. There's nothing up there. I should know. I didn't put anything up there.", c.Seat), true);
        }
        else if (Time.time - stairsSaidAt > ClimbWindow || (Time.time - stairsSaidAt > 6f && Flat(p, records.StairFoot) > StairAway))
        {
            stairsPhase = 2;
            Say("Good. Exactly as I said.");
        }
    }

    // ---------- The floors ----------

    void Floors(ICrewActor c)
    {
        string room = Rooms.At(c.Position);
        switch (room)
        {
            case UpperDecksOpen.CabinsRoom:
                Once("floor2", "{seat} found the passenger deck. There are no passengers aboard. There never were.\nDon't think about that too hard.", c.Seat);
                break;
            case UpperDecksOpen.OfficersRoom:
                Once("floor3", "Another floor. {seat} kept climbing, as if the answer were upstairs.\nIt isn't. Probably.", c.Seat);
                break;
            case UpperDecksOpen.TopRoom:
                Once("top", "And there it was: the sky. From up here {seat} could see the whole ship.\nAnd, far off to the north, a light that isn't on any chart.", c.Seat);
                break;
            case UpperDecksOpen.CaptainCabinRoom:
                Once("cabin", "That's my cabin, {seat}. Nobody goes in my cabin. Out.", c.Seat);
                break;
        }
    }

    void Once(string key, string line, int seat)
    {
        if (!said.Add(key)) return;
        Say(Fill(line, seat));
    }

    // ---------- Broom closet ----------

    void BroomCloset(ICrewActor c, Watch w)
    {
        bool inside = Rooms.At(c.Position) == UpperDecksOpen.ClosetRoom;
        if (inside && !w.inCloset && w.closetTime <= 0f) VoyageMemory.CountClosetVisit();
        if (!inside)
        {
            if (w.inCloset && w.closetTime >= 14f && !w.thanked && w.closetTime < ClosetEnd) { w.thanked = true; Say("Thank you."); }
            w.inCloset = false;
            return;
        }
        w.inCloset = true;
        w.closetTime += Time.deltaTime;
        if (w.closetLines < Closet.Length && w.closetTime >= Closet[w.closetLines].at)
        {
            // Only the newest closet line waits: if he was busy, skip ahead rather than queue them all.
            pending.RemoveAll(p => p.text.Contains("closet") || p.text.Contains("Closet"));
            Say(Fill(Closet[w.closetLines].line, c.Seat), true);
            w.closetLines++;
        }
        if (w.closetTime >= ClosetEnd)
        {
            string name = CrewRegistry.SeatName(c.Seat);
            StoryEnding.Play("THE BROOM CLOSET ENDING", new[]
            {
                $"And so {name} stayed in the broom closet.",
                "The ship sailed on without them. The orders went unanswered. The Captain stopped talking, eventually.",
                "Nobody ever found out where the ship was going. Nobody ever asked.\nIt was a very nice broom.",
            }, "BroomCloset");
        }
    }

    // ---------- The lifeboat ----------

    /// <summary>SideJobs' lifeboat winch on the top deck: this seat rows away from the story.</summary>
    public static void LowerLifeboat(int seat)
    {
        string name = CrewRegistry.SeatName(seat);
        StoryEnding.Play("THE LIFEBOAT ENDING", new[]
        {
            $"{name} climbed into a lifeboat and let the falls run.",
            $"No. No, no, no. There's nothing out there, {name}. I didn't write anything out there!",
            "The little boat drifted off the edge of the story, and the ship sailed on toward a port nobody would ever reach.\n" +
            "No boats launched. No witnesses. Well. One.",
        }, "Lifeboat");
    }

    // ---------- The countdown ----------

    void Countdown(ICrewActor c, Watch w, GameManager gm)
    {
        if (countdownUsed || gm.State != GameState.Part2) { w.awaySince = -1f; return; }
        string room = Rooms.At(c.Position);
        bool away = UpperDecksOpen.FloorAt(c.Position) >= 1 && room != RecordsDeck.Room && room != UpperDecksOpen.ClosetRoom
                    && HasOrder(c);
        if (!away) { w.awaySince = -1f; w.warned = false; return; }
        if (w.awaySince < 0f) w.awaySince = Time.time;
        float away4 = Time.time - w.awaySince;
        if (!w.warned && away4 >= WarnAfter)
        {
            w.warned = true;
            Say(Fill("{seat}, you've been upstairs an awfully long time. Your order is still waiting for you. Down on the deck.", c.Seat), true);
        }
        if (countdownSeat < 0 && away4 >= CountdownAfter)
        {
            countdownUsed = true;
            countdownSeat = c.Seat;
            countdownEnds = Time.time + CountdownSeconds;
            pending.Clear();
            CaptainDirector.Instance?.SayStory(Fill("Very well, {seat}. If you won't do your job, I'll do mine.\nYou have thirty seconds to get back down to the deck. Thirty.", c.Seat));
            ShowCountdown(true);
        }
    }

    void TickCountdown()
    {
        if (countdownSeat < 0) return;
        var c = CrewRegistry.BySeat(countdownSeat);
        if (c == null) { countdownSeat = -1; ShowCountdown(false); return; }
        float left = countdownEnds - Time.time;
        if (countdownText != null) countdownText.text = Mathf.CeilToInt(Mathf.Max(0f, left)).ToString();
        bool back = UpperDecksOpen.FloorAt(c.Position) == 0 || Rooms.At(c.Position) == RecordsDeck.Room;
        if (back)
        {
            countdownSeat = -1;
            ShowCountdown(false);
            CaptainDirector.Instance?.SayStory(Fill($"...{Mathf.CeilToInt(Mathf.Max(1f, left))}. Oh. {{seat}} came back. Good. I wasn't really going to do it.\nI was absolutely going to do it.", c.Seat));
            return;
        }
        if (left > 0f) return;
        int seat = countdownSeat;
        countdownSeat = -1;
        ShowCountdown(false);
        VoyageMemory.RecordEnding("Countdown");
        GameManager.Instance?.ThrowOverboard(seat);
    }

    void ShowCountdown(bool on)
    {
        if (on && canvas == null) BuildCountdown();
        if (canvas != null) canvas.gameObject.SetActive(on);
    }

    void BuildCountdown()
    {
        canvas = new GameObject("CountdownCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        countdownText = Label(font, 120, new Color(0.95f, 0.28f, 0.22f), new Vector2(0f, -170f), new Vector2(400f, 150f));
        countdownCaption = Label(font, 28, new Color(1f, 0.92f, 0.85f), new Vector2(0f, -260f), new Vector2(900f, 50f));
        countdownCaption.text = "GET BACK DOWN TO THE DECK";
        var outline = countdownText.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.8f);
        outline.effectDistance = new Vector2(3f, -3f);
        countdownCaption.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.8f);
    }

    Text Label(Font font, int size, Color color, Vector2 pos, Vector2 box)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(canvas.transform, false);
        t.font = font;
        t.fontSize = size;
        t.fontStyle = FontStyle.Bold;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.raycastTarget = false;
        var r = t.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
        r.anchoredPosition = pos;
        r.sizeDelta = box;
        return t;
    }

    // ---------- Speaking ----------

    void Say(string text, bool keep = false) => pending.Add((text, keep ? float.PositiveInfinity : Time.time + 25f));

    void TrySpeak()
    {
        pending.RemoveAll(p => Time.time > p.at);
        if (pending.Count == 0 || Time.time < nextSpeak) return;
        var captain = CaptainDirector.Instance;
        if (captain == null || !captain.IsQuiet || !captain.OpeningDone || PartCard.IsShowing || ChapterCards.IsShowing
            || CaptainTalk.IsOpen) return;
        var next = pending[0];
        pending.RemoveAt(0);
        captain.SayStory(next.text);
        nextSpeak = Time.time + 3f;
    }

    static string Fill(string line, int seat)
    {
        string name = CrewRegistry.SeatName(seat);
        return line.Replace("{seat}", name);
    }

    static bool HasOrder(ICrewActor c)
    {
        var o = OrderDirector.Instance != null ? OrderDirector.Instance.GetOrderFor(c) : null;
        return o != null && !o.IsResolved && o.Data != null;
    }

    static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
}
