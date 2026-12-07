using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Says what an answer meant, the way choice-driven games mark a consequence: "The crew will remember that." slides in
/// at the top of the screen when a player's answer clearly moves a meter, beside the numbers on the card or note
/// (ChoiceFeedback.AnswerShown). One line per meter that moved by RememberAt or more, the biggest first, two at most.
/// A green diamond for a meter that went up, red for down. Spawns itself in gameplay scenes, built in code.
/// (Incubation polish: make choices feel heavier.) Owner: Samprity.
/// </summary>
public class RememberNotes : MonoBehaviour
{
    [Tooltip("A meter must move at least this much for its line to show.")]
    public int rememberAt = 4;
    public float holdSeconds = 3.2f;

    static readonly Color Navy = new Color(0.075f, 0.095f, 0.15f, 0.9f);
    static readonly Color Cream = new Color(0.97f, 0.94f, 0.87f);
    static readonly Color Up = new Color(0.45f, 0.85f, 0.5f), Down = new Color(0.92f, 0.38f, 0.32f);

    class Note
    {
        public RectTransform rect;
        public CanvasGroup group;
        public float born;
        public int slot;
    }

    static RememberNotes instance;
    RectTransform root;
    Font font;
    readonly List<Note> notes = new List<Note>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[RememberNotes]").AddComponent<RememberNotes>();
    }

    void Awake()
    {
        instance = this;
        var theme = UiTheme.Load();
        font = theme != null && theme.body != null ? theme.body : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 126; // just over the meters card (125), under the part cards (130)
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root = (RectTransform)transform;
    }

    void OnEnable() => ChoiceFeedback.AnswerShown += OnAnswer;
    void OnDisable() => ChoiceFeedback.AnswerShown -= OnAnswer;
    void OnDestroy() { if (instance == this) instance = null; }

    void OnAnswer(ChoiceEntry e)
    {
        // The big meters card already says it, louder; only the small notes after it get a line here (Anadi).
        if (ChoiceFeedback.IsShowing) return;
        var lines = new List<(int size, string text, bool up)>();
        void Consider(int d, string up, string down) { if (Mathf.Abs(d) >= rememberAt) lines.Add((Mathf.Abs(d), d > 0 ? up : down, d > 0)); }
        Consider(e.delta.crewTrust, "The crew will remember that.", "The crew won't forget that.");
        Consider(e.delta.captainTrust, "The Captain is pleased with you.", "The Captain will remember that.");
        Consider(e.delta.shipSafety, "The ship is safer for it.", "The ship will pay for that.");
        lines.Sort((a, b) => b.size.CompareTo(a.size));
        for (int i = 0; i < lines.Count && i < 2; i++) Show(lines[i].text, lines[i].up);
    }

    void Show(string text, bool up)
    {
        // Older notes keep their place; a new one takes the first free row.
        int slot = 0;
        while (notes.Exists(n => n.slot == slot)) slot++;

        var rect = new GameObject("Note", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        rect.SetParent(root, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        var group = rect.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;

        var label = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(rect, false);
        label.font = font; label.fontSize = 24; label.color = Cream; label.text = text;
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.raycastTarget = false;
        float w = label.preferredWidth + 84f;
        rect.sizeDelta = new Vector2(w, 46f);

        var back = UiShapes.Panel(rect, "Back", Navy);
        back.rectTransform.anchorMin = Vector2.zero; back.rectTransform.anchorMax = Vector2.one;
        back.rectTransform.sizeDelta = Vector2.zero;
        back.transform.SetAsFirstSibling();
        var edge = UiShapes.Panel(rect, "Edge", up ? Up : Down);
        edge.rectTransform.anchorMin = new Vector2(0f, 0f); edge.rectTransform.anchorMax = new Vector2(0f, 1f);
        edge.rectTransform.pivot = new Vector2(0f, 0.5f);
        edge.rectTransform.sizeDelta = new Vector2(6f, -10f);
        edge.rectTransform.anchoredPosition = new Vector2(5f, 0f);

        var icon = new GameObject("Icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        icon.transform.SetParent(rect, false);
        icon.color = up ? Up : Down;
        icon.raycastTarget = false;
        var ir = icon.rectTransform;
        ir.anchorMin = ir.anchorMax = new Vector2(0f, 0.5f);
        ir.sizeDelta = new Vector2(13f, 13f);
        ir.anchoredPosition = new Vector2(34f, 0f);
        ir.localRotation = Quaternion.Euler(0f, 0f, 45f);

        var lr = label.rectTransform;
        lr.anchorMin = lr.anchorMax = new Vector2(0f, 0.5f);
        lr.pivot = new Vector2(0f, 0.5f);
        lr.anchoredPosition = new Vector2(56f, 0f);
        lr.sizeDelta = new Vector2(label.preferredWidth + 4f, 40f);

        notes.Add(new Note { rect = rect, group = group, born = Time.unscaledTime, slot = slot });
    }

    void Update()
    {
        float now = Time.unscaledTime; // the meters card pauses the game; the notes still play
        for (int i = notes.Count - 1; i >= 0; i--)
        {
            var n = notes[i];
            float age = now - n.born;
            // In: drop 24 px with a small overshoot. Out: fade and lift.
            float inT = Mathf.Clamp01(age / 0.35f);
            float outT = Mathf.Clamp01((age - 0.35f - holdSeconds) / 0.4f);
            float drop = Mathf.LerpUnclamped(24f, 0f, EaseOutBack(inT)) - outT * 12f;
            n.rect.anchoredPosition = new Vector2(0f, -36f - n.slot * 56f + drop);
            n.group.alpha = Mathf.Min(inT * 1.6f, 1f - outT);
            if (outT >= 1f) { Destroy(n.rect.gameObject); notes.RemoveAt(i); }
        }
    }

    static float EaseOutBack(float t)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        float u = t - 1f;
        return 1f + c3 * u * u * u + c1 * u * u;
    }
}
