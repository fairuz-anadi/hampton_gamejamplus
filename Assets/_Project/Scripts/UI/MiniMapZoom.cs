using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Makes Rabib's minimap easier to navigate by, without touching it: draws it a little bigger so the room names are
/// readable, adds an "M  Map" hint under it, and M (or the gamepad's D-pad down) opens it as a large deck map in the
/// middle of the screen that shows more of the ship; M again (or Esc) puts it back. Works on whatever MiniMap the
/// scene has, so rebuilding the minimap (Rabib > Build MiniMap) needs nothing here. Spawns itself in gameplay scenes.
/// (Incubation playtest: "add a minimap for navigation" - it was there, just too small to notice.) Owner: Anadi.
/// </summary>
public class MiniMapZoom : MonoBehaviour
{
    public float smallScale = 1.3f;
    public float bigScale = 2.5f;
    [Tooltip("Metres from you to the panel edge on the large map (the small one keeps the minimap's own setting).")]
    public float bigViewRadius = 30f;

    static MiniMapZoom instance;
    static readonly FieldInfo RadiusField = typeof(MiniMap).GetField("viewRadiusMetres", BindingFlags.Instance | BindingFlags.NonPublic);

    MiniMap map;
    RectTransform rect;
    Vector2 homePos;
    float smallRadius = -1f, t; // t: 0 small, 1 big
    bool big;
    Text hint;
    Canvas layer;

    // The HUD canvas the minimap lives on draws under everything (10), so the mission box, task arrows, crew bubbles
    // and the patience strip covered it, the open map worst of all (playtest: "the minimap gets hid behind something").
    // Its own sorting puts it over those: the corner map at 35 (over the mission box and arrows at 30, under the
    // crew's bubbles), the open map at 128 (over the meters card and the patience strip, under the part cards).
    const int SmallOrder = 35, BigOrder = 128;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || !GameSystems.IsGameplayScene(scene.name) || instance != null) return;
        new GameObject("[MiniMapZoom]").AddComponent<MiniMapZoom>();
    }

    void Awake() => instance = this;
    void OnDestroy() { if (instance == this) instance = null; }

    void Update()
    {
        if (map == null && !Attach()) return;
        // The Captain's throwing someone over the side (OverboardThrow): no map over that.
        if (GameManager.Instance != null && GameManager.Instance.Overboard) { if (rect.gameObject.activeSelf) rect.gameObject.SetActive(false); return; }

        bool paused = PauseMenu.Instance != null && PauseMenu.Instance.IsPaused;
        bool blocked = paused || ChartView.IsOpen || ClueCloseUp.IsOpen || CaptainTalk.IsOpen || ChoiceFeedback.IsShowing || CodeLock.IsOpen;
        var kb = Keyboard.current;
        bool toggle = kb != null && kb.mKey.wasPressedThisFrame;
        foreach (var pad in Gamepad.all) toggle |= pad.dpad.down.wasPressedThisFrame;
        if (big && (blocked || (kb != null && kb.escapeKey.wasPressedThisFrame))) big = false;
        else if (toggle && !blocked) big = !big;

        t = Mathf.MoveTowards(t, big ? 1f : 0f, Time.unscaledDeltaTime * 5f);
        float e = t * t * (3f - 2f * t);

        // Big: centred on the screen (the canvas is 1920x1080 at reference; the panel's pivot is its top-left corner).
        var size = rect.sizeDelta;
        var parent = rect.parent as RectTransform;
        var canvasSize = parent != null ? parent.rect.size : new Vector2(1920f, 1080f);
        var centred = new Vector2((canvasSize.x - size.x * bigScale) * 0.5f, -(canvasSize.y - size.y * bigScale) * 0.5f);
        rect.anchoredPosition = Vector2.Lerp(homePos, centred, e);
        rect.localScale = Vector3.one * Mathf.Lerp(smallScale, bigScale, e);
        if (RadiusField != null && smallRadius > 0f) RadiusField.SetValue(map, Mathf.Lerp(smallRadius, bigViewRadius, e));
        if (big || t > 0f) rect.SetAsLastSibling(); // over the order cards while it's open
        if (layer != null) layer.sortingOrder = big || t > 0f ? BigOrder : SmallOrder;

        if (hint != null)
        {
            bool pad = Gamepad.current != null && (kb == null || Gamepad.current.lastUpdateTime > kb.lastUpdateTime);
            hint.text = big ? (pad ? "D-pad down  close" : "M  close") : (pad ? "D-pad down  map" : "M  map");
        }
    }

    bool Attach()
    {
        map = FindAnyObjectByType<MiniMap>();
        if (map == null || !(map.transform is RectTransform r) || !(r.parent is RectTransform)) { map = null; return false; } // not on the HUD yet
        rect = r;
        homePos = rect.anchoredPosition;
        if (RadiusField != null) smallRadius = (float)RadiusField.GetValue(map);
        layer = rect.GetComponent<Canvas>();
        if (layer == null) layer = rect.gameObject.AddComponent<Canvas>();
        layer.overrideSorting = true;
        layer.sortingOrder = SmallOrder;

        var theme = UiTheme.Load();
        hint = new GameObject("MapHint", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        hint.transform.SetParent(rect, false);
        hint.font = theme != null && theme.body != null ? theme.body : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        hint.fontSize = 13;
        hint.color = new Color(0.97f, 0.94f, 0.87f, 0.85f);
        hint.alignment = TextAnchor.UpperCenter;
        hint.raycastTarget = false;
        var hr = hint.rectTransform;
        hr.anchorMin = hr.anchorMax = new Vector2(0.5f, 0f);
        hr.pivot = new Vector2(0.5f, 1f);
        hr.anchoredPosition = new Vector2(0f, -4f);
        hr.sizeDelta = new Vector2(180f, 18f);
        hint.gameObject.AddComponent<Shadow>().effectDistance = new Vector2(1f, -1f);
        return true;
    }
}
