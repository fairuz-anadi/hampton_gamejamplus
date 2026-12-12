using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// One short line, top left, that says what you are trying to do right now (mentor: "the player is not clear about
/// his goals"). The MissionPanel says what this order wants; this says what the voyage wants. It follows the five
/// parts (ChapterCards) and gives way to the moment: in the broom closet, counted down, or upstairs with an order
/// waiting. Spawns itself in Ship, built in code.
/// </summary>
public class GoalLine : MonoBehaviour
{
    public static bool Enabled = true;

    static GoalLine instance;
    Canvas canvas;
    RectTransform box;
    Text label;
    string last;
    float nextCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || instance != null) return;
        instance = new GameObject("[GoalLine]").AddComponent<GoalLine>();
    }

    void OnDestroy() { if (instance == this) instance = null; }

    void Start() => Build();

    void Update()
    {
        if (canvas == null || Time.unscaledTime < nextCheck) return;
        nextCheck = Time.unscaledTime + 0.25f;
        string goal = Enabled ? Goal() : null;
        bool on = goal != null && !PartCard.IsShowing && !ChapterCards.IsShowing && !StoryEnding.IsShowing
                  && !(PauseMenu.Instance != null && PauseMenu.Instance.IsPaused);
        canvas.enabled = on;
        if (on) StayClearOfMap();
        if (!on || goal == last) return;
        last = goal;
        label.text = goal;
        box.sizeDelta = new Vector2(Mathf.Min(760f, label.preferredWidth + 112f), 38f);
    }

    /// <summary>The minimap sits in the top-left corner too: the goal goes just under it (map, its "M map" hint, a gap).</summary>
    void StayClearOfMap()
    {
        float top = 10f;
        var map = FindAnyObjectByType<MiniMap>();
        if (map != null && map.isActiveAndEnabled && map.transform is RectTransform r)
        {
            var corners = new Vector3[4];
            r.GetWorldCorners(corners);
            var mapCanvas = r.GetComponentInParent<Canvas>();
            if (mapCanvas != null && mapCanvas.renderMode == RenderMode.ScreenSpaceOverlay && canvas.scaleFactor > 0f)
            {
                float bottom = Mathf.Min(corners[0].y, corners[1].y); // screen pixels from the bottom
                top = Mathf.Clamp((Screen.height - bottom) / canvas.scaleFactor + 34f, 10f, 700f);
            }
        }
        box.anchoredPosition = new Vector2(16f, -top);
    }

    static string Goal()
    {
        var gm = GameManager.Instance;
        if (gm == null || gm.Overboard) return null;
        int chapter = ChapterCards.Chapter;
        if (chapter == 0) return null;

        var player = FirstHuman();
        if (player != null && chapter < 5)
        {
            string room = Rooms.At(player.Position);
            if (StanleyEvents.CountdownSeat == player.Seat) return "Get back down to the deck. Now.";
            if (room == UpperDecksOpen.ClosetRoom) return "Leave the broom closet.";
            if (chapter <= 3 && UpperDecksOpen.FloorAt(player.Position) >= 1 && room != RecordsDeck.Room && HasOrder(player))
                return "Your order is down on the deck. Take the stairs down.";
        }

        var run = RunRecord.Mystery;
        switch (chapter)
        {
            case 1: return "Do as the Captain says. Follow the yellow line to each job.";
            case 2: return "Keep working, but listen closely. Some of his orders don't add up.";
            case 3:
                return run != null && run.ArchiveOpened
                    ? "You've seen what he's hiding. Keep the crew alive until Grey Cove."
                    : "Is he really drunk? Find both halves of the code. His secret is in the Purser's office.";
            case 4: return "Hear the Captain out. Where is this ship really going?";
            case 5: return "Take the wheel (hold Interact) and steer clear of the iceberg!";
        }
        return null;
    }

    static ICrewActor FirstHuman()
    {
        foreach (var c in CrewRegistry.All) if (!c.IsBot) return c;
        return null;
    }

    static bool HasOrder(ICrewActor c)
    {
        var o = OrderDirector.Instance != null ? OrderDirector.Instance.GetOrderFor(c) : null;
        return o != null && !o.IsResolved && o.Data != null;
    }

    void Build()
    {
        canvas = new GameObject("GoalCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var back = new GameObject("Goal", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        back.transform.SetParent(canvas.transform, false);
        back.color = new Color(0.07f, 0.08f, 0.12f, 0.82f);
        back.raycastTarget = false;
        box = back.rectTransform;
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(0f, 1f);
        box.anchoredPosition = new Vector2(16f, -10f);
        box.sizeDelta = new Vector2(600f, 38f);

        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var tag = MakeText(back.transform, font, "GOAL", 16, FontStyle.Bold, new Color(0.95f, 0.78f, 0.38f));
        tag.rectTransform.anchorMin = new Vector2(0f, 0f);
        tag.rectTransform.anchorMax = new Vector2(0f, 1f);
        tag.rectTransform.pivot = new Vector2(0f, 0.5f);
        tag.rectTransform.anchoredPosition = new Vector2(16f, 0f);
        tag.rectTransform.sizeDelta = new Vector2(70f, 0f);

        label = MakeText(back.transform, font, "", 19, FontStyle.Normal, new Color(0.97f, 0.95f, 0.9f));
        var r = label.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(84f, 0f);
        r.offsetMax = new Vector2(-16f, 0f);
        canvas.enabled = false;
    }

    static Text MakeText(Transform parent, Font font, string text, int size, FontStyle style, Color color)
    {
        var x = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        x.transform.SetParent(parent, false);
        x.font = font;
        x.text = text;
        x.fontSize = size;
        x.fontStyle = style;
        x.color = color;
        x.alignment = TextAnchor.MiddleLeft;
        x.horizontalOverflow = HorizontalWrapMode.Overflow;
        x.raycastTarget = false;
        return x;
    }
}
