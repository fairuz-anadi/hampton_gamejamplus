using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// One clear mission at a time (playtest: "missions are not much clear", then "too much of word"). Each player sees
/// only their own order: the task in small type, the one thing to do right now in big type (go to the station, do the
/// work, report it done), three dots for how far along they are, and a bar for the time left. It never folds away.
/// Replaces the stacked order cards (OrderCards), which also listed the crew's orders and folded into circles.
/// TaskPointer still points at the station. Spawns itself in gameplay scenes, built in code. Owner: Anadi.
/// </summary>
public class MissionPanel : MonoBehaviour
{
    const float Width = 600f, Pad = 24f;
    // Drawn at 60% (playtest: "the main screen becomes so short, the mission box should be smaller").
    const float Scale = 0.6f;
    // A white card with dark ink (playtest: "white bg").
    static readonly Color Paper = new Color(0.99f, 0.98f, 0.96f, 0.97f);
    static readonly Color Ink = new Color(0.1f, 0.12f, 0.18f);
    static readonly Color Brass = new Color(0.86f, 0.68f, 0.34f);
    static readonly Color Cream = new Color(0.97f, 0.94f, 0.87f);
    static readonly Color Dim = new Color(0.38f, 0.39f, 0.43f);
    static readonly Color Green = new Color(0.2f, 0.6f, 0.28f);
    static readonly Color Red = new Color(0.86f, 0.3f, 0.26f);

    static MissionPanel instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[MissionPanel]").AddComponent<MissionPanel>();
    }

    /// <summary>One player's panel.</summary>
    class View
    {
        public RectTransform root;
        public CanvasGroup group;
        public Image back, edge, timerFill, flash, work, workBack;
        public Text title, timer, step, refuse, offBadge;
        public readonly List<Image> pips = new List<Image>();
        public ActiveOrder order;
        public SideJobs.Job job;
        public float shownAt, stampUntil;
        public string stamp;
    }

    Canvas canvas;
    Font titleFont, bodyFont;
    readonly List<View> views = new List<View>();
    bool cardsHidden;

    /// <summary>
    /// For ChoiceStrip: the panel of a game with one player, while it shows a Captain's order (not a side job), and
    /// how far down its bottom edge is (canvas units from the top of a 1920x1080 screen).
    /// </summary>
    public static bool SoloOrderPanel(out ActiveOrder order, out float bottom)
    {
        order = null; bottom = 0f;
        if (instance == null || instance.views.Count != 1) return false;
        var v = instance.views[0];
        if (v.order == null || v.order.IsResolved || v.job != null || v.group.alpha < 0.9f) return false;
        order = v.order;
        bottom = -v.root.anchoredPosition.y + v.root.sizeDelta.y * Scale;
        return true;
    }

    void Awake() => instance = this;
    void OnDestroy() { if (instance == this) instance = null; GameEvents.OrderResolved -= OnResolved; }

    void Start()
    {
        var theme = UiTheme.Load();
        var fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        titleFont = theme != null && theme.title != null ? theme.title : fallback;
        bodyFont = theme != null && theme.body != null ? theme.body : fallback;
        canvas = new GameObject("MissionCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30; // over the HUD, under the Captain's chat (41) and the pause menu
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        GameEvents.OrderResolved += OnResolved;
    }

    void OnResolved(ActiveOrder o, Choice choice)
    {
        foreach (var v in views)
            if (v.order == o) { v.stamp = HudText.ResultStamp(choice); v.stampUntil = Time.unscaledTime + 1.6f; }
    }

    void Update()
    {
        HideOldCards();
        var dir = OrderDirector.Instance;
        var gm = GameManager.Instance;
        bool show = dir != null && gm != null && gm.State >= GameState.Part1 && gm.State <= GameState.Iceberg && !gm.Overboard
                    && !ChartView.IsOpen && !ClueCloseUp.IsOpen;

        int n = 0;
        foreach (var c in CrewRegistry.All)
        {
            if (c.IsBot || !(c is Component comp)) continue;
            if (n >= views.Count) views.Add(Build());
            var v = views[n++];
            var o = show ? dir.GetOrderFor(c) : null;
            if (o != null && o.IsResolved) o = null;
            if (o != null && o != v.order) { v.order = o; v.shownAt = Time.unscaledTime; v.stamp = null; Layout(v, o); }
            bool stamping = v.stamp != null && Time.unscaledTime < v.stampUntil;
            if (o == null && !stamping) v.order = null;
            // No order from the Captain: the first player's optional side job (a code puzzle) shows instead.
            var job = show && v.order == null && n == 1 && SideJobs.Instance != null ? SideJobs.Instance.Current : null;
            if (job != null && job != v.job) { v.shownAt = Time.unscaledTime; LayoutJob(v, job); }
            if (job == null && v.job != null && v.order != null) Layout(v, v.order); // back to the order's look
            v.job = job;
            float target = show && (v.order != null || job != null) ? 1f : 0f;
            v.group.alpha = Mathf.MoveTowards(v.group.alpha, target, Time.unscaledDeltaTime * 5f);
            if (v.order != null) Refresh(v, comp, stamping);
            else if (job != null) RefreshJob(v, job);
            // Top centre, clear of the minimap and the readout (playtest: at the right it was cut off and hard to see);
            // stacked downwards when two or three people share the screen.
            float y = -10f - (n - 1) * (v.root.sizeDelta.y * Scale + 8f);
            float slide = 1f - Mathf.Clamp01((Time.unscaledTime - v.shownAt) / 0.3f);
            v.root.anchoredPosition = new Vector2(0f, y + slide * slide * 80f);
        }
        for (int i = n; i < views.Count; i++) views[i].group.alpha = 0f;
    }

    /// <summary>The old stacked cards say the same thing less clearly; this panel takes their place.</summary>
    void HideOldCards()
    {
        if (cardsHidden) return;
        var cards = FindAnyObjectByType<OrderCards>();
        if (cards == null) return;
        foreach (var c in cards.cards) if (c != null) c.gameObject.SetActive(false);
        cards.enabled = false;
        cardsHidden = true;
    }

    // ---------- What the steps say, and which one they're on ----------

    static string Key(HudText.Key k, Component who) => HudText.KeyFor(k, who);

    /// <summary>Two or three words a step (playtest: "too much of word").</summary>
    static string[] StepTexts(OrderData d, Component who, bool broken)
    {
        string interact = Key(HudText.Key.Interact, who), report = Key(HudText.Key.Report, who);
        string done = $"Press {report}  ·  Done";
        if (d.isCarry)
        {
            string to = d.deliverTo == StationType.Wheel ? "Bridge" : HudText.StationName(d.deliverTo);
            return new[] { $"Pick up at {HudText.StationName(d.station)}", $"Take it to {to}", done };
        }
        string work = broken ? $"Hold {interact}  ·  Repair" : d.needsTwo ? $"Hold {interact}  ·  with a crewmate" : $"Hold {interact}  ·  {HudText.StationVerb(d.station)}";
        return new[] { $"Go to {HudText.StationName(d.station)}", work, done };
    }

    /// <summary>0, 1 or 2: the step they're on.</summary>
    static int CurrentStep(OrderData d, Component who, out float workProgress)
    {
        workProgress = 0f;
        var check = StationRegistry.Get(d.CheckStation);
        if (check != null && check.IsDone) return 2;
        var it = who.GetComponent<Interactor>();
        if (d.isCarry) return it != null && it.IsCarrying ? 1 : 0;
        var st = StationRegistry.Get(d.station);
        if (st is Station s) workProgress = s.Progress01;
        bool there = st != null && ((it != null && it.NearestStation == st) || Flat(st.Position - who.transform.position) < 2.6f);
        return there ? 1 : 0;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    // ---------- Drawing ----------

    void Refresh(View v, Component who, bool stamping)
    {
        var o = v.order;
        var d = o.Data;
        var station = StationRegistry.Get(d.station);
        bool broken = station != null && station.IsBroken;
        int cur = CurrentStep(d, who, out float progress);

        // Only the step they're on, big; three dots show how far along they are.
        v.step.text = stamping ? v.stamp : StepTexts(d, who, broken)[cur];
        v.step.color = stamping ? Green : Ink;
        for (int i = 0; i < v.pips.Count; i++)
            v.pips[i].color = i < cur ? Green : i == cur ? Brass : new Color(0f, 0f, 0f, 0.15f);
        bool showBar = !stamping && cur == 1 && !d.isCarry && progress > 0.001f;
        v.work.enabled = v.workBack.enabled = showBar;
        v.work.fillAmount = progress;

        // Time left: a thin bar along the bottom, brass to red, and the seconds.
        float t = d.timer > 0f ? Mathf.Clamp01(o.TimeLeft / d.timer) : 0f;
        v.timerFill.fillAmount = t;
        v.timerFill.color = t < 0.3f ? Color.Lerp(Red, Brass, t / 0.3f) : Brass;
        v.timer.text = $"{Mathf.CeilToInt(Mathf.Max(0f, o.TimeLeft))}s";
        v.timer.color = t < 0.3f && Mathf.Repeat(Time.unscaledTime, 0.8f) < 0.4f ? Red : Ink;

        float since = Time.unscaledTime - v.shownAt;
        v.flash.color = new Color(Brass.r, Brass.g, Brass.b, Mathf.Clamp01(1f - since / 1.2f) * 0.35f);
    }

    void Layout(View v, ActiveOrder o)
    {
        var d = o.Data;
        string line = string.IsNullOrEmpty(d.resultsLine) ? HudText.Where(d) : d.resultsLine;
        v.title.text = line.Length > 0 ? char.ToUpperInvariant(line[0]) + line.Substring(1) : line;
        v.title.color = Dim;
        bool off = d.kind != OrderKind.Normal;
        v.offBadge.gameObject.SetActive(off);
        v.edge.color = off ? Red : Brass;
        v.refuse.text = $"{Key(HudText.Key.Refuse, o.Assignee as Component)}  Refuse";
    }

    // The first side job of a run explains itself for a few seconds (playtest: "what's this for?").
    float jobHintUntil = -1f;
    bool jobHintShown;

    void LayoutJob(View v, SideJobs.Job job)
    {
        if (!jobHintShown) { jobHintShown = true; jobHintUntil = Time.unscaledTime + 9f; }
        v.title.text = "Side job  ·  " + job.Title;
        v.offBadge.gameObject.SetActive(false);
        v.edge.color = Green;
        v.refuse.text = "Optional";
        v.timer.text = "";
        v.timerFill.fillAmount = 0f;
        v.work.enabled = v.workBack.enabled = false;
    }

    void RefreshJob(View v, SideJobs.Job job)
    {
        int cur = Mathf.Clamp(job.Step(), 0, 2);
        bool hint = Time.unscaledTime < jobHintUntil;
        v.title.text = hint ? "Optional puzzle  ·  solve it for a story clue" : "Side job  ·  " + job.Title;
        v.title.color = hint ? Green : Dim;
        v.step.text = job.StepText;
        v.step.color = Ink;
        for (int i = 0; i < v.pips.Count; i++)
            v.pips[i].color = i < cur ? Green : i == cur ? Brass : new Color(0f, 0f, 0f, 0.15f);
        float since = Time.unscaledTime - v.shownAt;
        v.flash.color = new Color(Green.r, Green.g, Green.b, Mathf.Clamp01(1f - since / 1.2f) * 0.3f);
    }

    View Build()
    {
        var v = new View();
        const float h = 172f;
        v.root = new GameObject("Mission", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        v.root.SetParent(canvas.transform, false);
        v.root.anchorMin = v.root.anchorMax = v.root.pivot = new Vector2(0.5f, 1f);
        v.root.sizeDelta = new Vector2(Width, h);
        v.root.localScale = Vector3.one * Scale;
        v.group = v.root.GetComponent<CanvasGroup>();
        v.group.alpha = 0f;
        v.group.blocksRaycasts = false;

        v.edge = Fill(UiShapes.Panel(v.root, "Edge", Brass), -2f);
        v.back = Fill(UiShapes.Panel(v.root, "Back", Paper), 0f);
        v.flash = Fill(UiShapes.Panel(v.root, "Flash", new Color(1f, 1f, 1f, 0f)), 0f);

        // The task, with the seconds on the right.
        v.title = Label(v.root, bodyFont, 24, Dim, new Vector2(Pad, -18f), new Vector2(Width - Pad * 2 - 130f, 30f), TextAnchor.UpperLeft);
        v.title.horizontalOverflow = HorizontalWrapMode.Wrap;
        v.title.verticalOverflow = VerticalWrapMode.Truncate;
        v.timer = Label(v.root, titleFont, 30, Ink, new Vector2(Width - Pad - 80f, -14f), new Vector2(80f, 34f), TextAnchor.UpperRight);
        v.offBadge = Label(v.root, titleFont, 22, Cream, new Vector2(Width - Pad - 128f, -17f), new Vector2(38f, 30f), TextAnchor.MiddleCenter);
        v.offBadge.text = "?!";
        var badgeBack = UiShapes.Panel((RectTransform)v.offBadge.transform, "Back", Red);
        badgeBack.rectTransform.anchorMin = Vector2.zero; badgeBack.rectTransform.anchorMax = Vector2.one;
        badgeBack.rectTransform.offsetMin = badgeBack.rectTransform.offsetMax = Vector2.zero;
        badgeBack.transform.SetAsFirstSibling();

        // What to do right now, big.
        v.step = Label(v.root, titleFont, 38, Ink, new Vector2(Pad, -56f), new Vector2(Width - Pad * 2, 48f), TextAnchor.MiddleLeft);
        v.workBack = Box(v.root, new Color(0f, 0f, 0f, 0.1f), new Vector2(Pad, -108f), new Vector2(Width - Pad * 2, 6f));
        v.work = Box(v.root, Green, new Vector2(Pad, -108f), new Vector2(Width - Pad * 2, 6f));
        v.work.type = Image.Type.Filled;
        v.work.fillMethod = Image.FillMethod.Horizontal;

        // Three dots (step 1, 2, 3) and the refuse key.
        for (int i = 0; i < 3; i++)
        {
            var pip = Box(v.root, Brass, new Vector2(Pad + i * 26f, -126f), new Vector2(16f, 16f));
            pip.sprite = UiShapes.Circle;
            pip.type = Image.Type.Simple;
            v.pips.Add(pip);
        }
        v.refuse = Label(v.root, bodyFont, 21, Dim, new Vector2(Width - Pad - 180f, -120f), new Vector2(180f, 28f), TextAnchor.UpperRight);

        Box(v.root, new Color(0f, 0f, 0f, 0.1f), new Vector2(Pad, -h + 14f), new Vector2(Width - Pad * 2, 5f));
        v.timerFill = Box(v.root, Brass, new Vector2(Pad, -h + 14f), new Vector2(Width - Pad * 2, 5f));
        v.timerFill.type = Image.Type.Filled;
        v.timerFill.fillMethod = Image.FillMethod.Horizontal;
        return v;
    }

    static Image Fill(Image img, float inset)
    {
        var r = img.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(inset, inset);
        r.offsetMax = new Vector2(-inset, -inset);
        img.raycastTarget = false;
        return img;
    }

    static Image Box(RectTransform parent, Color c, Vector2 topLeft, Vector2 size)
    {
        var img = new GameObject("Bar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.transform.SetParent(parent, false);
        img.sprite = UiShapes.Rounded;
        img.type = Image.Type.Sliced;
        img.color = c;
        img.raycastTarget = false;
        var r = img.rectTransform;
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
        r.anchoredPosition = topLeft;
        r.sizeDelta = size;
        return img;
    }

    static Text Label(RectTransform parent, Font font, int size, Color c, Vector2 topLeft, Vector2 box, TextAnchor anchor)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = font;
        t.fontSize = size;
        t.color = c;
        t.alignment = anchor;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        var r = t.rectTransform;
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0f, 1f);
        r.anchoredPosition = topLeft;
        r.sizeDelta = box;
        return t;
    }
}
