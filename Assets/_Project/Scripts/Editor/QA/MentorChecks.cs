using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Checks for the mentor's playtest notes, run in batch (each exits by itself). Pictures go to QA_Captures.
///   -executeMethod MentorChecks.IntroFrames   the opening camera every second, plus any second it sits in geometry
/// </summary>
public static class MentorChecks
{
    static string Dir(string what)
    {
        var dir = Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + "_" + what);
        Directory.CreateDirectory(dir);
        return dir;
    }

    static void Done(bool ok) { if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1); }

    public static void IntroFrames()
    {
        bool ok = true;
        try
        {
            EditorSceneManager.OpenScene("Assets/_Project/Scenes/MainMenu.unity", OpenSceneMode.Single);
            var path = Object.FindAnyObjectByType<CinematicPath>();
            var director = Object.FindAnyObjectByType<OpeningDirector>();
            var cam = director.cam;
            Debug.Log($"[IntroFrames] IntroCameraClear moved {IntroCameraClear.Apply(path)} keys.");
            string dir = Dir("intro");
            var rt = new RenderTexture(960, 540, 24);
            cam.targetTexture = rt;
            var log = new List<string>();
            for (float t = 0f; t <= path.Duration + 0.01f; t += 0.05f)
            {
                path.Evaluate(t, out var pos, out var rot, out var fov);
                cam.transform.SetPositionAndRotation(pos, rot);
                cam.fieldOfView = fov;
                string inside = Inside(pos, 0.19f);
                if (inside != null) log.Add($"t {t:0.0}  cam {pos:F2}  near {cam.nearClipPlane}  in/at: {inside}");
                if (Mathf.Abs(t - Mathf.Round(t)) < 0.001f)
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply();
                    File.WriteAllBytes(Path.Combine(dir, $"t{t:00}.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                    RenderTexture.active = null;
                }
            }
            cam.targetTexture = null;
            foreach (var l in log) Debug.Log("[IntroFrames] " + l);
            Debug.Log($"[IntroFrames] {log.Count} moments where the camera touches geometry. Frames: {dir}");
        }
        catch (System.Exception ex) { Debug.LogError("[IntroFrames] " + ex); ok = false; }
        Done(ok);
    }

    /// <summary>Every light in Ship (with the upper decks open): where, type, range, intensity, shadows, mode and the
    /// scripts on it or its parents that could switch or flicker it.</summary>
    public static void Lights()
    {
        bool ok = true;
        try
        {
            EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
            var ship = Object.FindAnyObjectByType<PartMood>().transform;
            var lights = Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var l in lights.OrderBy(l => ship.InverseTransformPoint(l.transform.position).z))
            {
                var p = ship.InverseTransformPoint(l.transform.position);
                var scripts = l.GetComponentsInParent<MonoBehaviour>(true).Where(m => m != null).Select(m => m.GetType().Name).Distinct();
                Debug.Log($"[Lights] {l.type,-5} z {p.z,6:0.0} x {p.x,5:0.0} y {p.y,4:0.0}  range {l.range,4:0.0}  int {l.intensity,4:0.0}  shadows {l.shadows}  {l.lightmapBakeType}  " +
                          $"{(l.gameObject.activeInHierarchy && l.enabled ? "on" : "OFF")}  {NameOf(l.transform)}  [{string.Join(",", scripts)}]");
            }
            Debug.Log($"[Lights] {lights.Length} lights.");
        }
        catch (System.Exception ex) { Debug.LogError("[Lights] " + ex); ok = false; }
        Done(ok);
    }

    static Transform OpenShip()
    {
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        var mood = Object.FindAnyObjectByType<PartMood>();
        new GameObject("UpperDecksCheck").AddComponent<UpperDecksOpen>().Build(mood.transform);
        Debug.Log($"[Check] PropScale resized {PropScale.Apply(mood.transform)}, LightTidy switched off {LightTidy.Apply()}, NavFurniture marked {NavFurniture.Apply()}.");
        return mood.transform;
    }

    /// <summary>Props with air under them: for every drawn piece (not walls, ceilings, hulls or things meant to hang on
    /// a wall or from the ceiling), the highest surface under its bottom centre; a gap over 4 cm is listed. Then
    /// the heights of furniture kinds next to the player's, to spot pieces out of scale.</summary>
    /// <summary>Everything within 2.6 m of each table that has things on it (sizes), to find props out of scale.</summary>
    public static void Tables()
    {
        bool ok = true;
        try
        {
            var ship = OpenShip();
            var all = ship.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
            var models = all.Where(r => r.transform.parent != null).GroupBy(r => ModelRoot(r.transform, ship))
                .Select(g => (root: g.Key, b: g.Skip(1).Aggregate(LocalBox(ship, g.First()), (acc, r) => { acc.Encapsulate(LocalBox(ship, r)); return acc; })))
                .ToList();
            // The galley, piece by piece (mentor screenshot: the big table, its food, the barrel and crates).
            foreach (var r in all)
            {
                var b = LocalBox(ship, r);
                if (b.center.z < 27f || b.center.z > 41f || b.center.x < 0.5f || b.min.y > 2.5f || b.size.x > 3.5f && b.size.z > 3.5f) continue;
                Debug.Log($"[Galley] {b.size.x:0.00} x {b.size.y:0.00} x {b.size.z:0.00}  at x {b.center.x:0.00} y {b.min.y:0.00} z {b.center.z:0.00}  {NameOf(r.transform)}");
            }
            foreach (var t in models.Where(m => m.root.name.ToLowerInvariant().Contains("table")))
            {
                Debug.Log($"[Tables] TABLE {NameOf(t.root)}  {t.b.size.x:0.00} x {t.b.size.y:0.00} x {t.b.size.z:0.00} at x {t.b.center.x:0.0} y {t.b.min.y:0.0} z {t.b.center.z:0.0}  scale {t.root.lossyScale.x:0.00}");
                foreach (var m in models)
                {
                    if (m.root == t.root) continue;
                    var d = new Vector2(m.b.center.x - t.b.center.x, m.b.center.z - t.b.center.z).magnitude;
                    if (d > 2.6f || Mathf.Abs(m.b.min.y - t.b.min.y) > 1.6f) continue;
                    Debug.Log($"[Tables]    {m.root.name,-34} {m.b.size.x:0.00} x {m.b.size.y:0.00} x {m.b.size.z:0.00}  bottom y {m.b.min.y:0.00}  scale {m.root.lossyScale.x:0.00}  {NameOf(m.root)}");
                }
            }
        }
        catch (System.Exception ex) { Debug.LogError("[Tables] " + ex); ok = false; }
        Done(ok);
    }

    public static void Props()
    {
        bool ok = true;
        try
        {
            var ship = OpenShip();
            var all = ship.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy).ToArray();
            var boxes = all.Select(r => (r, b: LocalBox(ship, r))).ToArray();
            int floating = 0;
            string[] hung = { "picture", "frame", "sign", "window", "clock", "porthole", "light", "bulb", "lamp_wall", "wallLamp", "ceiling", "beam",
                              "rail", "rope", "wire", "flag", "pipe", "vent", "cowl", "davit", "mast", "funnel", "stack", "roof", "shingle", "gable",
                              "eave", "fascia", "wall", "hull", "trim", "plate", "plaque", "shelf_wall", "hook", "bell", "chain", "glow", "smoke", "steam",
                              "letter", "text", "label", "arrow", "ring", "spot", "marker", "highlight", "outline", "water", "sea", "foam", "wake", "sky",
                              "lantern", "sail", "yard", "boom", "lifebuoy", "buoy", "door", "jamb", "lintel", "header", "cap", "stringer", "handrail",
                              "banister", "post", "tread", "riser", "deck", "floor", "slab", "lid", "awning", "canopy", "board", "panel", "cornice",
                              "skirting", "wainscot", "shelf", "rack", "cabinet_wall", "mirror", "chart", "map", "poster", "note", "telegraph", "tube", "pole" };
            foreach (var (r, b) in boxes)
            {
                string n = NameOf(r.transform).ToLowerInvariant();
                if (hung.Any(h => n.EndsWith(h) || r.name.ToLowerInvariant().Contains(h))) continue;
                if (b.size.y < 0.02f || b.size.x > 4f || b.size.z > 4f) continue;
                if (b.min.y < 0.03f) continue; // standing on the main deck
                // Highest top under the piece's centre (another piece, a floor), not counting its own model.
                var c = new Vector2(b.center.x, b.center.z);
                float support = float.NegativeInfinity;
                foreach (var (o, ob) in boxes)
                {
                    if (o == r || o.transform.IsChildOf(r.transform.parent ?? r.transform) && o.transform.parent == r.transform.parent && SameModel(o.transform, r.transform)) continue;
                    if (c.x < ob.min.x - 0.02f || c.x > ob.max.x + 0.02f || c.y < ob.min.z - 0.02f || c.y > ob.max.z + 0.02f) continue;
                    if (ob.max.y > b.min.y + 0.05f) { if (ob.min.y < b.min.y + 0.05f) support = Mathf.Max(support, b.min.y); continue; } // it sits in it
                    support = Mathf.Max(support, ob.max.y);
                }
                float gap = b.min.y - support;
                if (gap > 0.04f && gap < 3f)
                {
                    floating++;
                    Debug.Log($"[Props] FLOATS {gap:0.00} m  {NameOf(r.transform)}  at x {b.center.x:0.0} y {b.min.y:0.00} z {b.center.z:0.0}");
                }
            }
            Debug.Log($"[Props] {floating} pieces float.");

            // Sizes. The player: Spawn's crew character, or a 1.8 m stand-in.
            var crew = Object.FindObjectsByType<SkinnedMeshRenderer>(FindObjectsSortMode.None);
            float player = crew.Length > 0 ? crew.Max(s => s.bounds.size.y) : 1.8f;
            Debug.Log($"[Props] Tallest character {player:0.00} m.");
            foreach (var g in boxes.Where(x => x.r.transform.parent != null)
                         .GroupBy(x => ModelRoot(x.r.transform, ship))
                         .Select(g => (root: g.Key, b: g.Aggregate(g.First().b, (acc, x) => { acc.Encapsulate(x.b); return acc; })))
                         .GroupBy(x => Kind(x.root.name)).OrderBy(g => g.Key))
            {
                if (g.Key == null) continue;
                var hs = g.Select(x => x.b.size.y).OrderBy(h => h).ToArray();
                foreach (var x in g.GroupBy(x => x.root.name).Select(q => q.First()))
                    Debug.Log($"[Props] EACH {g.Key,-10} {x.b.size.x:0.00} x {x.b.size.y:0.00} x {x.b.size.z:0.00}  scale {x.root.lossyScale.x:0.00}  {NameOf(x.root)}");
                Debug.Log($"[Props] SIZE {g.Key,-14} n {hs.Length,3}  height {hs.First():0.00}-{hs.Last():0.00} m  ({hs.First() / player * 100f:0}-{hs.Last() / player * 100f:0} % of the player)  e.g. {NameOf(g.First().root)}");
            }
        }
        catch (System.Exception ex) { Debug.LogError("[Props] " + ex); ok = false; }
        Done(ok);
    }

    /// <summary>Photos of named ship-local spots (from, at) with the upper decks open, plus what floor pieces
    /// Bay_16/Cabins_2 has.</summary>
    public static void Spots()
    {
        bool ok = true;
        try
        {
            var ship = OpenShip();
            var c2 = ship.Find("UpperDecks/Bay_16/Cabins_2");
            foreach (Transform t in c2)
            {
                var r = t.GetComponent<Renderer>();
                if (t.name.Contains("Floor") || t.name.Contains("Slab"))
                    Debug.Log($"[Spots] {t.name} renderer {(r != null ? r.enabled + " " + r.shadowCastingMode + " " + LocalBox(ship, r).min.ToString("F2") + "-" + LocalBox(ship, r).max.ToString("F2") : "none")} active {t.gameObject.activeInHierarchy}");
            }
            string dir = Dir("spots");
            var cam = new GameObject("PhotoCam").AddComponent<Camera>();
            cam.fieldOfView = 60f; cam.nearClipPlane = 0.05f;
            var rt = new RenderTexture(960, 540, 24); cam.targetTexture = rt;
            var light = new GameObject("PhotoLight").AddComponent<Light>();
            light.type = LightType.Point; light.range = 10f; light.intensity = 2f;
            void Shot(string name, Vector3 from, Vector3 at)
            {
                cam.transform.position = ship.TransformPoint(from);
                cam.transform.LookAt(ship.TransformPoint(at));
                light.transform.position = cam.transform.position;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(960, 540, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 960, 540), 0, 0); tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                RenderTexture.active = null; Object.DestroyImmediate(tex);
            }
            // A 1.8 m stand-in for the player beside the galley table, to judge scale against.
            var man = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            man.name = "ScaleRef_1.8m";
            man.transform.SetParent(ship, false);
            man.transform.localPosition = new Vector3(2.2f, 0.9f, 33.6f);
            man.transform.localScale = new Vector3(0.45f, 0.9f, 0.45f);
            foreach (var spot in SpotList)
                Shot(spot.name, spot.from, spot.at);
            Object.DestroyImmediate(man);
            Debug.Log("[Spots] Saved to " + dir);
        }
        catch (System.Exception ex) { Debug.LogError("[Spots] " + ex); ok = false; }
        Done(ok);
    }

    public static (string name, Vector3 from, Vector3 at)[] SpotList =
    {
        ("deckchair", new Vector3(-1.2f, 9.6f + 1.4f, 12.6f), new Vector3(-3.2f, 9.6f + 0.3f, 11.7f)),
        ("boiler_barrel", new Vector3(-1.5f, 1.7f, 4.5f), new Vector3(-4.6f, 0.6f, 1.8f)),
        ("galley", new Vector3(0.8f, 1.7f, 33f), new Vector3(-4.9f, 0.8f, 38.4f)),
        ("galley_table", new Vector3(0.6f, 2.6f, 29.8f), new Vector3(3.6f, 0.6f, 35.6f)),
        ("quarters", new Vector3(0.3f, 1.8f, 43f), new Vector3(-4.4f, 0.4f, 47f)),
        ("cabin_f2", new Vector3(1.6f, 3.7f + 1.6f, 20.6f), new Vector3(5.4f, 3.7f, 18.0f)),
        ("saloon", new Vector3(0.8f, 1.7f, 19f), new Vector3(-4.6f, 0.8f, 23.2f)),
    };

    static bool SameModel(Transform a, Transform b) => a.parent == b.parent && a.parent != null && a.parent.GetComponent<Renderer>() == null && Kind(a.parent.name) != null;

    static readonly string[] Kinds = { "chair", "stool", "table", "bed", "couch", "armchair", "cabinet", "shelf", "barrel", "crate", "chest", "lamp_standing", "door", "fridge", "stove", "bench", "desk", "wheel", "keypad" };
    static string Kind(string name)
    {
        string n = name.ToLowerInvariant();
        foreach (var k in Kinds) if (n.Contains(k)) return k;
        return null;
    }

    static Transform ModelRoot(Transform t, Transform ship)
    {
        Transform best = t;
        for (var q = t; q != null && q != ship; q = q.parent) if (Kind(q.name) != null) best = q;
        return best;
    }

    static Bounds LocalBox(Transform ship, Renderer r)
    {
        var w = r.bounds;
        var b = new Bounds(ship.InverseTransformPoint(w.min), Vector3.zero);
        for (int k = 1; k < 8; k++)
            b.Encapsulate(ship.InverseTransformPoint(new Vector3((k & 1) != 0 ? w.max.x : w.min.x, (k & 2) != 0 ? w.max.y : w.min.y, (k & 4) != 0 ? w.max.z : w.min.z)));
        return b;
    }

    static string NameOf(Transform t)
    {
        string p = t.name;
        for (var q = t.parent; q != null; q = q.parent) p = q.name + "/" + p;
        return p;
    }

    /// <summary>Drawn meshes the camera's near plane cuts: their box holds a sphere of the near distance around the
    /// camera, and a ray test finds a real face that close. Names of up to three, or null.</summary>
    public static string Inside(Vector3 pos, float near)
    {
        float r = Mathf.Max(near, 0.05f) * 1.6f;
        var names = new List<string>();
        foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            if (!mr.enabled || !mr.gameObject.activeInHierarchy) continue;
            var b = mr.bounds; b.Expand(r * 2f);
            if (!b.Contains(pos)) continue;
            var mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            if (NearFace(mf, pos, r)) names.Add(mr.name);
            if (names.Count >= 3) break;
        }
        return names.Count == 0 ? null : string.Join(", ", names);
    }

    static bool NearFace(MeshFilter mf, Vector3 world, float r)
    {
        var m = mf.sharedMesh;
        var tr = mf.transform;
        var p = tr.InverseTransformPoint(world);
        var v = m.vertices; var tris = m.triangles;
        var s = tr.lossyScale; float rl = r / Mathf.Max(0.0001f, Mathf.Min(Mathf.Abs(s.x), Mathf.Min(Mathf.Abs(s.y), Mathf.Abs(s.z))));
        for (int i = 0; i < tris.Length; i += 3)
        {
            var c = Closest(p, v[tris[i]], v[tris[i + 1]], v[tris[i + 2]]);
            if ((tr.TransformPoint(c) - world).sqrMagnitude < r * r) return true;
        }
        return false;
    }

    // Closest point on a triangle (Ericson, Real-Time Collision Detection 5.1.5).
    static Vector3 Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector3 ab = b - a, ac = c - a, ap = p - a;
        float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
        if (d1 <= 0f && d2 <= 0f) return a;
        Vector3 bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
        if (d3 >= 0f && d4 <= d3) return b;
        float vc = d1 * d4 - d3 * d2;
        if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
        Vector3 cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
        if (d6 >= 0f && d5 <= d6) return c;
        float vb = d5 * d2 - d1 * d6;
        if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
        float va = d3 * d6 - d5 * d4;
        if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / ((d4 - d3) + (d5 - d6)));
        float den = 1f / (va + vb + vc);
        return a + ab * (vb * den) + ac * (vc * den);
    }
}
