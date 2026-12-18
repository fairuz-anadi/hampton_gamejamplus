using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// The player's three answers, always on screen while their order is open (mentor Rakib Jahan, incubation: "clear
/// player options"). The mission card (MissionPanel) shows the next step and Refuse; this panel sits right under it
/// and spells out all three answers and what each key does right now:
///   job not done yet:  [E] Obey: do the job at the station   [R] Fake it: say "done" without doing it   [X] Refuse
///   job done (green):  [R] Obey: report it done                                                          [X] Refuse
/// so a player can see that reporting now would be a lie. One-player games only (in co-op the cards stack and it
/// would cover the next one). Hidden while a title card, the meters card or the pause menu has the game stopped. Spawns itself in gameplay scenes,
/// built in code, changes nothing else. Owner: Anadi.
/// </summary>
public class ChoiceStrip : MonoBehaviour
{
    static readonly Color Navy = new Color(0.075f, 0.095f, 0.15f, 0.88f);
    static readonly Color Cream = new Color(0.97f, 0.94f, 0.87f);
    static readonly Color Dim = new Color(0.72f, 0.72f, 0.7f);
    static readonly Color Brass = new Color(0.86f, 0.68f, 0.34f);
    static readonly Color Green = new Color(0.5f, 0.85f, 0.52f);
    static readonly Color Amber = new Color(0.95f, 0.72f, 0.35f);
    static readonly Color Red = new Color(0.92f, 0.42f, 0.36f);

    const float Width = 420f, RowHeight = 30f, Pad = 8f;

    class Panel
    {
        public RectTransform rect;
        public CanvasGroup group;
        public Text title;
        public Row[] rows;
    }

    class Row
    {
        public GameObject go;
        public Text key, label;
        public Image keyBack;
    }

    static ChoiceStrip instance;
    RectTransform root;
    Font font;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[ChoiceStrip]").AddComponent<ChoiceStrip>();
    }

    void Awake()
    {
        instance = this;
        var theme = UiTheme.Load();
        font = theme != null && theme.body != null ? theme.body : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 60; // over the HUD, under the meters card (125) and the part cards (130)
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root = (RectTransform)transform;
    }

    void OnDestroy() { if (instance == this) instance = null; }

    Panel panel;

    void LateUpdate()
    {
        bool stopped = Time.timeScale == 0f || PartCard.IsShowing || ChoiceFeedback.IsShowing;
        var od = OrderDirector.Instance;
        ActiveOrder o = null;
        float bottom = 0f;
        bool show = !stopped && od != null && MissionPanel.SoloOrderPanel(out o, out bottom);
        if (panel == null) { if (!show) return; panel = Build(); }
        panel.group.alpha = Mathf.MoveTowards(panel.group.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 6f);
        if (!show) return;
        Fill(panel, o, od.IsStationDone(o));
        panel.rect.anchoredPosition = new Vector2(0f, -bottom - 6f); // right under the mission card
    }

    void Fill(Panel p, ActiveOrder o, bool done)
    {
        var actor = o.Assignee as Component;
        string e = HudText.KeyFor(HudText.Key.Interact, actor);
        string r = HudText.KeyFor(HudText.Key.Report, actor);
        string x = HudText.KeyFor(HudText.Key.Refuse, actor);
        var d = o.Data;

        p.title.text = "YOUR CHOICE";
        if (done)
        {
            Set(p.rows[0], r, "Obey: report it done", Green);
            Set(p.rows[1], x, "Refuse: say no", Red);
            p.rows[2].go.SetActive(false);
        }
        else
        {
            string job = d.isCarry
                ? $"Obey: take it to the {(d.deliverTo == StationType.Wheel ? "Bridge" : HudText.StationName(d.deliverTo))}"
                : $"Obey: {HudText.StationVerb(d.station).ToLowerInvariant()} at the {HudText.StationName(d.station)}";
            if (d.needsTwo) job += " (2 crew)";
            Set(p.rows[0], e, job, Cream);
            Set(p.rows[1], r, "Fake it: say \"done\" now", Amber);
            Set(p.rows[2], x, "Refuse: say no", Red);
            p.rows[2].go.SetActive(true);
        }
        int rowsShown = done ? 2 : 3;
        p.rect.sizeDelta = new Vector2(Width, Pad * 2f + 28f + rowsShown * RowHeight);
    }

    static void Set(Row row, string key, string text, Color c)
    {
        row.go.SetActive(true);
        row.key.text = key;
        row.label.text = text;
        row.label.color = c;
        row.keyBack.color = new Color(c.r, c.g, c.b, 0.9f);
    }

    Panel Build()
    {
        var p = new Panel();
        p.rect = new GameObject("Choices", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        p.rect.SetParent(root, false);
        p.rect.anchorMin = p.rect.anchorMax = new Vector2(0.5f, 1f);
        p.rect.pivot = new Vector2(0.5f, 1f);
        p.group = p.rect.GetComponent<CanvasGroup>();
        p.group.alpha = 0f;
        p.group.blocksRaycasts = false;

        var back = UiShapes.Panel(p.rect, "Back", Navy);
        Stretch(back.rectTransform);
        var edge = UiShapes.Panel(p.rect, "Edge", Brass);
        edge.rectTransform.anchorMin = new Vector2(0f, 0f); edge.rectTransform.anchorMax = new Vector2(0f, 1f);
        edge.rectTransform.pivot = new Vector2(0f, 0.5f);
        edge.rectTransform.sizeDelta = new Vector2(4f, -12f);
        edge.rectTransform.anchoredPosition = new Vector2(5f, 0f);

        p.title = MakeText(p.rect, "Title", 15, Brass, FontStyle.Bold);
        var tr = p.title.rectTransform;
        tr.anchorMin = new Vector2(0f, 1f); tr.anchorMax = new Vector2(1f, 1f); tr.pivot = new Vector2(0f, 1f);
        tr.anchoredPosition = new Vector2(Pad + 8f, -Pad); tr.sizeDelta = new Vector2(-Pad * 2f - 8f, 24f);

        p.rows = new Row[3];
        for (int i = 0; i < 3; i++)
        {
            var row = new Row();
            var rr = new GameObject("Row" + i, typeof(RectTransform)).GetComponent<RectTransform>();
            rr.SetParent(p.rect, false);
            rr.anchorMin = new Vector2(0f, 1f); rr.anchorMax = new Vector2(1f, 1f); rr.pivot = new Vector2(0f, 1f);
            rr.anchoredPosition = new Vector2(Pad + 8f, -(Pad + 30f + i * RowHeight));
            rr.sizeDelta = new Vector2(-Pad * 2f - 8f, RowHeight - 4f);
            row.go = rr.gameObject;

            row.keyBack = UiShapes.Panel(rr, "Key", Cream);
            var kr = row.keyBack.rectTransform;
            kr.anchorMin = kr.anchorMax = new Vector2(0f, 0.5f); kr.pivot = new Vector2(0f, 0.5f);
            kr.sizeDelta = new Vector2(30f, 28f); kr.anchoredPosition = Vector2.zero;
            row.key = MakeText(kr, "Letter", 18, new Color(0.08f, 0.09f, 0.13f), FontStyle.Bold);
            row.key.alignment = TextAnchor.MiddleCenter;
            Stretch(row.key.rectTransform);

            row.label = MakeText(rr, "Label", 17, Cream, FontStyle.Normal);
            var lr = row.label.rectTransform;
            lr.anchorMin = new Vector2(0f, 0f); lr.anchorMax = new Vector2(1f, 1f); lr.pivot = new Vector2(0f, 0.5f);
            lr.offsetMin = new Vector2(42f, 0f); lr.offsetMax = Vector2.zero;
            p.rows[i] = row;
        }
        return p;
    }

    Text MakeText(RectTransform parent, string name, int size, Color color, FontStyle style)
    {
        var t = new GameObject(name, typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = font; t.fontSize = size; t.color = color; t.fontStyle = style;
        t.alignment = TextAnchor.MiddleLeft;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }
}
