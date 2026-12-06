using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Looks at the bow the same way every time, so a change can be judged before and after. QA toolkit, edit mode.
///   Unity.exe -batchmode -projectPath . -executeMethod BowInspect.RunBatch -bowTag before -ffmpeg "C:/.../ffmpeg.exe"
/// Writes QA_Captures/&lt;date&gt;_bow_&lt;tag&gt;/:
///   views/*.png       nine fixed views (front, both sides, overhead, player eye level, a close-up of the joints,
///                     low outside, underneath, far away), with the game camera's own lens and post-processing
///   sheet.png         the nine on one page
///   moving.mp4        a slow camera move at each of five views, 30 fps, in the order the report lists
///   report.txt        flicker per move (pixels that flip one colour, another, back, in three frames: z-fighting,
///                     not motion), what a viewer sees through the hull's top edge every 5 cm (holes show as sky,
///                     sea or the far side), and a mesh check of the hull's built meshes (open edges, slivers,
///                     faces wound the wrong way)
/// Positions are in ship space (bow +Z, deck y 0), fixed in code. Nothing in the scene is saved.
/// </summary>
public static class BowInspect
{
    const int W = 960, H = 540, Fps = 30;
    const int ProbeLayer = 31;

    struct View { public string name; public Vector3 pos, look; public Vector3 slide; public bool move; }

    static readonly View[] Views =
    {
        new View { name = "1_front",      pos = new Vector3(0f, 1.5f, 96f),   look = new Vector3(0f, -0.6f, 80f),  slide = new Vector3(3f, 0f, 0f),     move = true },
        new View { name = "2_port",       pos = new Vector3(-12f, 0.8f, 80f), look = new Vector3(-2f, -0.4f, 79f), slide = new Vector3(0f, 0.3f, 3f),   move = true },
        new View { name = "3_starboard",  pos = new Vector3(12f, 0.8f, 80f),  look = new Vector3(2f, -0.4f, 79f),  slide = new Vector3(0f, 0.3f, 3f),   move = true },
        new View { name = "4_overhead",   pos = new Vector3(0f, 14f, 78.5f),  look = new Vector3(0f, 0f, 78.6f),   slide = Vector3.zero },
        new View { name = "5_eye_level",  pos = new Vector3(0.6f, 1.6f, 73.4f), look = new Vector3(0f, 0.5f, 81f), slide = new Vector3(-1.2f, 0f, 0f),  move = true },
        new View { name = "6_joint_close", pos = new Vector3(-3.6f, 1.7f, 77.2f), look = new Vector3(-4.8f, 0.2f, 78.6f), slide = new Vector3(0.6f, 0f, 0.6f), move = true },
        new View { name = "7_low_outside", pos = new Vector3(-9f, -1.6f, 87f), look = new Vector3(0f, -0.6f, 80f), slide = Vector3.zero },
        new View { name = "8_underneath", pos = new Vector3(-3f, -1.95f, 86f), look = new Vector3(0f, 0.2f, 80.5f), slide = Vector3.zero },
        new View { name = "9_distant",    pos = new Vector3(-30f, 6f, 102f),  look = new Vector3(0f, 0f, 72f),     slide = Vector3.zero },
        // A pair for comparison: the same close look down at the planks, on the main deck and on the bow's deck
        // (raised by its rise there), moving the same way. Whatever the planks do on one they should do on the other.
        new View { name = "10_planks_main", pos = new Vector3(0.6f, 1.6f, 66.5f), look = new Vector3(-0.6f, 0.05f, 68.3f), slide = new Vector3(0.8f, 0f, 0.8f), move = true },
        new View { name = "11_planks_bow",  pos = new Vector3(0.6f, 1.6f + 0.282f, 78.7f), look = new Vector3(-0.6f, 0.05f + 0.482f, 80.5f), slide = new Vector3(0.8f, 0f, 0.8f), move = true },
        new View { name = "12_band_join",   pos = new Vector3(-8.0f, 0.7f, 74.6f), look = new Vector3(-6.7f, 0.0f, 76.1f), slide = Vector3.zero },
    };

    public static void RunBatch()
    {
        bool ok = true;
        try
        {
            var args = System.Environment.GetCommandLineArgs();
            string Arg(string k) { int i = System.Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
            Run(Arg("-bowTag") ?? "now", Arg("-ffmpeg"), System.Array.IndexOf(args, "-noPlankShine") >= 0);
        }
        catch (System.Exception ex) { Debug.LogError("[BowInspect] " + ex); ok = false; }
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    /// <param name="noPlankShine">Diagnosis only: the deck planks drawn without their highlight (a copy of the
    /// material, in this run's scene, never saved), to tell shine shimmer from geometry.</param>
    public static void Run(string tag, string ffmpeg, bool noPlankShine = false)
    {
        string outDir = System.IO.Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_bow_" + tag);
        System.IO.Directory.CreateDirectory(System.IO.Path.Combine(outDir, "views"));
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        var ship = Object.FindAnyObjectByType<PartMood>().transform;
        var report = new StringBuilder($"[Bow inspection: {tag}]\n");
        if (noPlankShine)
        {
            Material dull = null;
            foreach (var r in ship.GetComponentsInChildren<Renderer>())
                if (r.sharedMaterial != null && r.sharedMaterial.name == "KK_WoodFloor")
                {
                    if (dull == null)
                    {
                        dull = new Material(r.sharedMaterial) { name = "KK_WoodFloor (test)" };
                        // -noPlankShine alone: no highlight. With -plankOff a,b,..: those float properties set to 0 too.
                        dull.SetFloat("_SpecStrength", 0f);
                        string off = Arg2("-plankOff");
                        if (off != null) foreach (var prop in off.Split(',')) dull.SetFloat(prop, 0f);
                    }
                    r.sharedMaterial = dull;
                }
            report.Append($"  DIAGNOSIS RUN: deck planks drawn without their highlight{(Arg2("-plankOff") != null ? ", and with " + Arg2("-plankOff") + " at 0" : "")} (not saved)\n");
        }

        // The game camera's lens and post-processing, without its follow script.
        var game = Camera.main;
        var cam = new GameObject("BowInspectCam").AddComponent<Camera>();
        if (game != null)
        {
            cam.CopyFrom(game);
            var src = game.GetUniversalAdditionalCameraData();
            var dst = cam.GetUniversalAdditionalCameraData();
            dst.renderPostProcessing = src.renderPostProcessing;
            dst.antialiasing = src.antialiasing;
            dst.renderShadows = src.renderShadows;
        }
        cam.targetTexture = null;
        if (Arg2("-noShadows") != null || System.Environment.GetCommandLineArgs().Contains("-noShadows"))
        {
            cam.GetUniversalAdditionalCameraData().renderShadows = false; // diagnosis only: this run's camera
            report.Append("  DIAGNOSIS RUN: no shadows\n");
        }
        report.Append($"  camera: fov {cam.fieldOfView:0}, near {cam.nearClipPlane:0.00}, post-processing {(cam.GetUniversalAdditionalCameraData().renderPostProcessing ? "on" : "off")}\n\n");
        var rt = new RenderTexture(W, H, 24);
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);

        void Place(Vector3 pos, Vector3 look)
        {
            cam.transform.position = ship.TransformPoint(pos);
            var fwd = ship.TransformPoint(look) - cam.transform.position;
            var up = Mathf.Abs(Vector3.Dot(fwd.normalized, ship.up)) > 0.95f ? ship.forward : ship.up;
            cam.transform.rotation = Quaternion.LookRotation(fwd, up);
        }
        Color32[] Shoot()
        {
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = null;
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            return tex.GetPixels32();
        }

        // Warm-up: the first frames drawn after the scene loads come out wrong (a wall drew the KayKit atlas or flat
        // tan before its own colour). Throw a few away before keeping any.
        Place(Views[0].pos, Views[0].look);
        for (int i = 0; i < 4; i++) Shoot();

        // Stills, and the sheet.
        var sheet = new Texture2D(W, H, TextureFormat.RGB24, false);
        var sheetPx = new Color32[W * H];
        foreach (var (v, k) in Views.Select((v, k) => (v, k)))
        {
            Place(v.pos, v.look);
            var px = Shoot();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "views", v.name + ".png"), tex.EncodeToPNG());
            if (k >= 9) continue; // the sheet holds the first nine
            int ox = (k % 3) * (W / 3), oy = (2 - k / 3) * (H / 3);
            for (int y = 0; y < H / 3; y++)
            for (int x = 0; x < W / 3; x++)
                sheetPx[(oy + y) * W + ox + x] = px[(y * 3) * W + x * 3];
        }
        sheet.SetPixels32(sheetPx);
        sheet.Apply();
        System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "sheet.png"), sheet.EncodeToPNG());

        // Moving views: 2.5 s each, the camera sliding and the aim held, every frame rendered and piped to ffmpeg.
        System.Diagnostics.Process proc = null;
        System.IO.Stream pipe = null;
        if (!string.IsNullOrEmpty(ffmpeg) && System.IO.File.Exists(ffmpeg))
        {
            var psi = new System.Diagnostics.ProcessStartInfo(ffmpeg,
                $"-y -loglevel error -f rawvideo -pix_fmt rgb24 -s {W}x{H} -r {Fps} -i - -vf vflip -c:v libx264 -preset veryfast -crf 20 -pix_fmt yuv420p \"{System.IO.Path.Combine(outDir, "moving.mp4")}\"")
            { UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true };
            proc = System.Diagnostics.Process.Start(psi);
            pipe = proc.StandardInput.BaseStream;
        }
        else report.Append("  (no -ffmpeg given: flicker measured, no video written)\n");
        report.Append("  FLICKER WHILE MOVING (pixels per frame that flip to another colour and straight back), split by what the\n" +
                      "  pixel shows: the ship (its outline left out, where the sea behind moves) or the sea and sky:\n");
        // Which pixels are ship: the ship alone on a spare layer, per frame.
        var shipRenderers = ship.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is ParticleSystemRenderer)
                                && !r.name.StartsWith("Wake") && !r.name.StartsWith("BowWave")).ToArray();
        var layers = shipRenderers.Select(r => r.gameObject.layer).ToArray();
        // The sea goes in too, drawn black, so hull hidden under the water doesn't count as ship.
        var seaR = GameObject.Find("Sea")?.GetComponent<Renderer>();
        var seaMat = seaR != null ? seaR.sharedMaterial : null;
        var black = new Material(Shader.Find("Universal Render Pipeline/Unlit")); black.SetColor("_BaseColor", Color.black);
        int seaLayer = seaR != null ? seaR.gameObject.layer : 0;
        bool[] ShipMask()
        {
            for (int i = 0; i < shipRenderers.Length; i++) shipRenderers[i].gameObject.layer = 30;
            if (seaR != null) { seaR.gameObject.layer = 30; seaR.sharedMaterial = black; }
            int mask = cam.cullingMask; var flags = cam.clearFlags; var bgc = cam.backgroundColor;
            cam.cullingMask = 1 << 30; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black;
            var px = Shoot();
            cam.cullingMask = mask; cam.clearFlags = flags; cam.backgroundColor = bgc;
            for (int i = 0; i < shipRenderers.Length; i++) shipRenderers[i].gameObject.layer = layers[i];
            if (seaR != null) { seaR.gameObject.layer = seaLayer; seaR.sharedMaterial = seaMat; }
            var m = new bool[px.Length];
            for (int i = 0; i < px.Length; i++) m[i] = px[i].r + px[i].g + px[i].b > 6;
            // Shrink by 3 px: the outline itself moves against the sea.
            var e = (bool[])m.Clone();
            for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
                if (m[y * W + x])
                    for (int d = -3; d <= 3 && e[y * W + x]; d++)
                        if (x + d < 0 || x + d >= W || y + d < 0 || y + d >= H || !m[y * W + x + d] || !m[(y + d) * W + x]) e[y * W + x] = false;
            return e;
        }
        var raw = new byte[W * H * 3];
        foreach (var v in Views.Where(v => v.move))
        {
            int frames = (int)(2.5f * Fps);
            Color32[] a = null, b = null;
            long flips = 0, seaFlips = 0;
            var hot = new int[W * H];
            Color32[] mid = null;
            for (int f = 0; f < frames; f++)
            {
                float t = Mathf.SmoothStep(0f, 1f, f / (float)(frames - 1)) - 0.5f;
                Place(v.pos + v.slide * t, v.look);
                var shipPx = ShipMask();
                var c = Shoot();
                if (pipe != null)
                {
                    tex.GetRawTextureData<byte>().CopyTo(raw);
                    pipe.Write(raw, 0, raw.Length);
                }
                if (a != null)
                    for (int i = 0; i < c.Length; i++)
                        if (Dist(a[i], b[i]) > 60 && Dist(b[i], c[i]) > 60 && Dist(a[i], c[i]) < 18)
                        {
                            if (shipPx[i]) { flips++; hot[i]++; } else seaFlips++;
                        }
                if (f == frames / 2) mid = c;
                a = b; b = c;
            }
            int hotPx = hot.Count(h => h >= 2);
            // Where the ship's flips were, red over the middle frame (dimmed).
            var map = new Color32[W * H];
            for (int i = 0; i < map.Length; i++)
                map[i] = hot[i] > 0 ? new Color32(255, 30, 20, 255) : new Color32((byte)(mid[i].r / 3), (byte)(mid[i].g / 3), (byte)(mid[i].b / 3), 255);
            tex.SetPixels32(map); tex.Apply();
            System.IO.File.WriteAllBytes(System.IO.Path.Combine(outDir, "views", "flicker_" + v.name + ".png"), tex.EncodeToPNG());
            report.Append($"    {v.name,-14} ship {flips / (float)(frames - 2),7:0.0} px/frame ({hotPx} ship pixels flipped twice or more)   sea and sky {seaFlips / (float)(frames - 2),7:0.0} px/frame\n");
        }
        if (pipe != null) { pipe.Close(); proc.WaitForExit(120000); }

        // What you see through the bow's sides: rays from outside, square onto the hull, every 5 cm from the
        // waterline to the bulwark top. The first thing hit is what shows at that height. Faces wound the wrong
        // way are invisible to the camera and to these rays alike.
        var probes = new List<GameObject>();
        foreach (var mr in Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None))
        {
            var mf = mr.GetComponent<MeshFilter>();
            if (!mr.enabled || mf == null || mf.sharedMesh == null || mr.bounds.size.magnitude > 300f) continue;
            if (mr.GetComponent<ParticleSystem>() != null) continue;
            var go = new GameObject("__probe") { layer = ProbeLayer };
            go.transform.SetParent(mr.transform, false);
            go.AddComponent<MeshCollider>().sharedMesh = mf.sharedMesh;
            probes.Add(go);
        }
        Physics.SyncTransforms();
        report.Append("\n  WHAT THE OUTSIDE OF THE PORT BOW SHOWS (ray square onto the hull side, first thing hit; '.' = nothing: a hole)\n");
        float stemZ = ShipLayout.Z(42.5f), bowZ = ShipLayout.Z(36.2f);
        var rows = new List<string>();
        for (float y = 1.5f; y >= -1.0f; y -= 0.05f) rows.Add($"    y {y,5:0.00} |");
        var legend = new Dictionary<string, char>();
        string zs = "";
        for (float z = bowZ - 1f; z <= stemZ - 0.2f; z += 0.5f)
        {
            zs += $"{z,6:0.0}";
            // Square onto the port side: the side runs from (-6.6, bowZ) to (0, stemZ).
            var side = new Vector3(6.6f, 0f, stemZ - bowZ).normalized;
            var outward = z < bowZ ? Vector3.left : Vector3.Cross(Vector3.up, side).normalized;
            if (outward.x > 0) outward = -outward;
            float hx = z < bowZ ? -6.6f : -6.6f * (stemZ - z) / (stemZ - bowZ);
            int r = 0;
            for (float y = 1.5f; y >= -1.0f; y -= 0.05f, r++)
            {
                var from = ship.TransformPoint(new Vector3(hx, y, z) + outward * 3f);
                var dir = ship.TransformDirection(-outward);
                string what = Physics.Raycast(from, dir, out var hit, 6f, 1 << ProbeLayer, QueryTriggerInteraction.Ignore) ? hit.collider.transform.parent.name : ".";
                if (!legend.TryGetValue(what, out var ch)) legend[what] = ch = what == "." ? '.' : (char)('A' + legend.Count(kv => kv.Key != "."));
                rows[r] += "     " + ch;
            }
        }
        report.Append($"    z      |{zs}\n");
        foreach (var row in rows) report.Append(row + "\n");
        report.Append("    key: " + string.Join(", ", legend.Where(kv => kv.Key != ".").Select(kv => $"{kv.Value} = {kv.Key}")) + "\n");
        foreach (var go in probes) Object.DestroyImmediate(go);

        // The hull's own built meshes.
        report.Append("\n  MESH CHECK (hull pieces built in code):\n");
        var exterior = ship.Find("Hull/Exterior");
        if (exterior != null)
            foreach (var mf in exterior.GetComponentsInChildren<MeshFilter>())
            {
                var m = mf.sharedMesh;
                if (m == null || !AssetDatabase.GetAssetPath(m).Contains("/Generated/")) continue;
                report.Append("    " + CheckMesh(mf.name, m) + "\n");
            }

        // The bow's deck next to the main deck's last tiles: what each looks like up close.
        report.Append("\n  DECK MATERIALS AT THE BOW:\n");
        foreach (var mr in ship.GetComponentsInChildren<MeshRenderer>())
        {
            var l = ship.InverseTransformPoint(mr.bounds.center);
            if (l.z < 70f || l.y > 0.6f || l.y < -0.3f || Mathf.Abs(l.x) > 7f) continue;
            if (!(mr.name.Contains("floor") || mr.name == "Foredeck")) continue;
            var m = mr.GetComponent<MeshFilter>().sharedMesh;
            report.Append($"    {mr.name,-24} {mr.sharedMaterial?.name,-16} {m.vertexCount,5} verts {m.triangles.Length / 3,5} tris  uv {(m.uv.Length > 0 ? "yes" : "no ")}  at z {l.z:0.0}\n");
        }

        var tileMesh = AssetDatabase.LoadAllAssetsAtPath("Assets/_Project/Art/ThirdParty/KayKit/Dungeon/floor_wood_large_dark.fbx").OfType<Mesh>().FirstOrDefault();
        if (tileMesh != null) report.Append("    the deck's own tile, for comparison: " + CheckMesh("plank tile", tileMesh) + "\n");

        Object.DestroyImmediate(cam.gameObject);
        rt.Release();
        System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "report.txt"), report.ToString());
        Debug.Log(report.ToString());
    }

    static string Arg2(string k) { var args = System.Environment.GetCommandLineArgs(); int i = System.Array.IndexOf(args, k); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }

    static int Dist(Color32 a, Color32 b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);

    /// <summary>Open edges, slivers, and faces whose winding disagrees with their stored normals.</summary>
    static string CheckMesh(string name, Mesh m)
    {
        var v = m.vertices; var n = m.normals; var t = m.triangles;
        int slivers = 0, flipped = 0;
        var edges = new Dictionary<(Vector3Int, Vector3Int), int>();
        Vector3Int Key(Vector3 p) => new Vector3Int(Mathf.RoundToInt(p.x * 1000), Mathf.RoundToInt(p.y * 1000), Mathf.RoundToInt(p.z * 1000));
        for (int i = 0; i + 2 < t.Length; i += 3)
        {
            Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
            var cross = Vector3.Cross(b - a, c - a);
            if (cross.magnitude < 1e-5f) { slivers++; continue; }
            if (n.Length == v.Length && Vector3.Dot(cross, n[t[i]] + n[t[i + 1]] + n[t[i + 2]]) < 0f) flipped++;
            foreach (var (p, q) in new[] { (a, b), (b, c), (c, a) })
            {
                var e = (Key(p), Key(q));
                if (e.Item1.x > e.Item2.x || (e.Item1.x == e.Item2.x && (e.Item1.y > e.Item2.y || (e.Item1.y == e.Item2.y && e.Item1.z > e.Item2.z)))) e = (e.Item2, e.Item1);
                edges[e] = edges.TryGetValue(e, out int k) ? k + 1 : 1;
            }
        }
        int open = edges.Count(kv => kv.Value == 1), nonManifold = edges.Count(kv => kv.Value > 2);
        // Faces lying on another face of the same mesh (same way, within 3 mm): they flicker against each other.
        int stacked = 0;
        var where = new List<Vector3>();
        int nt = t.Length / 3;
        var fn = new Vector3[nt]; var fc = new Vector3[nt];
        for (int i = 0; i < nt; i++) { fn[i] = Vector3.Cross(v[t[i * 3 + 1]] - v[t[i * 3]], v[t[i * 3 + 2]] - v[t[i * 3]]).normalized; fc[i] = (v[t[i * 3]] + v[t[i * 3 + 1]] + v[t[i * 3 + 2]]) / 3f; }
        for (int i = 0; i < nt; i++)
        {
            if (fn[i] == Vector3.zero) continue;
            for (int j = 0; j < nt; j++)
            {
                if (i == j || Vector3.Dot(fn[i], fn[j]) < 0.999f) continue;
                Vector3 a = v[t[j * 3]], b = v[t[j * 3 + 1]], c = v[t[j * 3 + 2]];
                if (Mathf.Abs(Vector3.Dot(fc[i] - a, fn[j])) > 0.003f) continue;
                var p = fc[i] - fn[j] * Vector3.Dot(fc[i] - a, fn[j]);
                // Inside triangle j (barycentric), clear of its edges by 1 mm?
                var v0 = b - a; var v1 = c - a; var v2 = p - a;
                float d00 = Vector3.Dot(v0, v0), d01 = Vector3.Dot(v0, v1), d11 = Vector3.Dot(v1, v1), d20 = Vector3.Dot(v2, v0), d21 = Vector3.Dot(v2, v1);
                float den = d00 * d11 - d01 * d01; if (Mathf.Abs(den) < 1e-12f) continue;
                float bv = (d11 * d20 - d01 * d21) / den, bw = (d00 * d21 - d01 * d20) / den, bu = 1f - bv - bw;
                if (bu > 0.001f && bv > 0.001f && bw > 0.001f) { stacked++; if (where.Count < 4) where.Add(fc[i]); break; }
            }
        }
        string stackInfo = stacked > 0 ? $"  FACES ON FACES {stacked} (e.g. {string.Join(" ", where.Select(w => $"({w.x:0.00},{w.y:0.00},{w.z:0.00})"))})" : "  faces on faces 0";
        return $"{name,-12} {t.Length / 3,4} tris  open edges {open,3}  shared by 3+ faces {nonManifold}  slivers {slivers}  normals against winding {flipped}{stackInfo}";
    }
}
