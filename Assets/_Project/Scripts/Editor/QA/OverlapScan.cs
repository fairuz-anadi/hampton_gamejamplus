using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Finds surfaces that lie on top of each other in the Ship scene: two different objects with faces on the same plane
/// (or within a few millimetres of it), facing the same way, over the same area. The GPU can't tell which is in front,
/// so they flicker and stripe as the camera moves ("z-fighting"): a floor on a floor, a rug on the deck, a wall inside
/// a wall. QA toolkit. Runs in edit mode, no Play:
///   Unity.exe -batchmode -projectPath . -executeMethod OverlapScan.RunBatch   (exits by itself)
/// Every face of every visible mesh (bigger than 1 cm²) goes on a 4 cm grid in its own plane; a grid cell claimed by two
/// objects on the same or a neighbouring plane (3 mm apart at most per step) is an overlap. Overlaps are grouped by kind
/// (the same two parts in every bay count once), checked for whether anything can see them, and the visible ones are
/// rendered to prove it: if the GPU shows one part in some pixels and the other in the rest, they really fight.
/// Writes QA_Captures/&lt;date&gt;_overlaps/: report.txt, overlaps.csv (every pair) and one photo sheet per kind tested.
/// </summary>
public static class OverlapScan
{
    const float Cell = 0.04f, Step = 0.003f, MinTriArea = 0.0001f, MinPairArea = 0.02f;
    const int Neighbours = 3;           // plane steps checked above each face: gaps up to ~9-12 mm
    const int ProbeLayer = 31, IsolateLayer = 30; // spare layers: visibility rays, photos of just the two parts

    class Surf { public int renderer; public float d; }
    class Pair
    {
        public int a, b;
        public int cells;
        public double gapSum;
        public Vector3 sum, normal;
        public readonly List<Vector3> samples = new List<Vector3>();
        public int open = -1; // samples with a clear view out along the face (-1: not tested)
        public float Area => cells * Cell * Cell;
        public float Gap => (float)(gapSum / Mathf.Max(1, cells));
        public Vector3 Centre => sum / Mathf.Max(1, cells);
    }

    /// <summary>Runs once the Ship scene is open, before the scan (UpperDecksScan applies UpperDecksOpen here).</summary>
    public static System.Action AfterOpen;
    /// <summary>The scene to scan; the Ship when null. From batch mode: -scanScene Assets/_Project/Scenes/MainMenu.unity</summary>
    public static string ScenePath;

    static int bigFaces;
    static readonly Dictionary<Vector3Int, int> normalIds = new Dictionary<Vector3Int, int>();
    static readonly List<Vector3> normals = new List<Vector3>();

    public static void RunBatch()
    {
        bool ok = true;
        var args = System.Environment.GetCommandLineArgs();
        int at = System.Array.IndexOf(args, "-scanScene");
        if (at >= 0 && at + 1 < args.Length) ScenePath = args[at + 1];
        try { Run(); }
        catch (System.Exception ex) { Debug.LogError("[OverlapScan] " + ex); ok = false; }
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    [MenuItem("Port/QA/Scan For Overlapping Surfaces")]
    public static void Run()
    {
        string scenePath = string.IsNullOrEmpty(ScenePath) ? OpeningSceneBuilder.ShipScenePath : ScenePath;
        string outDir = System.IO.Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_overlaps_"
            + System.IO.Path.GetFileNameWithoutExtension(scenePath));
        System.IO.Directory.CreateDirectory(outDir);
        EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        AfterOpen?.Invoke(); // e.g. UpperDecksScan: what the game changes at runtime, scanned as it plays

        // The ship only: the sea, the sky and the far islands have faces tens of metres across and nothing to fight with.
        var shipRoot = Object.FindAnyObjectByType<PartMood>()?.transform;
        bool OnShip(Renderer r)
        {
            if (shipRoot == null) return true;
            var b = r.bounds;
            if (Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) > 100f) return false;
            var l = shipRoot.InverseTransformPoint(b.center);
            return Mathf.Abs(l.x) < 9f && l.y > -4f && l.y < 17f && l.z > -6f && l.z < 86f;
        }
        var all = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
            .Where(r => r.enabled && r.gameObject.activeInHierarchy && r.GetComponent<MeshFilter>()?.sharedMesh != null).ToList();
        var renderers = all.Where(OnShip).ToList();
        normalIds.Clear(); normals.Clear(); bigFaces = 0;

        // cell key -> (renderer, plane offset) of the first face to claim it
        var cells = new Dictionary<(int n, int d, int x, int y), Surf>();
        var pairs = new Dictionary<(int, int), Pair>();
        int tris = 0, skipped = 0;
        var cellBuf = new List<(int x, int y)>();

        for (int ri = 0; ri < renderers.Count; ri++)
        {
            var r = renderers[ri];
            if (ri % 200 == 0) Debug.Log($"[OverlapScan] {ri}/{renderers.Count} meshes, {cells.Count} cells, {pairs.Count} pairs");
            var mesh = r.GetComponent<MeshFilter>().sharedMesh;
            Vector3[] verts;
            int[] idx;
            try { verts = mesh.vertices; idx = mesh.triangles; }
            catch { skipped++; continue; }
            if (verts.Length == 0) { skipped++; continue; }
            var m = r.transform.localToWorldMatrix;
            var w = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++) w[i] = m.MultiplyPoint3x4(verts[i]);

            for (int t = 0; t + 2 < idx.Length; t += 3)
            {
                Vector3 a = w[idx[t]], b = w[idx[t + 1]], c = w[idx[t + 2]];
                var cross = Vector3.Cross(b - a, c - a);
                float area = cross.magnitude * 0.5f;
                if (area < MinTriArea) continue;
                tris++;
                var n = cross / (area * 2f);
                int nid = NormalId(n, out var nq);
                float d = Vector3.Dot(nq, a);
                int db = Mathf.FloorToInt(d / Step);
                Basis(nq, out var u, out var v);
                Vector2 pa = new Vector2(Vector3.Dot(a, u), Vector3.Dot(a, v));
                Vector2 pb = new Vector2(Vector3.Dot(b, u), Vector3.Dot(b, v));
                Vector2 pc = new Vector2(Vector3.Dot(c, u), Vector3.Dot(c, v));
                Raster(pa, pb, pc, cellBuf);
                foreach (var (x, y) in cellBuf)
                {
                    // Same plane step or a neighbour within reach, below or above: someone else here already?
                    bool claimed = false;
                    for (int k = -Neighbours; k <= Neighbours && !claimed; k++)
                    {
                        if (!cells.TryGetValue((nid, db + k, x, y), out var other) || other.renderer == ri) continue;
                        int lo = Mathf.Min(other.renderer, ri), hi = Mathf.Max(other.renderer, ri);
                        if (!pairs.TryGetValue((lo, hi), out var p)) pairs[(lo, hi)] = p = new Pair { a = lo, b = hi, normal = nq };
                        p.cells++;
                        p.gapSum += Mathf.Abs(other.d - d);
                        var at = u * ((x + 0.5f) * Cell) + v * ((y + 0.5f) * Cell) + nq * d;
                        p.sum += at;
                        if (p.samples.Count < 24 && (p.cells % 7 == 1)) p.samples.Add(at);
                        claimed = true;
                    }
                    if (!claimed && !cells.ContainsKey((nid, db, x, y))) cells[(nid, db, x, y)] = new Surf { renderer = ri, d = d };
                }
            }
        }

        var found = pairs.Values.Where(p => p.Area >= MinPairArea).OrderByDescending(p => p.Area).ToList();
        string Name(int i) => PathOf(renderers[i].transform);
        string Mat(int i) => renderers[i].sharedMaterial != null ? renderers[i].sharedMaterial.name : "none";
        string Facing(Vector3 n) => n.y > 0.9f ? "floor (faces up)" : n.y < -0.9f ? "underside (faces down)" : "wall";
        var ship = shipRoot;
        string Where(Vector3 p) { var l = ship != null ? ship.InverseTransformPoint(p) : p; return $"ship x {l.x:0.0} y {l.y:0.00} z {l.z:0.0}"; }
        // One line per kind of mistake: the same pair of parts in every bay counts once, with how often it repeats.
        string Pattern(Pair p)
        {
            string Clean(int i) => System.Text.RegularExpressions.Regex.Replace(PathOf(renderers[i].transform), @"Bay_\d+|Cabins_\d|_\d+$", m => m.Value.StartsWith("Bay") ? "Bay_*" : m.Value.StartsWith("Cabins") ? "Cabins*" : "");
            var x = new[] { Clean(p.a), Clean(p.b) }.OrderBy(q => q).ToArray();
            return x[0] + "  +  " + x[1];
        }

        // Can anyone see it? Rays out from points on the overlap, along its facing and 40° off it: open if any gets 0.6 m clear.
        var probes = new List<GameObject>();
        foreach (var r in renderers)
        {
            var go = new GameObject("__probe") { layer = ProbeLayer };
            go.transform.SetParent(r.transform, false);
            go.AddComponent<MeshCollider>().sharedMesh = r.GetComponent<MeshFilter>().sharedMesh;
            probes.Add(go);
        }
        Physics.SyncTransforms();
        foreach (var p in found)
        {
            Basis(p.normal, out var u, out var v);
            var dirs = new[] { p.normal, (p.normal + u * 0.84f).normalized, (p.normal - u * 0.84f).normalized, (p.normal + v * 0.84f).normalized, (p.normal - v * 0.84f).normalized };
            p.open = 0;
            foreach (var at in p.samples)
                if (dirs.Any(dir => !Physics.Raycast(at + p.normal * 0.02f, dir, 0.6f, 1 << ProbeLayer, QueryTriggerInteraction.Ignore))) p.open++;
        }
        foreach (var go in probes) Object.DestroyImmediate(go);
        bool Visible(Pair p) => p.open > 0;

        var report = new StringBuilder("[Overlapping surfaces: Ship scene]\n");
        report.Append($"  {all.Count - renderers.Count} meshes off the ship skipped (sea, sky, far coast); {bigFaces} faces over 25 m skipped\n");
        report.Append($"  {renderers.Count} meshes, {tris} faces scanned on a {Cell * 100:0} cm grid ({skipped} meshes unreadable)\n");
        report.Append($"  {found.Count} pairs of objects share a surface over {MinPairArea * 10000:0} cm² or more; {found.Count(Visible)} of them can be seen (the rest are boxed in by other parts)\n");
        report.Append("  gap = how far apart the two surfaces are. 0-1 mm: they flicker up close. 1-4 mm: flicker at a distance, shadow stripes. 4-12 mm: stacked, the lower one shows at the edges or far away.\n\n");

        var groups = found.GroupBy(Pattern).Select(g => new { key = g.Key, list = g.ToList(), area = g.Sum(x => x.Area), seen = g.Count(Visible) })
                          .OrderByDescending(g => g.seen > 0).ThenByDescending(g => g.area).ToList();
        report.Append("  BY KIND (visible ones first):\n");
        int gi = 0;
        foreach (var g in groups)
        {
            var e = g.list.OrderByDescending(x => x.open).First();
            bool sameMat = Mat(e.a) == Mat(e.b);
            report.Append($"  {++gi,3}. {(g.seen > 0 ? "VISIBLE" : "hidden ")}  x{g.list.Count,-3} {g.area,6:0.00} m²  gap {g.list.Min(x => x.Gap) * 1000f:0.0}-{g.list.Max(x => x.Gap) * 1000f:0.0} mm  {Facing(e.normal)}{(sameMat ? "  (same material)" : "")}\n" +
                          $"        {g.key}\n        e.g. at {Where(e.Centre)}  [{Mat(e.a)} / {Mat(e.b)}]\n");
        }

        // The proof: does the GPU really mix them up? For each visible kind (different materials), render the two parts
        // alone, A only, B only, then both, from the game camera's near plane, at 1.5, 4 and 10 m. Where both parts cover
        // a pixel, the "both" picture should show one of them all over. If it shows A in some places and B in others,
        // that is z-fighting: stripes and blotches that crawl as the camera moves.
        var gameCam = Camera.main;
        var cam = new GameObject("OverlapCam").AddComponent<Camera>();
        cam.nearClipPlane = gameCam != null ? gameCam.nearClipPlane : 0.1f;
        cam.farClipPlane = gameCam != null ? gameCam.farClipPlane : 500f;
        cam.fieldOfView = gameCam != null ? gameCam.fieldOfView : 50f;
        var bg = new Color(0.2f, 0.2f, 0.22f);
        var shots = groups.Where(g => g.seen > 0).Select(g => g.list.OrderByDescending(x => x.open).First()).Where(p => Mat(p.a) != Mat(p.b)).Take(12).ToList();
        int k2 = 0;
        report.Append("\n  DO THEY REALLY FIGHT? (game camera near plane " + cam.nearClipPlane.ToString("0.00") + " m; mixed = share of shared pixels showing the part that loses overall)\n");
        report.Append("  Photos: top row the two parts alone at 1.5 / 4 / 10 m, bottom-left the full scene at 1.5 m, bottom-right where they fight (red).\n");
        foreach (var p in shots)
        {
            Basis(p.normal, out var u, out var v);
            var c = p.samples.Count > 0 ? p.samples[p.samples.Count / 2] : p.Centre;
            var dir = (p.normal + u * 1.4f).normalized; // 55° to the face, from its open side
            var la = renderers[p.a].gameObject.layer; var lb = renderers[p.b].gameObject.layer;
            var mixes = new List<float>();
            var tiles = new List<Texture2D>();
            Texture2D fightMap = null, scene = null;
            foreach (float dist in new[] { 1.5f, 4f, 10f })
            {
                cam.transform.position = c + dir * dist;
                cam.transform.LookAt(c, Mathf.Abs(p.normal.y) > 0.9f ? Vector3.forward : Vector3.up);
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = bg;
                cam.cullingMask = 1 << IsolateLayer;
                renderers[p.a].gameObject.layer = IsolateLayer;
                var onlyA = Grab(cam);
                renderers[p.a].gameObject.layer = la; renderers[p.b].gameObject.layer = IsolateLayer;
                var onlyB = Grab(cam);
                renderers[p.a].gameObject.layer = IsolateLayer;
                var both = Grab(cam);
                renderers[p.a].gameObject.layer = la; renderers[p.b].gameObject.layer = lb;
                var pa = onlyA.GetPixels(); var pb = onlyB.GetPixels(); var pc = both.GetPixels();
                int nA = 0, nB = 0;
                var shows = new sbyte[pc.Length]; // 0: not shared, 1: A shows, 2: B shows
                for (int i = 0; i < pc.Length; i++)
                {
                    bool hasA = Diff(pa[i], bg) > 0.02f, hasB = Diff(pb[i], bg) > 0.02f;
                    if (!hasA || !hasB || Diff(pa[i], pb[i]) < 0.06f) continue; // only pixels both cover, where they look different
                    if (Diff(pc[i], pa[i]) < Diff(pc[i], pb[i])) { nA++; shows[i] = 1; } else { nB++; shows[i] = 2; }
                }
                mixes.Add(nA + nB < 50 ? -1f : Mathf.Min(nA, nB) / (float)(nA + nB));
                if (dist == 1.5f)
                {
                    // Blue: the part that shows most of the time. Red: the other one breaking through.
                    sbyte winner = (sbyte)(nA >= nB ? 1 : 2);
                    var map = new Color[pc.Length];
                    for (int i = 0; i < pc.Length; i++)
                        map[i] = shows[i] == 0 ? pc[i] * 0.35f : shows[i] == winner ? new Color(0.25f, 0.45f, 0.9f) : new Color(0.95f, 0.15f, 0.1f);
                    fightMap = new Texture2D(640, 360, TextureFormat.RGB24, false);
                    fightMap.SetPixels(map); fightMap.Apply();
                    cam.cullingMask = ~0; cam.clearFlags = CameraClearFlags.Skybox;
                    scene = Grab(cam);
                }
                tiles.Add(both);
                Object.DestroyImmediate(onlyA); Object.DestroyImmediate(onlyB);
            }
            string file = $"{++k2:00}_{Safe(renderers[p.a].name)}__{Safe(renderers[p.b].name)}.png";
            var sheet = new Texture2D(1920, 720, TextureFormat.RGB24, false);
            for (int t = 0; t < 3; t++) sheet.SetPixels(t * 640, 360, 640, 360, tiles[t].GetPixels());
            sheet.SetPixels(0, 0, 640, 360, scene.GetPixels());
            sheet.SetPixels(640, 0, 640, 360, fightMap.GetPixels());
            var fill = new Color[640 * 360]; for (int i = 0; i < fill.Length; i++) fill[i] = Color.black;
            sheet.SetPixels(1280, 0, 640, 360, fill);
            sheet.Apply();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, file), sheet.EncodeToPNG());
            foreach (var t in tiles) Object.DestroyImmediate(t);
            Object.DestroyImmediate(scene); Object.DestroyImmediate(fightMap); Object.DestroyImmediate(sheet);
            string M(float f) => f < 0 ? "  -  " : $"{f * 100f,4:0}%";
            bool fights = mixes.Any(f => f >= 0.03f);
            report.Append($"    {(fights ? "FIGHTS " : "clean  ")} mixed {M(mixes[0])} {M(mixes[1])} {M(mixes[2])}  gap {p.Gap * 1000f:0.0} mm  {Pattern(p)}\n" +
                          $"            {file}, at {Where(c)}\n");
        }
        Object.DestroyImmediate(cam.gameObject);

        var csv = new StringBuilder("area_m2,gap_mm,facing,visible_samples,ship_x,ship_y,ship_z,object_a,material_a,object_b,material_b\n");
        foreach (var p in found)
        {
            var l = ship != null ? ship.InverseTransformPoint(p.Centre) : p.Centre;
            csv.Append($"{p.Area:0.000},{p.Gap * 1000f:0.0},{Facing(p.normal)},{p.open},{l.x:0.00},{l.y:0.00},{l.z:0.00},{Name(p.a)},{Mat(p.a)},{Name(p.b)},{Mat(p.b)}\n");
        }
        System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "overlaps.csv"), csv.ToString());

        System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "report.txt"), report.ToString());
        Debug.Log(report.ToString());
    }

    static int NormalId(Vector3 n, out Vector3 quantised)
    {
        var key = new Vector3Int(Mathf.RoundToInt(n.x * 60f), Mathf.RoundToInt(n.y * 60f), Mathf.RoundToInt(n.z * 60f));
        if (!normalIds.TryGetValue(key, out int id))
        {
            id = normals.Count;
            normalIds[key] = id;
            normals.Add(new Vector3(key.x, key.y, key.z).normalized);
        }
        quantised = normals[id];
        return id;
    }

    static void Basis(Vector3 n, out Vector3 u, out Vector3 v)
    {
        var helper = Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right;
        u = Vector3.Cross(helper, n).normalized;
        v = Vector3.Cross(n, u);
    }

    /// <summary>Grid cells whose centre lies inside the triangle (in plane coordinates).</summary>
    static void Raster(Vector2 a, Vector2 b, Vector2 c, List<(int, int)> outCells)
    {
        outCells.Clear();
        int x0 = Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, c.x)) / Cell), x1 = Mathf.FloorToInt(Mathf.Max(a.x, Mathf.Max(b.x, c.x)) / Cell);
        int y0 = Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, c.y)) / Cell), y1 = Mathf.FloorToInt(Mathf.Max(a.y, Mathf.Max(b.y, c.y)) / Cell);
        if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 400_000) { bigFaces++; return; } // over ~25 x 25 m: not a ship part
        float area = Cross(b - a, c - a);
        if (Mathf.Abs(area) < 1e-9f) return;
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
        {
            var p = new Vector2((x + 0.5f) * Cell, (y + 0.5f) * Cell);
            float w0 = Cross(b - p, c - p) / area, w1 = Cross(c - p, a - p) / area, w2 = 1f - w0 - w1;
            if (w0 >= 0f && w1 >= 0f && w2 >= 0f) outCells.Add((x, y));
        }
    }

    static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    static string PathOf(Transform t)
    {
        var names = new List<string>();
        for (int i = 0; i < 4 && t != null; i++, t = t.parent) names.Insert(0, t.name);
        return string.Join("/", names);
    }

    static string Safe(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray());

    static float Diff(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);

    static Texture2D Grab(Camera cam)
    {
        var rt = new RenderTexture(640, 360, 24);
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = null;
        RenderTexture.active = rt;
        var tex = new Texture2D(640, 360, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 640, 360), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        rt.Release();
        Object.DestroyImmediate(rt);
        return tex;
    }
}
