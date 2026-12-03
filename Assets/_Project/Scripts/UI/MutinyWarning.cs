using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Makes the Captain's patience (MutinyWatch) visible, so being thrown overboard never comes as a surprise.
///   - A "CAPTAIN'S PATIENCE" strip, bottom centre above the Captain's speaker, while a player has any strikes: three
///     pips, one red per reasonable order refused or let run out in a row. Gone again once they report one done.
///   - On the second strike (MutinyWatch.Warning) a big red LAST WARNING banner: one more no and he throws you
///     overboard, and how to calm him. With a sting, on top of the Captain's spoken warning.
/// Reads MutinyWatch, never changes it. Spawns itself in gameplay scenes, built in code.
/// (Incubation playtest: "make the warning clearer before he throws you".) Owner: Anadi.
/// </summary>
public class MutinyWarning : MonoBehaviour
{
    public float bannerSeconds = 3.5f;

    static readonly Color Navy = new Color(0.075f, 0.095f, 0.15f, 0.94f);
    static readonly Color Cream = new Color(0.97f, 0.94f, 0.87f);
    static readonly Color DimCream = new Color(0.78f, 0.75f, 0.68f);
    static readonly Color Red = new Color(0.9f, 0.27f, 0.22f);
    static readonly Color Empty = new Color(1f, 1f, 1f, 0.16f);

    static MutinyWarning instance;
    Font titleFont, bodyFont;
    RectTransform root;

    // The strip: one row per player with strikes.
    class Row { public int seat; public RectTransform rect; public Image[] pips; public Text name; public string who; public float pulse; }
    const float RowWidth = 500f;
    readonly List<Row> rows = new List<Row>();
    RectTransform strip;
    CanvasGroup stripGroup;

    // The banner.
    RectTransform banner;
    CanvasGroup bannerGroup;
    Text bannerTitle, bannerLine;
    float bannerAt = -100f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[MutinyWarning]").AddComponent<MutinyWarning>();
    }

    void Awake()
    {
        instance = this;
        var theme = UiTheme.Load();
        var fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        bodyFont = theme != null && theme.body != null ? theme.body : fallback;
        titleFont = theme != null && theme.title != null ? theme.title : bodyFont;

        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 127; // over the HUD and the notes, under the part cards (130) and the pause menu
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root = (RectTransform)transform;
        BuildStrip();
        BuildBanner();
    }

    void OnEnable() => GameEvents.OrderResolved += OnResolved;
    void OnDisable() => GameEvents.OrderResolved -= OnResolved;
    void OnDestroy() { if (instance == this) instance = null; }

    static int Humans()
    {
        int n = 0;
        foreach (var c in CrewRegistry.All) if (!c.IsBot) n++;
        return n;
    }

    void OnResolved(ActiveOrder o, Choice choice)
    {
        if (o == null || o.Assignee == null || o.Assignee.IsBot || !MutinyWatch.Active) return;
        int seat = o.Assignee.Seat;
        int strikes = MutinyWatch.Streak(seat);
        if (strikes >= MutinyWatch.Limit) strikes = 0; // over the side: nothing left to warn them about
        var row = SetStrikes(seat, strikes);
        bool counted = choice == Choice.Refuse || choice == Choice.Expired;
        if (!counted || row == null) return;
        row.pulse = 1f;

        if (MutinyWatch.IsWarning(o, choice)) ShowBanner(seat, choice);
        else AudioManager.Instance?.PlayStinger(UiStingers.Neutral, 0.6f);
    }

    // ---------- Strip ----------

    void BuildStrip()
    {
        strip = new GameObject("Patience", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        strip.SetParent(root, false);
        // Bottom left, just above the Captain's speaker strip and under the crewmates' whisper card: the middle of the
        // screen is where your character stands.
        strip.anchorMin = strip.anchorMax = new Vector2(0f, 0f);
        strip.pivot = new Vector2(0f, 0f);
        strip.anchoredPosition = new Vector2(40f, 168f);
        stripGroup = strip.GetComponent<CanvasGroup>();
        stripGroup.alpha = 0f;
        stripGroup.blocksRaycasts = false;
    }

    Row SetStrikes(int seat, int strikes)
    {
        var row = rows.Find(r => r.seat == seat);
        if (strikes <= 0)
        {
            if (row != null) { Destroy(row.rect.gameObject); rows.Remove(row); Layout(); }
            return null;
        }
        if (row == null) { row = MakeRow(seat); rows.Add(row); Layout(); }
        for (int i = 0; i < row.pips.Length; i++) row.pips[i].color = i < strikes ? Red : Empty;
        // On the last chance the strip also says how to get out of it, so the banner can stay short.
        row.name.text = row.who + (strikes >= MutinyWatch.Warning ? "LAST CHANCE  ·  REPORT ONE DONE" : "CAPTAIN'S PATIENCE");
        row.name.color = strikes >= MutinyWatch.Warning ? new Color(1f, 0.62f, 0.55f) : DimCream;
        return row;
    }

    Row MakeRow(int seat)
    {
        var rect = new GameObject("Row", typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(strip, false);
        rect.sizeDelta = new Vector2(RowWidth, 50f);
        Fill(UiShapes.Panel(rect, "Back", Navy).rectTransform);
        var edge = UiShapes.Panel(rect, "Edge", Red);
        edge.rectTransform.anchorMin = new Vector2(0f, 0f); edge.rectTransform.anchorMax = new Vector2(0f, 1f);
        edge.rectTransform.pivot = new Vector2(0f, 0.5f);
        edge.rectTransform.sizeDelta = new Vector2(6f, -14f);
        edge.rectTransform.anchoredPosition = new Vector2(8f, 0f);

        string who = Humans() > 1 ? HudText.Seat(seat).ToUpperInvariant() + "  ·  " : "";
        var name = Label(rect, bodyFont, 19, DimCream, TextAnchor.MiddleLeft);
        name.text = who + "CAPTAIN'S PATIENCE";
        name.rectTransform.anchoredPosition = new Vector2(-50f, 0f);
        name.rectTransform.sizeDelta = new Vector2(RowWidth - 140f, 40f);

        var pips = new Image[MutinyWatch.Limit];
        for (int i = 0; i < pips.Length; i++)
        {
            var pip = new GameObject("Pip", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            pip.transform.SetParent(rect, false);
            pip.sprite = UiShapes.Circle;
            pip.raycastTarget = false;
            pip.rectTransform.sizeDelta = new Vector2(20f, 20f);
            pip.rectTransform.anchoredPosition = new Vector2(RowWidth * 0.5f - 100f + i * 30f, 0f);
            pips[i] = pip;
        }
        return new Row { seat = seat, rect = rect, pips = pips, name = name, who = who };
    }

    void Layout()
    {
        for (int i = 0; i < rows.Count; i++) rows[i].rect.anchoredPosition = new Vector2(RowWidth * 0.5f, 25f + i * 58f);
    }

    // ---------- Banner ----------

    void BuildBanner()
    {
        banner = new GameObject("LastWarning", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        banner.SetParent(root, false);
        banner.anchorMin = banner.anchorMax = new Vector2(0.5f, 0.68f);
        banner.sizeDelta = new Vector2(720f, 130f);
        bannerGroup = banner.GetComponent<CanvasGroup>();
        bannerGroup.alpha = 0f;
        bannerGroup.blocksRaycasts = false;

        var shadow = UiShapes.Panel(banner, "Shadow", new Color(0f, 0f, 0f, 0.6f), true);
        shadow.rectTransform.sizeDelta = banner.sizeDelta + new Vector2(48f, 48f);
        shadow.rectTransform.anchoredPosition = new Vector2(0f, -6f);
        var edge = UiShapes.Panel(banner, "Edge", Red);
        edge.rectTransform.sizeDelta = banner.sizeDelta + new Vector2(6f, 6f);
        var back = UiShapes.Panel(banner, "Back", Navy);
        back.rectTransform.sizeDelta = banner.sizeDelta;

        bannerTitle = Label(banner, titleFont, 50, Red, TextAnchor.MiddleCenter);
        bannerTitle.rectTransform.anchoredPosition = new Vector2(0f, 24f);
        bannerTitle.rectTransform.sizeDelta = new Vector2(680f, 64f);
        bannerLine = Label(banner, bodyFont, 28, Cream, TextAnchor.MiddleCenter);
        bannerLine.rectTransform.anchoredPosition = new Vector2(0f, -32f);
        bannerLine.rectTransform.sizeDelta = new Vector2(680f, 40f);
    }

    void ShowBanner(int seat, Choice choice)
    {
        bool several = Humans() > 1;
        bannerTitle.text = several ? $"{HudText.Seat(seat).ToUpperInvariant()}  ·  LAST WARNING" : "LAST WARNING";
        bannerLine.text = choice == Choice.Expired
            ? "Running out of time counts as a no. One more and you go overboard."
            : "One more no and the Captain throws you overboard.";
        bannerAt = Time.unscaledTime;
        banner.localScale = Vector3.one * 1.18f;
        AudioManager.Instance?.PlayStinger(UiStingers.Bad, 1f);
    }

    void Update()
    {
        float now = Time.unscaledTime, dt = Time.unscaledDeltaTime;
        bool over = GameManager.Instance == null || GameManager.Instance.Overboard || !MutinyWatch.Active;

        // Strip: shown while anyone has strikes; a strike pulses its row.
        bool bannerUp = now - bannerAt < bannerSeconds;
        float want = !over && rows.Count > 0 && !bannerUp ? 1f : 0f; // one message at a time: the strip waits for the banner
        stripGroup.alpha = Mathf.MoveTowards(stripGroup.alpha, want, dt * 4f);
        foreach (var r in rows)
        {
            r.pulse = Mathf.MoveTowards(r.pulse, 0f, dt * 1.6f);
            r.rect.localScale = Vector3.one * (1f + 0.12f * Mathf.Sin(r.pulse * Mathf.PI));
        }

        // Banner: pops in, holds, fades; the title throbs while it's up.
        float age = now - bannerAt;
        bool up = !over && age < bannerSeconds;
        bannerGroup.alpha = Mathf.MoveTowards(bannerGroup.alpha, up ? 1f : 0f, dt * (up ? 8f : 2.5f));
        banner.localScale = Vector3.one * Mathf.Lerp(banner.localScale.x, 1f, 1f - Mathf.Exp(-dt * 10f));
        if (up) bannerTitle.color = Color.Lerp(Red, new Color(1f, 0.55f, 0.45f), 0.5f + 0.5f * Mathf.Sin(age * 7f));
    }

    // ---------- Helpers ----------

    static void Fill(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    static Text Label(RectTransform parent, Font font, int size, Color c, TextAnchor a)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = font; t.fontSize = size; t.color = c; t.alignment = a;
        t.supportRichText = true;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }
}
