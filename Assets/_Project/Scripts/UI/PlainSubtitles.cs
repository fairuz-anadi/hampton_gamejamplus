using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Playtest: the Captain's radio strip (dark card, portrait, channel, typewriter face) took too much of the screen,
/// and the team wants The Stanley Parable's narrator subtitles. Every CaptainSubtitles bar (the HUD's, the opening's)
/// is restyled at load to match: no card, no name, just his words in a plain white sans-serif, centred near the bottom,
/// with a thin dark outline and a soft drop shadow so they read over anything, each line fading in as it starts.
/// The Space hint stays at the right. The HUD prefab, HudBuilder and CaptainSubtitles are untouched.
/// </summary>
public class PlainSubtitles : MonoBehaviour
{
    const int LineSize = 30;
    const float Column = 1200f, LineTop = 12f, StripMinHeight = 100f, PaddingY = 76f, FadeSeconds = 0.35f;
    static readonly string[] Hidden = { "Band", "Trim", "Divider", "Channel", "Avatar", "Head" };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (FindAnyObjectByType<PlainSubtitles>() == null) new GameObject("[PlainSubtitles]").AddComponent<PlainSubtitles>();
    }

    static readonly System.Reflection.FieldInfo LineHome =
        typeof(CaptainSubtitles).GetField("lineHome", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

    Font sans;
    readonly HashSet<CaptainSubtitles> styled = new HashSet<CaptainSubtitles>();
    readonly Dictionary<CaptainSubtitles, int> lastLength = new Dictionary<CaptainSubtitles, int>();
    readonly Dictionary<CaptainSubtitles, float> lineStart = new Dictionary<CaptainSubtitles, float>();
    readonly List<CaptainSubtitles> bars = new List<CaptainSubtitles>();
    float nextLook;

    void Awake() => sans = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

    void LateUpdate()
    {
        // The HUD spawns its bars a little after load: look for new ones twice a second.
        if (Time.unscaledTime >= nextLook)
        {
            nextLook = Time.unscaledTime + 0.5f;
            bars.Clear();
            bars.AddRange(FindObjectsByType<CaptainSubtitles>(FindObjectsInactive.Include, FindObjectsSortMode.None));
        }
        foreach (var subs in bars) if (subs != null) Restyle(subs);
    }

    void Restyle(CaptainSubtitles subs)
    {
        var panel = subs.panel;
        if (panel == null || subs.line == null) return;

        foreach (var name in Hidden)
        {
            var t = panel.Find(name);
            if (t != null && t.gameObject.activeSelf) t.gameObject.SetActive(false);
        }

        // Once per bar; the bar keeps the line at its "home" (and wobbles it from there in Part 2), so home moves too.
        if (styled.Add(subs))
        {
            Words(subs.line, true);
            Words(subs.sizer, false);
            LineHome?.SetValue(subs, subs.line.rectTransform.anchoredPosition);
        }
        subs.stripMinHeight = StripMinHeight;
        subs.padding = new Vector2(subs.padding.x, PaddingY);

        // Stage directions (*hic*, *clink*) aren't words he says: they don't show, and their recordings were trimmed
        // to stop before them (mentor: "the Captain's voice reads out what's inside the asterisks").
        if (subs.line.text.IndexOf('*') >= 0) subs.line.text = WithoutDirections(subs.line.text);

        // Each new line (the bar empties the text, then types it out) fades in.
        int len = subs.line.text.Length;
        if (lastLength.TryGetValue(subs, out int was) && was == 0 && len > 0) lineStart[subs] = Time.unscaledTime;
        lastLength[subs] = len;
        float since = lineStart.TryGetValue(subs, out float at) ? Time.unscaledTime - at : FadeSeconds;
        subs.line.canvasRenderer.SetAlpha(Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(since / FadeSeconds)));
    }

    /// <summary>The line without *stage directions*, including one still being typed ("... *hi").</summary>
    public static string WithoutDirections(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        bool inside = false;
        foreach (char c in text)
        {
            if (c == '*') { inside = !inside; continue; }
            if (!inside) sb.Append(c);
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"[ \t]{2,}", " ").TrimEnd();
    }

    void Words(Text t, bool visible)
    {
        if (t == null) return;
        t.font = sans;
        t.fontSize = LineSize;
        t.fontStyle = FontStyle.Normal;
        t.lineSpacing = 1.1f;
        t.alignment = TextAnchor.UpperCenter;
        if (visible)
        {
            t.color = Color.white;
            foreach (var old in t.GetComponents<Shadow>()) Destroy(old); // Outline is a Shadow too
            var outline = t.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            outline.effectDistance = new Vector2(1.2f, -1.2f);
            var shadow = t.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.5f);
            shadow.effectDistance = new Vector2(2f, -3f);
        }
        var r = t.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
        r.pivot = new Vector2(0.5f, 1f);
        r.sizeDelta = new Vector2(Column, r.sizeDelta.y);
        r.anchoredPosition = new Vector2(0f, -LineTop);
    }
}
