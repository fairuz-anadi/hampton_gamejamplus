using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The short, strange endings, told the Stanley Parable way: the screen goes black, the Captain's narration types
/// itself out line by line, then the ending's name, then "Press Enter to sail again" starts the voyage over (and the
/// Captain remembers it next time, VoyageMemory). Used for the Broom Closet ending and the Lifeboat ending
/// (StanleyEvents). The usual four endings still go through Results.
/// Built in code. Time is frozen while it shows.
/// </summary>
public class StoryEnding : MonoBehaviour
{
    public static bool IsShowing { get; private set; }

    static StoryEnding running;

    /// <summary>Ends the voyage here with this narration and title. memoryKey is what VoyageMemory remembers.</summary>
    public static void Play(string title, string[] lines, string memoryKey)
    {
        if (running != null) return;
        var gm = GameManager.Instance;
        if (gm != null && (gm.Overboard || gm.State >= GameState.Iceberg)) return;
        VoyageMemory.RecordEnding(memoryKey);
        running = new GameObject("[StoryEnding]").AddComponent<StoryEnding>();
        running.StartCoroutine(running.Show(title, lines));
    }

    void OnDestroy()
    {
        if (running == this) running = null;
        if (IsShowing) { IsShowing = false; Time.timeScale = 1f; }
    }

    IEnumerator Show(string title, string[] lines)
    {
        IsShowing = true;
        OrderDirector.Instance?.Stop();
        CaptainDirector.Instance?.Silence();
        if (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused) PauseMenu.Instance.Resume();

        var canvas = new GameObject("EndingCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        var black = new GameObject("Black", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        black.transform.SetParent(canvas.transform, false);
        Stretch(black.rectTransform);
        black.color = new Color(0f, 0f, 0f, 0f);

        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var body = Label(canvas.transform, font, 34, FontStyle.Italic, new Color(0.92f, 0.9f, 0.84f), new Vector2(0f, 90f), new Vector2(1400f, 520f));
        var head = Label(canvas.transform, font, 64, FontStyle.Bold, new Color(0.95f, 0.8f, 0.45f), new Vector2(0f, -250f), new Vector2(1600f, 110f));
        var hint = Label(canvas.transform, font, 26, FontStyle.Normal, new Color(0.7f, 0.7f, 0.72f), new Vector2(0f, -400f), new Vector2(1200f, 60f));

        // Fade to black while the game keeps moving a moment, then freeze it.
        for (float t = 0f; t < 1.2f; t += Time.unscaledDeltaTime)
        {
            black.color = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, t / 1.2f));
            yield return null;
        }
        black.color = Color.black;
        Time.timeScale = 0f;

        string shown = "";
        foreach (var line in lines)
        {
            if (shown.Length > 0) shown += "\n\n";
            for (int i = 1; i <= line.Length; i++)
            {
                body.text = shown + line.Substring(0, i);
                if (Skip()) { i = line.Length; body.text = shown + line; }
                yield return WaitReal(0.028f);
            }
            shown += line;
            yield return WaitReal(0.9f);
        }

        yield return WaitReal(0.6f);
        head.text = title;
        yield return WaitReal(1.2f);
        hint.text = "Press Enter to sail again";
        while (!Confirm()) yield return null;

        hint.text = "";
        IsShowing = false;
        Time.timeScale = 1f;
        GameManager.Restart();
    }

    static IEnumerator WaitReal(float seconds)
    {
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime) yield return null;
    }

    static bool Skip()
    {
        var kb = Keyboard.current;
        if (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)) return true;
        foreach (var pad in Gamepad.all) if (pad.buttonSouth.wasPressedThisFrame) return true;
        return false;
    }

    static bool Confirm()
    {
        var kb = Keyboard.current;
        if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)) return true;
        foreach (var pad in Gamepad.all) if (pad.buttonSouth.wasPressedThisFrame || pad.startButton.wasPressedThisFrame) return true;
        return false;
    }

    static void Stretch(RectTransform r)
    {
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    static Text Label(Transform parent, Font font, int size, FontStyle style, Color color, Vector2 pos, Vector2 box)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = font;
        t.fontSize = size;
        t.fontStyle = style;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        t.text = "";
        var r = t.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
        r.anchoredPosition = pos;
        r.sizeDelta = box;
        return t;
    }
}
