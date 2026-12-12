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

    /// <summary>
    /// Objects that sink into each other on the upper decks (OverlapScan only finds shared faces). Every drawn piece
    /// under UpperDecks / RecordsDeck / the opened floors gets a ship-local box from its mesh; two pieces whose boxes
    /// cut more than 3 cm into each other on every axis are logged (furniture into walls, furniture into furniture).
    ///   Unity.exe -batchmode -projectPath . -executeMethod UpperDecksScan.CheckClutter   (exits by itself)
    /// </summary>
    public static void CheckClutter()
    {
        int found = -1;
        try
        {
            EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
            Apply();
            var ship = Object.FindAnyObjectByType<PartMood>().transform;
            var pieces = new System.Collections.Generic.List<(Renderer r, Bounds b, string path)>();
            foreach (var root in new[] { "UpperDecks", "RecordsDeck", "UpperDecksOpen" })
            {
                var t = ship.Find(root);
                if (t == null) continue;
                foreach (var r in t.GetComponentsInChildren<MeshRenderer>())
                {
                    if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null) continue;
                    var mb = mf.sharedMesh.bounds;
                    var m = ship.worldToLocalMatrix * r.transform.localToWorldMatrix;
                    var b = new Bounds(m.MultiplyPoint3x4(mb.min), Vector3.zero);
                    for (int k = 0; k < 8; k++)
                        b.Encapsulate(m.MultiplyPoint3x4(new Vector3((k & 1) != 0 ? mb.max.x : mb.min.x, (k & 2) != 0 ? mb.max.y : mb.min.y, (k & 4) != 0 ? mb.max.z : mb.min.z)));
                    pieces.Add((r, b, Path(r.transform, ship)));
                }
            }
            found = 0;
            const float Cut = 0.03f;
            for (int i = 0; i < pieces.Count; i++)
                for (int j = i + 1; j < pieces.Count; j++)
                {
                    var a = pieces[i]; var c = pieces[j];
                    if (a.r.transform.IsChildOf(c.r.transform) || c.r.transform.IsChildOf(a.r.transform)) continue;
                    if (a.r.transform.parent == c.r.transform.parent && a.r.transform.parent != null
                        && a.r.transform.parent.GetComponent<Renderer>() == null && SameKit(a.r.transform, c.r.transform)) continue;
                    float dx = Mathf.Min(a.b.max.x, c.b.max.x) - Mathf.Max(a.b.min.x, c.b.min.x);
                    float dy = Mathf.Min(a.b.max.y, c.b.max.y) - Mathf.Max(a.b.min.y, c.b.min.y);
                    float dz = Mathf.Min(a.b.max.z, c.b.max.z) - Mathf.Max(a.b.min.z, c.b.min.z);
                    if (dx <= Cut || dy <= Cut || dz <= Cut) continue;
                    found++;
                    Debug.Log($"[Clutter] {a.path}  INTO  {c.path}  by {Mathf.Min(dx, Mathf.Min(dy, dz)):0.00} m  at x {(a.b.center.x):0.0} y {(a.b.center.y):0.0} z {(a.b.center.z):0.0}  overlap {dx:0.00} {dy:0.00} {dz:0.00}  A {a.b.min:F2}-{a.b.max:F2}  B {c.b.min:F2}-{c.b.max:F2}");
                }
            Debug.Log($"[Clutter] {found} overlapping pairs on the upper decks.");
        }
        catch (System.Exception ex) { Debug.LogError("[Clutter] " + ex); }
        if (Application.isBatchMode) EditorApplication.Exit(found >= 0 ? 0 : 1);
    }

    // Pieces of one kit model (a bed's frame and mattress) share a parent named after the model.
    static bool SameKit(Transform a, Transform b) => a.parent != null && a.parent == b.parent && a.parent.name.Contains("_");

    static string Path(Transform t, Transform stop)
    {
        string p = t.name;
        for (var q = t.parent; q != null && q != stop; q = q.parent) p = q.name + "/" + p;
        return p;
    }

    /// <summary>Photos inside every passenger-deck cabin and along the corridor, floors open as in the game, saved to
    /// QA_Captures/(date)_passenger_deck.  Unity.exe -batchmode -projectPath . -executeMethod UpperDecksScan.PhotoDeck</summary>
    public static void PhotoDeck()
    {
        bool ok = true;
        try
        {
            EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
            Apply();
            var ship = Object.FindAnyObjectByType<PartMood>().transform;
            string dir = System.IO.Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_passenger_deck");
            System.IO.Directory.CreateDirectory(dir);
            var cam = new GameObject("PhotoCam").AddComponent<Camera>();
            cam.fieldOfView = 75f; cam.nearClipPlane = 0.05f;
            var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt;
            var light = new GameObject("PhotoLight").AddComponent<Light>();
            light.type = LightType.Point; light.range = 9f; light.intensity = 2.2f;
            float y = 3.7f + 1.55f;
            void Shot(string name, Vector3 from, Vector3 at)
            {
                cam.transform.position = ship.TransformPoint(from);
                cam.transform.LookAt(ship.TransformPoint(at));
                light.transform.position = cam.transform.position;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                RenderTexture.active = null;
                Object.DestroyImmediate(tex);
            }
            for (float z = 8f; z <= 64f; z += 8f)
                foreach (float side in new[] { -1f, 1f })
                {
                    string s = side < 0 ? "port" : "stbd";
                    // From the cabin door looking out to the window, and back toward the door.
                    Shot($"cabin_{z:00}_{s}_in", new Vector3(side * 1.6f, y, z + 3.6f), new Vector3(side * 6f, y - 0.9f, z + 1.6f));
                    Shot($"cabin_{z:00}_{s}_back", new Vector3(side * 5.6f, y, z + 0.6f), new Vector3(side * 1.6f, y - 0.8f, z + 4.5f));
                }
            // As the game camera sees it: from above and behind, the floors over floor 2 faded away.
            foreach (Transform bay in ship.Find("UpperDecks"))
                foreach (Transform g in bay)
                    if (g.name != "Cabins") g.gameObject.SetActive(false);
            var extra = ship.Find("UpperDecksOpen");
            for (float z = 8f; z <= 64f; z += 8f)
                foreach (float side in new[] { -1f, 1f })
                    Shot($"above_{z:00}_{(side < 0 ? "port" : "stbd")}", new Vector3(side * 2.2f, 3.7f + 6.5f, z - 3.5f), new Vector3(side * 3.6f, 3.7f, z + 2.5f));
            Shot("corridor_aft", new Vector3(0f, y, 62f), new Vector3(0f, y - 0.4f, 8f));
            Shot("corridor_fwd", new Vector3(0f, y, 10f), new Vector3(0f, y - 0.4f, 64f));
            Debug.Log("[PhotoDeck] Saved to " + dir);
        }
        catch (System.Exception ex) { Debug.LogError("[PhotoDeck] " + ex); ok = false; }
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }
}
