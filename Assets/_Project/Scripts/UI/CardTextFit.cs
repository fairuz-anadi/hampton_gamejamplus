using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Playtest: on some cards (warnings, orders, notes) the writing ran out past the card's edges. Rather than chase
/// every card's code, this watches all on-screen text that sits on a card (an Image behind it, a few levels up): when
/// the drawn words reach past the card's edges, the text is wrapped to its box and shrunk just enough to fit
/// (Unity's best fit, down to 55 % of its size), and the box itself is pulled back inside the card if it stuck out.
/// The card can be a parent Image or a panel drawn behind the text (a sibling "Back"). Each fix is logged once
/// ("[CardTextFit]"). Subtitles, the minimap, world-space name tags and text that sizes itself are left alone. Nobody's UI code changes.
/// </summary>
public class CardTextFit : MonoBehaviour
{
    const float Margin = 4f, CheckEvery = 0.2f, MinScale = 0.55f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (FindAnyObjectByType<CardTextFit>() == null)
        {
            var go = new GameObject("[CardTextFit]");
            DontDestroyOnLoad(go);
            go.AddComponent<CardTextFit>();
        }
    }

    float next;
    readonly HashSet<Text> logged = new HashSet<Text>();
    readonly Vector3[] corners = new Vector3[4];

    void LateUpdate()
    {
        if (Time.unscaledTime < next) return;
        next = Time.unscaledTime + CheckEvery;
        foreach (var t in FindObjectsByType<Text>(FindObjectsSortMode.None))
            if (t.isActiveAndEnabled && !string.IsNullOrEmpty(t.text)) Check(t);
    }

    void Check(Text t)
    {
        var canvas = t.canvas;
        if (canvas == null || canvas.renderMode == RenderMode.WorldSpace) return;
        if (Skip(t.transform)) return;
        var card = CardOf(t);
        if (card == null) return;

        Rect cardRect = ScreenRect(card.rectTransform);
        Rect drawn = DrawnRect(t);
        if (Inside(drawn, cardRect)) return;

        // 1. Keep the text's own box inside the card.
        var box = ScreenRect(t.rectTransform);
        if (!Inside(box, cardRect)) FitBox(t.rectTransform, box, cardRect);
        // 2. Wrap inside the box and shrink to fit.
        t.horizontalOverflow = HorizontalWrapMode.Wrap;
        t.verticalOverflow = VerticalWrapMode.Truncate;
        if (!t.resizeTextForBestFit)
        {
            t.resizeTextMaxSize = t.fontSize;
            t.resizeTextMinSize = Mathf.Max(9, Mathf.RoundToInt(t.fontSize * MinScale));
            t.resizeTextForBestFit = true;
        }
        if (logged.Add(t)) Debug.Log($"[CardTextFit] Text ran off its card, now fitted: {PathOf(t.transform)}  \"{Short(t.text)}\"");
    }

    /// <summary>
    /// The card a text sits on: going up to four levels from the text, either that level's own Image, or an Image
    /// beside it (a "Back" panel drawn first) that covers the text's centre. The smallest such panel wins, so a card's
    /// red edge or drop shadow behind it doesn't count as the card.
    /// </summary>
    public static Image CardOf(Text t)
    {
        var c = new Vector3[4];
        Rect box = WorldRect(t.rectTransform, c);
        Image best = null; float bestArea = float.MaxValue;
        var p = t.transform.parent;
        for (int i = 0; i < 4 && p != null; i++, p = p.parent)
        {
            Consider(p.GetComponent<Image>(), box, c, ref best, ref bestArea);
            foreach (Transform sib in p)
                if (!t.transform.IsChildOf(sib)) Consider(sib.GetComponent<Image>(), box, c, ref best, ref bestArea);
            if (best != null) return best; // nearest level that has a card
            if (p.GetComponent<Canvas>() != null) break;
        }
        return null;
    }

    static void Consider(Image img, Rect text, Vector3[] c, ref Image best, ref float bestArea)
    {
        if (img == null || !img.enabled || img.color.a < 0.3f || !img.gameObject.activeInHierarchy && Application.isPlaying) return;
        var r = WorldRect(img.rectTransform, c);
        var local = img.rectTransform.rect;
        if (local.width < 40f || local.height < 18f) return;
        if (!r.Contains(text.center)) return;
        float area = r.width * r.height;
        if (area < bestArea) { best = img; bestArea = area; }
    }

    static Rect WorldRect(RectTransform r, Vector3[] c)
    {
        r.GetWorldCorners(c);
        return Rect.MinMaxRect(Mathf.Min(c[0].x, c[2].x), Mathf.Min(c[0].y, c[2].y), Mathf.Max(c[0].x, c[2].x), Mathf.Max(c[0].y, c[2].y));
    }

    static bool Skip(Transform t)
    {
        if (t.GetComponent<ContentSizeFitter>() != null) return true;
        for (var p = t; p != null; p = p.parent)
        {
            if (p.GetComponent<CaptainSubtitles>() != null || p.GetComponent<MiniMap>() != null) return true;
        }
        return false;
    }

    /// <summary>Where the words actually land on screen, from the text's own layout.</summary>
    Rect DrawnRect(Text t)
    {
        var r = t.rectTransform;
        Rect box = ScreenRect(r);
        float scale = box.width / Mathf.Max(1f, r.rect.width);
        var settings = t.GetGenerationSettings(r.rect.size);
        float w = t.horizontalOverflow == HorizontalWrapMode.Overflow ? t.cachedTextGeneratorForLayout.GetPreferredWidth(t.text, settings) / t.pixelsPerUnit : Mathf.Min(r.rect.width, t.preferredWidth);
        float h = t.verticalOverflow == VerticalWrapMode.Overflow ? t.cachedTextGeneratorForLayout.GetPreferredHeight(t.text, settings) / t.pixelsPerUnit : Mathf.Min(r.rect.height, t.preferredHeight);
        w *= scale; h *= scale;
        var a = t.alignment;
        float x = a == TextAnchor.UpperLeft || a == TextAnchor.MiddleLeft || a == TextAnchor.LowerLeft ? box.xMin
                : a == TextAnchor.UpperRight || a == TextAnchor.MiddleRight || a == TextAnchor.LowerRight ? box.xMax - w
                : box.center.x - w * 0.5f;
        float y = a == TextAnchor.UpperLeft || a == TextAnchor.UpperCenter || a == TextAnchor.UpperRight ? box.yMax - h
                : a == TextAnchor.LowerLeft || a == TextAnchor.LowerCenter || a == TextAnchor.LowerRight ? box.yMin
                : box.center.y - h * 0.5f;
        return new Rect(x, y, w, h);
    }

    Rect ScreenRect(RectTransform r)
    {
        r.GetWorldCorners(corners); // screen-space overlay: world = screen pixels
        float x0 = Mathf.Min(corners[0].x, corners[2].x), x1 = Mathf.Max(corners[0].x, corners[2].x);
        float y0 = Mathf.Min(corners[0].y, corners[2].y), y1 = Mathf.Max(corners[0].y, corners[2].y);
        return Rect.MinMaxRect(x0, y0, x1, y1);
    }

    static bool Inside(Rect a, Rect b) =>
        a.xMin >= b.xMin - Margin && a.xMax <= b.xMax + Margin && a.yMin >= b.yMin - Margin && a.yMax <= b.yMax + Margin;

    /// <summary>Shrinks the text's box (in its parent's space) so it ends inside the card, padded a little.</summary>
    static void FitBox(RectTransform r, Rect box, Rect card)
    {
        const float pad = 8f;
        float scale = box.width / Mathf.Max(1f, r.rect.width);
        float left = Mathf.Max(0f, card.xMin + pad - box.xMin) / scale, right = Mathf.Max(0f, box.xMax - (card.xMax - pad)) / scale;
        float bottom = Mathf.Max(0f, card.yMin + pad - box.yMin) / scale, top = Mathf.Max(0f, box.yMax - (card.yMax - pad)) / scale;
        r.offsetMin += new Vector2(left, bottom);
        r.offsetMax -= new Vector2(right, top);
    }

    static string PathOf(Transform t)
    {
        string p = t.name;
        for (var q = t.parent; q != null && q.parent != null; q = q.parent) p = q.name + "/" + p;
        return p;
    }

    static string Short(string s) => s.Length > 50 ? s.Substring(0, 50).Replace('\n', ' ') + "..." : s.Replace('\n', ' ');
}
