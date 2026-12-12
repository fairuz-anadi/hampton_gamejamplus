using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Five parts instead of three. The three drawn part cards (PartCard) stay as they are. Two more are told the Stanley
/// Parable way, white words on black:
///   PART ONE            Just doing my job                Part 1 (PartCard)
///   PART TWO            Why is he asking me this?        Part 2, first half (PartCard)
///   PART TWO AND A HALF The Captain is drunk. (Or is he?) Part 2, once half its orders are out (here)
///   PART THREE          What are we sailing toward?      Part 3 (PartCard)
///   PART FOUR           The wheel is yours.              The iceberg (here)
/// Chapter (1-5) is the part of the story the voyage is in. Time is frozen while a card shows; Enter / Space / A skips it.
/// Spawns itself in Ship.
/// </summary>
public class ChapterCards : MonoBehaviour
{
    public static bool IsShowing { get; private set; }

    /// <summary>1-5 through the voyage, 0 before it starts.</summary>
    public static int Chapter
    {
        get
        {
            var gm = GameManager.Instance;
            if (gm == null) return 0;
            switch (gm.State)
            {
                case GameState.Part1: return 1;
                case GameState.Part2: return SecondHalfOfPart2() ? 3 : 2;
                case GameState.Part3: return 4;
                case GameState.Iceberg: return 5;
                default: return 0;
            }
        }
    }

    static readonly (string part, string title, string sub)[] Cards =
    {
        ("PART TWO AND A HALF", "The Captain is drunk.", "(Or is he?)"),
        ("PART FOUR", "The wheel is yours.", ""),
    };

    static ChapterCards instance;
    int shown; // highest chapter whose card has played (or been passed)
    int showing = -1;
    float t, prevScale = 1f;
    Canvas canvas;
    Image black;
    Text partText, titleText, subText;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || instance != null) return;
        instance = new GameObject("[ChapterCards]").AddComponent<ChapterCards>();
    }

    void OnDestroy()
    {
        if (instance == this) instance = null;
        if (IsShowing) { IsShowing = false; Time.timeScale = prevScale; }
    }

    static bool SecondHalfOfPart2()
    {
        var od = OrderDirector.Instance;
        if (od == null || od.Orders == null) return false;
        int first = -1, count = 0;
        for (int i = 0; i < od.Orders.Count; i++)
        {
            if (od.Orders[i] == null || od.Orders[i].part != 2) continue;
            if (first < 0) first = i;
            count++;
        }
        if (first < 0 || count < 2) return false;
        return od.NextIndex - first > count / 2;
    }

    void Update()
    {
        int chapter = Chapter;
        if (chapter == 0) { shown = 0; }
        if (showing < 0)
        {
            // A new voyage (or skipping ahead) never replays a card for a chapter already passed.
            if (chapter < shown) shown = chapter;
            int card = chapter == 3 ? 0 : chapter == 5 ? 1 : -1;
            if (chapter > shown)
            {
                if (card < 0) { shown = chapter; return; }
                if (PartCard.IsShowing || StoryEnding.IsShowing || OpeningDirector.HandoffPending
                    || (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused)) return;
                shown = chapter;
                Begin(card);
            }
            return;
        }

        t += Time.unscaledDeltaTime;
        const float fade = 0.45f, hold = 2.8f;
        float a = t < fade ? t / fade : t < fade + hold ? 1f : 1f - (t - fade - hold) / fade;
        if (t > 0.7f && t < fade + hold && Skip()) t = fade + hold;
        SetAlpha(Mathf.Clamp01(a));
        if (t >= fade * 2f + hold)
        {
            showing = -1;
            canvas.gameObject.SetActive(false);
            IsShowing = false;
            Time.timeScale = prevScale;
        }
    }

    void Begin(int card)
    {
        if (canvas == null) Build();
        showing = card;
        t = 0f;
        partText.text = Cards[card].part;
        titleText.text = Cards[card].title;
        subText.text = Cards[card].sub;
        SetAlpha(0f);
        canvas.gameObject.SetActive(true);
        IsShowing = true;
        prevScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
    }

    void SetAlpha(float a)
    {
        black.color = new Color(0f, 0f, 0f, a);
        foreach (var x in new[] { partText, titleText, subText })
        {
            var c = x.color;
            x.color = new Color(c.r, c.g, c.b, a);
        }
    }

    static bool Skip()
    {
        var kb = Keyboard.current;
        if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) return true;
        foreach (var pad in Gamepad.all) if (pad.buttonSouth.wasPressedThisFrame) return true;
        return false;
    }

    void Build()
    {
        canvas = new GameObject("ChapterCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        black = new GameObject("Black", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        black.transform.SetParent(canvas.transform, false);
        var r = black.rectTransform;
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one; r.offsetMin = r.offsetMax = Vector2.zero;
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        partText = Label(font, 30, FontStyle.Normal, new Color(0.75f, 0.73f, 0.68f), new Vector2(0f, 110f));
        titleText = Label(font, 78, FontStyle.Italic, new Color(0.97f, 0.95f, 0.9f), new Vector2(0f, 10f));
        subText = Label(font, 34, FontStyle.Italic, new Color(0.8f, 0.78f, 0.72f), new Vector2(0f, -80f));
        canvas.gameObject.SetActive(false);
    }

    Text Label(Font font, int size, FontStyle style, Color color, Vector2 pos)
    {
        var x = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        x.transform.SetParent(canvas.transform, false);
        x.font = font;
        x.fontSize = size;
        x.fontStyle = style;
        x.color = color;
        x.alignment = TextAnchor.MiddleCenter;
        x.horizontalOverflow = HorizontalWrapMode.Overflow;
        x.raycastTarget = false;
        var r = x.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.anchoredPosition = pos;
        r.sizeDelta = new Vector2(1600f, 120f);
        return x;
    }
}
