using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Finds card text that runs out of its card. (1) Every Text sitting on an Image card in every scene and UI prefab is
/// measured with the words it has; anything wider or taller than its card is listed. (2) CardTextFit is tried on a
/// test card with far too many words, to prove it pulls them back inside.
///   Unity.exe -batchmode -projectPath . -executeMethod CardTextScan.Run   (exits by itself, 0 = the fix works)
/// </summary>
public static class CardTextScan
{
    public static void Run()
    {
        bool ok = true;
        try
        {
            var found = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Scene", new[] { "Assets/_Project/Scenes" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                foreach (var root in scene.GetRootGameObjects()) Measure(root, path, found);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/_Project/Prefabs" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var go = PrefabUtility.LoadPrefabContents(path);
                if (go.GetComponentInChildren<Text>(true) != null)
                {
                    var canvas = new GameObject("ScanCanvas", typeof(Canvas)).GetComponent<Canvas>();
                    canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                    Measure(go, path, found);
                    Object.DestroyImmediate(canvas.gameObject);
                }
                PrefabUtility.UnloadPrefabContents(go);
            }
            foreach (var f in found) Debug.Log("[CardTextScan] SPILLS " + f);
            Debug.Log($"[CardTextScan] {found.Count} card texts run out of their card as built.");
            ok = TestFixer();
        }
        catch (System.Exception ex) { Debug.LogError("[CardTextScan] " + ex); ok = false; }
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    static void Measure(GameObject root, string where, List<string> found)
    {
        foreach (var t in root.GetComponentsInChildren<Text>(true))
        {
            if (string.IsNullOrEmpty(t.text) || t.font == null) continue;
            var card = CardOf(t);
            if (card == null) continue;
            var cardRect = card.rectTransform.rect;
            var settings = t.GetGenerationSettings(t.rectTransform.rect.size);
            var gen = t.cachedTextGeneratorForLayout;
            float w = t.horizontalOverflow == HorizontalWrapMode.Overflow ? gen.GetPreferredWidth(t.text, settings) / t.pixelsPerUnit : t.rectTransform.rect.width;
            float h = t.verticalOverflow == VerticalWrapMode.Overflow ? gen.GetPreferredHeight(t.text, settings) / t.pixelsPerUnit : t.rectTransform.rect.height;
            if (t.resizeTextForBestFit) continue; // already shrinks to fit
            if (w > cardRect.width + 4f || h > cardRect.height + 4f)
                found.Add($"{where} : {PathOf(t.transform)}  text {w:0}x{h:0}  card {cardRect.width:0}x{cardRect.height:0}  \"{Short(t.text)}\"");
        }
    }

    static Image CardOf(Text t) => CardTextFit.CardOf(t);

    /// <summary>A 300x70 card with a long warning and a text box sticking out on the right: after one check the words
    /// must sit inside the card.</summary>
    static bool TestFixer()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var canvas = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var card = new GameObject("WarningCard", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        card.SetParent(canvas.transform, false);
        card.sizeDelta = new Vector2(300f, 70f);
        // Like the mutiny banner: the card's "Back" panel and the line are siblings under one empty holder.
        card.GetComponent<Image>().enabled = false;
        var back = new GameObject("Back", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        back.SetParent(card, false);
        back.anchorMin = Vector2.zero; back.anchorMax = Vector2.one; back.offsetMin = back.offsetMax = Vector2.zero;
        var text = new GameObject("Line", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        text.rectTransform.SetParent(card, false);
        text.rectTransform.anchorMin = Vector2.zero; text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = new Vector2(10f, 5f); text.rectTransform.offsetMax = new Vector2(60f, -5f); // 50 px past the right edge
        text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.fontSize = 28;
        text.horizontalOverflow = HorizontalWrapMode.Overflow;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        text.text = "WARNING: the crew grows restless. One more broken promise and they will take the ship.";

        var fit = new GameObject("Fit").AddComponent<CardTextFit>();
        var check = typeof(CardTextFit).GetMethod("Check", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Canvas.ForceUpdateCanvases();
        check.Invoke(fit, new object[] { text });
        Canvas.ForceUpdateCanvases();

        // Words drawn with best fit: the generator's real lines must fit the (now inside) box.
        var box = text.rectTransform.rect;
        var gen = new TextGenerator();
        var s = text.GetGenerationSettings(box.size);
        gen.Populate(text.text, s);
        int shown = gen.characterCountVisible;
        bool boxInside = text.rectTransform.offsetMax.x <= 0.5f;
        bool allShown = shown >= text.text.Replace(" ", "").Length - 2 || shown >= text.text.Length - 2;
        Debug.Log($"[CardTextScan] Fixer test: box inside card {boxInside}, wrap {text.horizontalOverflow}, best fit {text.resizeTextForBestFit} " +
                  $"{text.resizeTextMinSize}-{text.resizeTextMaxSize}, size used {gen.fontSizeUsedForBestFit}, characters shown {shown}/{text.text.Length}");
        return boxInside && text.horizontalOverflow == HorizontalWrapMode.Wrap && text.resizeTextForBestFit && allShown;
    }

    static string PathOf(Transform t)
    {
        string p = t.name;
        for (var q = t.parent; q != null; q = q.parent) p = q.name + "/" + p;
        return p;
    }

    static string Short(string s) => (s.Length > 40 ? s.Substring(0, 40) + "..." : s).Replace('\n', ' ');
}
