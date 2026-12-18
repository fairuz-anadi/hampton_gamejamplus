using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// A short note on the right of the screen for the things on the ship that matter but had no reaction of their own
/// (mentor Rakib Jahan, incubation: "reaction to every meaningful thing the player does"): an ice warning coming in,
/// being delivered or lost, a station breaking, a repair, a call for help. Orders already have the meters card and
/// note (ChoiceFeedback) and the consequence lines (RememberNotes); this sits on the right, under the readout and dial. Green for good,
/// red for bad, brass for news. Spawns itself in gameplay scenes, built in code, changes nothing else. Owner: Anadi.
/// </summary>
public class ActionNotes : MonoBehaviour
{
    public float holdSeconds = 3.4f;

    static readonly Color Navy = new Color(0.075f, 0.095f, 0.15f, 0.9f);
    static readonly Color Cream = new Color(0.97f, 0.94f, 0.87f);
    static readonly Color Good = new Color(0.45f, 0.85f, 0.5f);
    static readonly Color Bad = new Color(0.92f, 0.38f, 0.32f);
    static readonly Color News = new Color(0.86f, 0.68f, 0.34f);

    class Note { public RectTransform rect; public CanvasGroup group; public float born; public int slot; public string text; }

    static ActionNotes instance;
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
        new GameObject("[ActionNotes]").AddComponent<ActionNotes>();
    }

    void Awake()
    {
        instance = this;
        var theme = UiTheme.Load();
        font = theme != null && theme.body != null ? theme.body : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 120; // under the meters card (125) and RememberNotes (126)
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        root = (RectTransform)transform;
    }

    void OnEnable()
    {
        GameEvents.IceWarningArrived += OnArrived;
        GameEvents.IceWarningDelivered += OnDelivered;
        GameEvents.IceWarningLost += OnLost;
        GameEvents.StationBroken += OnBroken;
        GameEvents.StationRepaired += OnRepaired;
        GameEvents.HelpCalled += OnHelp;
    }

    void OnDisable()
    {
        GameEvents.IceWarningArrived -= OnArrived;
        GameEvents.IceWarningDelivered -= OnDelivered;
        GameEvents.IceWarningLost -= OnLost;
        GameEvents.StationBroken -= OnBroken;
        GameEvents.StationRepaired -= OnRepaired;
        GameEvents.HelpCalled -= OnHelp;
    }

    void OnDestroy() { if (instance == this) instance = null; }

    static bool Playing => GameManager.Instance == null || GameManager.Instance.State == GameState.Part1
        || GameManager.Instance.State == GameState.Part2 || GameManager.Instance.State == GameState.Part3;

    void OnArrived(int n) { if (Playing) Show("An ice warning came in at the Wireless desk. Carry it to the Bridge!", News); }
    void OnDelivered(int n) { if (Playing) Show("Ice warning delivered to the Bridge. The ship is safer.", Good); }
    void OnLost(int n) { if (Playing) Show("An ice warning was lost. The ship is less safe.", Bad); }

    void OnBroken(StationType t, ICrewActor by)
    {
        if (Playing) Show($"The {HudText.StationName(t)} just broke! Hold {HudText.KeyFor(HudText.Key.Interact, null)} there to repair it.", Bad);
    }

    void OnRepaired(StationType t, ICrewActor by)
    {
        if (!Playing) return;
        string who = by != null ? (by.IsBot ? CrewRegistry.SeatName(by.Seat) : "You") : "Someone";
        Show($"{who} repaired the {HudText.StationName(t)}.", Good);
    }

    void OnHelp(ICrewActor who, StationType t)
    {
        if (Playing && who != null && !who.IsBot) Show("You called for help. A crewmate is on the way.", News);
    }

    void Show(string text, Color tint)
    {
        if (notes.Exists(n => n.text == text)) return;
        int slot = 0;
        while (notes.Exists(n => n.slot == slot)) slot++;
        if (slot > 2) return;

        var rect = new GameObject("Note", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        rect.SetParent(root, false);
        rect.anchorMin = rect.anchorMax = new Vector2(1f, 1f);
        rect.pivot = new Vector2(1f, 1f);
        var group = rect.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;

        var label = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        label.transform.SetParent(rect, false);
        label.font = font; label.fontSize = 23; label.color = Cream; label.text = text;
        label.alignment = TextAnchor.MiddleLeft;
        label.horizontalOverflow = HorizontalWrapMode.Overflow;
        label.raycastTarget = false;
        float w = label.preferredWidth + 60f;
        rect.sizeDelta = new Vector2(w, 44f);

        var back = UiShapes.Panel(rect, "Back", Navy);
        back.rectTransform.anchorMin = Vector2.zero; back.rectTransform.anchorMax = Vector2.one;
        back.rectTransform.sizeDelta = Vector2.zero;
        back.transform.SetAsFirstSibling();
        var edge = UiShapes.Panel(rect, "Edge", tint);
        edge.rectTransform.anchorMin = new Vector2(0f, 0f); edge.rectTransform.anchorMax = new Vector2(0f, 1f);
        edge.rectTransform.pivot = new Vector2(0f, 0.5f);
        edge.rectTransform.sizeDelta = new Vector2(6f, -10f);
        edge.rectTransform.anchoredPosition = new Vector2(5f, 0f);

        var lr = label.rectTransform;
        lr.anchorMin = lr.anchorMax = new Vector2(0f, 0.5f);
        lr.pivot = new Vector2(0f, 0.5f);
        lr.anchoredPosition = new Vector2(28f, 0f);
        lr.sizeDelta = new Vector2(label.preferredWidth + 4f, 40f);

        notes.Add(new Note { rect = rect, group = group, born = Time.unscaledTime, slot = slot, text = text });
    }

    void Update()
    {
        float now = Time.unscaledTime;
        for (int i = notes.Count - 1; i >= 0; i--)
        {
            var n = notes[i];
            float age = now - n.born;
            float inT = Mathf.Clamp01(age / 0.3f);
            float outT = Mathf.Clamp01((age - 0.3f - holdSeconds) / 0.4f);
            // Right side, under the readout and the time-of-day dial (the top centre has the mission card).
            n.rect.anchoredPosition = new Vector2(-24f + (1f - inT) * 30f, -250f - n.slot * 52f - outT * 10f);
            n.group.alpha = Mathf.Min(inT * 1.6f, 1f - outT);
            if (outT >= 1f) { Destroy(n.rect.gameObject); notes.RemoveAt(i); }
        }
    }
}
