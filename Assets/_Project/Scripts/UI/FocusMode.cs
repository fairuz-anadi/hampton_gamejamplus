using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One thing at a time (playtest: "there are lots of things on the screen right now"). While a centred card is open
/// (the meters card after an answer, a clue close-up, the number lock, the chart) the rest of the HUD fades almost
/// away: minimap, readouts, mission panel, the Captain's speaker strip, the patience strip, name tags. It all comes
/// back when the card closes. Works on whole canvases, so nobody's HUD script needs to know about it: a canvas with no
/// CanvasGroup of its own gets one from here and fades; one whose owner already drives a CanvasGroup on it is switched
/// off for the moment instead, so the two never fight. Spawns itself in gameplay scenes. Owner: Anadi.
/// </summary>
public class FocusMode : MonoBehaviour
{
    [Tooltip("How visible the rest of the HUD stays while a card is open.")]
    [Range(0f, 1f)] public float dimTo = 0.06f;

    // Canvases at or above this sorting order are screens of their own (cards, menus, results) and are left alone.
    const int ScreenOrder = 44;

    static FocusMode instance;
    readonly Dictionary<Canvas, CanvasGroup> faded = new Dictionary<Canvas, CanvasGroup>();
    readonly HashSet<Canvas> switchedOff = new HashSet<Canvas>();
    readonly List<Canvas> scratch = new List<Canvas>();
    float level = 1f, nextScan;
    bool wasFocused;

    public static bool Focused => ChoiceFeedback.IsShowing || ClueCloseUp.TakesFocus || CodeLock.TakesFocus || ChartView.IsOpen;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[FocusMode]").AddComponent<FocusMode>();
    }

    void Awake() => instance = this;
    void OnDestroy() { if (instance == this) instance = null; RestoreAll(); }

    void LateUpdate()
    {
        bool focused = Focused;
        if (focused && !wasFocused) nextScan = 0f; // look straight away when a card opens
        wasFocused = focused;
        level = Mathf.MoveTowards(level, focused ? dimTo : 1f, Time.unscaledDeltaTime * (focused ? 8f : 4f));

        if (level >= 1f && !focused)
        {
            if (faded.Count > 0 || switchedOff.Count > 0) RestoreAll();
            return;
        }

        // Pick up the HUD canvases (they spawn at different times), a couple of times a second.
        if (Time.unscaledTime >= nextScan)
        {
            nextScan = Time.unscaledTime + 0.5f;
            foreach (var c in FindObjectsByType<Canvas>())
            {
                if (!IsHud(c) || faded.ContainsKey(c) || switchedOff.Contains(c)) continue;
                if (c.GetComponent<CanvasGroup>() == null) faded[c] = c.gameObject.AddComponent<CanvasGroup>();
                else if (c.enabled && focused) { c.enabled = false; switchedOff.Add(c); }
            }
        }

        scratch.Clear();
        foreach (var kv in faded)
        {
            if (kv.Key == null || kv.Value == null) { scratch.Add(kv.Key); continue; }
            kv.Value.alpha = level;
        }
        foreach (var c in scratch) faded.Remove(c);
        // The switched-off ones come back as soon as the card starts to close.
        if (!focused && switchedOff.Count > 0)
        {
            foreach (var c in switchedOff) if (c != null) c.enabled = true;
            switchedOff.Clear();
        }
    }

    static bool IsHud(Canvas c)
    {
        if (!c.isRootCanvas || c.renderMode == RenderMode.WorldSpace) return false;
        // The patience strip sits over the cards' order for its own reasons, but it's HUD all the same.
        if (c.GetComponent<MutinyWarning>() != null) return true;
        return c.sortingOrder < ScreenOrder;
    }

    void RestoreAll()
    {
        foreach (var kv in faded) if (kv.Value != null) Destroy(kv.Value);
        faded.Clear();
        foreach (var c in switchedOff) if (c != null) c.enabled = true;
        switchedOff.Clear();
    }
}
