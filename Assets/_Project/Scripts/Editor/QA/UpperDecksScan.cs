using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// OverlapScan on the ship as it plays: UpperDecksOpen opens the upper floors and tidies their overlapping faces at
/// runtime, so this applies it to the freshly opened Ship scene before scanning (nothing is saved). QA toolkit:
///   Unity.exe -batchmode -projectPath . -executeMethod UpperDecksScan.RunBatch   (exits by itself)
/// </summary>
public static class UpperDecksScan
{
    public static void RunBatch()
    {
        OverlapScan.AfterOpen = Apply;
        try { OverlapScan.RunBatch(); }
        finally { OverlapScan.AfterOpen = null; }
    }

    /// <summary>The main menu's ship as it shows in game (ShipTidy runs on it at load).
    ///   Unity.exe -batchmode -projectPath . -executeMethod UpperDecksScan.RunMenuBatch</summary>
    public static void RunMenuBatch()
    {
        OverlapScan.ScenePath = "Assets/_Project/Scenes/MainMenu.unity";
        OverlapScan.AfterOpen = () =>
        {
            var mood = Object.FindAnyObjectByType<PartMood>();
            if (mood != null) UpperDecksOpen.Tidy(mood.transform);
            foreach (var tm in Object.FindObjectsByType<TextMesh>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                Object.DestroyImmediate(tm.gameObject);
        };
        try { OverlapScan.RunBatch(); }
        finally { OverlapScan.AfterOpen = null; OverlapScan.ScenePath = null; }
    }

    [MenuItem("Port/QA/Scan For Overlapping Surfaces (with upper decks open)")]
    public static void Run()
    {
        OverlapScan.AfterOpen = Apply;
        try { OverlapScan.Run(); }
        finally { OverlapScan.AfterOpen = null; }
    }


    /// <summary>
    /// Walks the new route with physics queries, in edit mode: from the office landing through the new door, down the
    /// floor 2 corridor, up both stairs, onto the top deck. At every step there must be floor underfoot and room for
    /// the player's capsule (r 0.32, 1.8 m), and nothing in the way from the step before. Logs each failure.
    ///   Unity.exe -batchmode -projectPath . -executeMethod UpperDecksScan.CheckRoute   (exits by itself)
    /// </summary>
    public static void CheckRoute()
    {
        int fails = 0;
        try
        {
            EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
            Apply();
            Physics.SyncTransforms();
            var ship = Object.FindAnyObjectByType<PartMood>().transform;
            const float F2 = UpperDecksOpen.Floor2, F3 = UpperDecksOpen.Floor3, T = UpperDecksOpen.Top;
            var route = new System.Collections.Generic.List<Vector3>
            {
                new Vector3(1.85f, F2, 52.7f), new Vector3(0.3f, F2, 52.7f), new Vector3(0f, F2, 50f), new Vector3(0f, F2, 40f),
                new Vector3(0f, F2, 30f), new Vector3(0f, F2, 20f), new Vector3(0f, F2, 11.6f), new Vector3(-1.6f, F2, 11.6f),
                new Vector3(-3.5f, F2, 10.9f), new Vector3(-5.9f, F2, 10.5f), new Vector3(-6.0f, F2, 9.1f),
            };
            for (int i = 1; i <= 9; i++) route.Add(Vector3.Lerp(new Vector3(-6.1f, F2, 9.1f), new Vector3(-1.9f, F3, 9.1f), i / 10f));
            route.AddRange(new[]
            {
                new Vector3(-1.5f, F3, 9.1f), new Vector3(-1.5f, F3, 10.8f), new Vector3(-1.5f, F3, 11.6f), new Vector3(0f, F3, 11.6f),
                new Vector3(1.6f, F3, 11.6f), new Vector3(3.5f, F3, 10.9f), new Vector3(5.9f, F3, 10.5f), new Vector3(6.0f, F3, 9.1f),
            });
            for (int i = 1; i <= 9; i++) route.Add(Vector3.Lerp(new Vector3(6.1f, F3, 9.1f), new Vector3(1.9f, T, 9.1f), i / 10f));
            route.AddRange(new[] { new Vector3(1.5f, T, 9.1f), new Vector3(1.5f, T, 10.8f), new Vector3(4.1f, T, 10.8f), new Vector3(4.1f, T, 30f), new Vector3(4.1f, T, 48f), new Vector3(-4.1f, T, 48f), new Vector3(-3.7f, T, 51.8f) });
            // Floor 3 corridor to the Captain's cabin, and the broom closet. (A NaN starts a new leg.)
            route.AddRange(new[] { Leg, new Vector3(0f, F3, 13f), new Vector3(0f, F3, 30f), new Vector3(0f, F3, 59.6f), new Vector3(-1.6f, F3, 59.6f), new Vector3(-2.6f, F3, 58.6f) });
            route.AddRange(new[] { Leg, new Vector3(0f, F2, 51.6f), new Vector3(-1.6f, F2, 51.6f), new Vector3(-1.9f, F2, 50f) });

            const float r = 0.32f, h = 1.8f;
            int mask = ~0;
            Vector3? prev = null;
            foreach (var local in route)
            {
                if (float.IsNaN(local.x)) { prev = null; continue; }
                var foot = ship.TransformPoint(local);
                // Ground: within 0.6 m below or 0.45 m above the nominal height (stairs).
                if (!Physics.Raycast(foot + Vector3.up * 0.6f, Vector3.down, out var hit, 1.4f, mask, QueryTriggerInteraction.Ignore))
                { fails++; Debug.LogError($"[UpperDecksScan] No floor under {local}"); prev = null; continue; }
                var standing = hit.point;
                var bottom = standing + Vector3.up * (r + 0.32f); // the step offset: low things don't count
                var top = standing + Vector3.up * (h - r);
                var blockers = Physics.OverlapCapsule(bottom, top, r - 0.02f, mask, QueryTriggerInteraction.Ignore);
                if (blockers.Length > 0)
                { fails++; Debug.LogError($"[UpperDecksScan] No room at {local}: {Names(blockers)}"); }
                if (prev.HasValue)
                {
                    var from = prev.Value;
                    var d = standing - from;
                    var flat = new Vector3(d.x, 0f, d.z);
                    // Up a slope the capsule rises with it: cast from the higher of the two heights.
                    float lift = Mathf.Max(0f, d.y) + 0.32f;
                    if (flat.magnitude > 0.05f && Physics.CapsuleCast(from + Vector3.up * (r + lift), from + Vector3.up * (h - r + lift),
                            r - 0.03f, flat.normalized, out var block, flat.magnitude, mask, QueryTriggerInteraction.Ignore))
                    { fails++; Debug.LogError($"[UpperDecksScan] Blocked from {ship.InverseTransformPoint(from)} to {local} by {block.collider.name}"); }
                }
                prev = standing;
            }
            Debug.Log($"[UpperDecksScan] Route checked: {route.Count} steps, {fails} problems.");
        }
        catch (System.Exception ex) { Debug.LogError("[UpperDecksScan] " + ex); fails++; }
        if (Application.isBatchMode) EditorApplication.Exit(fails == 0 ? 0 : 1);
    }

    static readonly Vector3 Leg = new Vector3(float.NaN, 0f, 0f);

    static string Names(Collider[] cs)
    {
        var s = new System.Text.StringBuilder();
        foreach (var c in cs) s.Append(c.transform.parent != null ? c.transform.parent.name + "/" : "").Append(c.name).Append(' ');
        return s.ToString();
    }

    static void Apply()
    {
        var mood = Object.FindAnyObjectByType<PartMood>();
        if (mood == null) { Debug.LogWarning("[UpperDecksScan] No ship in the scene."); return; }
        var go = new GameObject("UpperDecksScan");
        var open = go.AddComponent<UpperDecksOpen>();
        open.Build(mood.transform);
        // Sign lettering is a TextMesh (a renderer with no MeshFilter), which OverlapScan can't read. The plates stay.
        foreach (var text in mood.GetComponentsInChildren<TextMesh>(true)) Object.DestroyImmediate(text.gameObject);
        Debug.Log("[UpperDecksScan] Upper decks opened for the scan.");
    }
}
