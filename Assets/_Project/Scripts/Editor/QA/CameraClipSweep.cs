using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// Looks for the follow camera seeing through the ship (mentor: "camera clip korte hobe, sometimes I can see through
/// the roof, the floor above shows"). QA toolkit.
///   Unity.exe -batchmode -projectPath . -executeMethod CameraClipSweep.RunBatch      (no -quit: it exits itself)
/// Plays Ship with one player, stands them on a grid of spots over the whole walkable deck, and at each turns the camera
/// right round (every 30°) at its lowest, middle and highest tilt, letting the real AutoFollowCamera settle each time.
/// Every pose is tested against the ship's actual meshes, not only its colliders (the decks above have none): for
/// this test only, every mesh gets a probe collider on a layer the camera and the crew ignore. A pose fails when
///   - the lens is behind geometry: the line from the character to the camera passes through a mesh, or
///   - the near plane cuts a mesh: the line from the lens to a corner of the near plane passes through one,
/// which is exactly when a roof, floor or wall gets clipped open on screen. Small props (under 1.8 m) are listed
/// apart: the camera passes through those by design. Photographs the worst views, writes report.txt.
/// </summary>
public static class CameraClipSweep
{
    const int ProbeLayer = 31;
    const float Grid = 1.6f, Dt = 0.05f, SettleSeconds = 2.5f, PropSize = 1.8f;
    static readonly float[] Tilts = { -14f, 8f, 30f };

    class Fail { public Vector3 at; public float yaw, tilt; public string what, kind, detail; public bool prop; public Vector3 cam; }

    static readonly StringBuilder report = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static int step;
    static bool reloaded;
    static float started, stepStart;
    static Keyboard kb;
    static string outDir;
    static EnterPlayModeOptions savedOptions;
    static bool savedEnabled;
    static readonly List<GameObject> probes = new List<GameObject>();
    static List<Fail> shots;
    static AutoFollowCamera sweepFollow;
    static int shotIndex;
    static float shotAt;

    /// <summary>Only photographs four known spots (before/after comparisons): -shotTag NAME picks the file prefix.</summary>
    public static void RunBatchShots() { shotsOnly = true; Start(); }

    public static void RunBatch() { shotsOnly = false; Start(); }

    static bool shotsOnly;
    static string shotTag = "";

    // Spots the first sweep found (ship-local feet position, heading, tilt), from the old camera's worst groups.
    static readonly (Vector3 at, float yaw, float tilt, string what)[] KnownSpots =
    {
        (new Vector3(-3.5f, 0.1f, 26.7f), 150f, -14f, "saloon-wall-behind"),
        (new Vector3(-4.8f, 0.1f, 21.5f), 150f, -14f, "hull-window-wall"),
        (new Vector3(-4.8f, 0.1f, 27.0f), 240f, 30f, "wall-top-looking-down"),
        (new Vector3(-0.2f, 0.1f, 7.5f), 120f, 8f, "bulkhead-under-cabins"),
    };

    static void Start()
    {
        var args = System.Environment.GetCommandLineArgs();
        int ti = System.Array.IndexOf(args, "-shotTag");
        shotTag = ti >= 0 && ti + 1 < args.Length ? args[ti + 1] + "_" : "";
        report.Clear().Append("[Camera clip sweep]\n");
        errors.Clear();
        step = 0; reloaded = false;
        outDir = System.IO.Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_camera_clip");
        System.IO.Directory.CreateDirectory(outDir);
        savedEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        savedOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
        started = Time.realtimeSinceStartup;
        EditorApplication.EnterPlaymode();
    }

    static void OnLog(string message, string stack, LogType type)
    {
        if (stack != null && stack.Contains("UnityEditor.Search")) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors.Add($"{type}: {message.Split('\n')[0]}");
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) { if (Time.realtimeSinceStartup - started > 120f) Finish(false, "play mode never started"); return; }
        var gm = GameManager.Instance;
        float inStep = Time.realtimeSinceStartup - stepStart;
        switch (step)
        {
            case 0:
                if (gm == null) return;
                if (!reloaded)
                {
                    reloaded = true;
                    kb = InputSystem.AddDevice<Keyboard>("CameraSweepKeyboard");
                    PlayerSlots.Clear();
                    PlayerSlots.Join(kb);
                    SceneManager.LoadScene("Ship");
                    stepStart = Time.realtimeSinceStartup;
                    return;
                }
                IntroCard.Instance?.Dismiss();
                var cam = Camera.main != null ? Camera.main.GetComponent<AutoFollowCamera>() : null;
                if (cam == null || cam.target == null || !cam.enabled || RoofFade.Suspended) { if (inStep > 60f) Finish(false, "no follow camera on a player"); return; }
                if (inStep < 3f) return; // let the opening settle
                if (shotsOnly)
                {
                    var shipT = Object.FindAnyObjectByType<PartMood>()?.transform;
                    shots = new List<Fail>();
                    foreach (var k in KnownSpots)
                    {
                        var w = shipT != null ? shipT.TransformPoint(k.at) : k.at;
                        if (NavMesh.SamplePosition(w, out var hit, 0.5f, NavMesh.AllAreas)) w = hit.position;
                        shots.Add(new Fail { at = w, yaw = k.yaw, tilt = k.tilt, kind = "spot", what = k.what });
                    }
                    sweepFollow = cam;
                    shotIndex = 0; shotAt = -1f;
                    step = 1;
                    return;
                }
                try { Sweep(cam); } catch (System.Exception ex) { errors.Add("Sweep: " + ex); Finish(false, "sweep threw"); return; }
                shotIndex = 0; shotAt = -1f;
                step = 1;
                break;

            case 1: // Photograph the worst views with the game running normally (real frames, so the roofs fade as in play)
            {
                if (shots == null || shotIndex >= shots.Count) { Finish(errors.Count == 0, null); return; }
                var s = shots[shotIndex];
                var f = sweepFollow;
                var mover = f.target.GetComponent<ThirdPersonMover>();
                if (shotAt < 0f)
                {
                    f.enabled = true;
                    mover.Teleport(s.at, s.yaw);
                    f.SnapToTarget();
                    Set(f, "yaw", s.yaw); Set(f, "lookYaw", s.yaw); Set(f, "tilt", s.tilt); Set(f, "lookPitch", s.tilt);
                    shotAt = Time.realtimeSinceStartup;
                    return;
                }
                Set(f, "lookYaw", s.yaw); Set(f, "lookPitch", s.tilt);
                if (Time.realtimeSinceStartup - shotAt < 3f) return;
                string name = shotsOnly ? $"{shotTag}{shotIndex + 1:00}_{s.what}.png" : $"{shotIndex + 1:00}_{Safe(s.kind)}_{Safe(s.what)}.png";
                Shoot(f.GetComponent<Camera>(), System.IO.Path.Combine(outDir, name));
                report.Append($"  photo {name}: {s.kind}, {s.what}"+"\n");
                shotIndex++; shotAt = -1f;
                break;
            }
        }
    }

    static void Sweep(AutoFollowCamera follow)
    {
        var camera = follow.GetComponent<Camera>();
        var mover = follow.target.GetComponent<ThirdPersonMover>();
        var mood = Object.FindAnyObjectByType<PartMood>();
        var ship = mood != null ? mood.transform : null;
        Time.timeScale = 0f; // nothing else moves while we sweep (the camera is ticked by hand)
        follow.enabled = false;
        int realMask = follow.collisionMask;
        follow.collisionMask = realMask & ~(1 << ProbeLayer);
        for (int i = 0; i < 32; i++) Physics.IgnoreLayerCollision(ProbeLayer, i, true);
        AddProbes(ship);
        Physics.SyncTransforms();

        var fYaw = typeof(AutoFollowCamera).GetField("yaw", BindingFlags.NonPublic | BindingFlags.Instance);
        var fLookYaw = typeof(AutoFollowCamera).GetField("lookYaw", BindingFlags.NonPublic | BindingFlags.Instance);
        var fTilt = typeof(AutoFollowCamera).GetField("tilt", BindingFlags.NonPublic | BindingFlags.Instance);
        var fLookPitch = typeof(AutoFollowCamera).GetField("lookPitch", BindingFlags.NonPublic | BindingFlags.Instance);

        var fade = Object.FindAnyObjectByType<CameraPropFade>(); // props in the way draw only their shadow
        if (fade != null) fade.Apply();
        report.Append(fade != null ? $"  CameraPropFade on: watching {fade.Watching} props\n" : "  CameraPropFade not found\n");
        var spots = Spots(ship);
        report.Append($"  {spots.Count} spots on the walkable deck x {360 / 30} headings x {Tilts.Length} tilts = {spots.Count * 12 * Tilts.Length} camera poses\n");
        report.Append($"  Probe colliders on {probes.Count} meshes. Camera: near plane {camera.nearClipPlane} m, FOV {camera.fieldOfView}\n");

        // The roofs pick what to hide once a frame; the sweep is one long frame, so ask them again at every pose.
        var roofs = Object.FindObjectsByType<RoofFade>(FindObjectsSortMode.None);
        var roofTick = typeof(RoofFade).GetMethod("LateUpdate", BindingFlags.NonPublic | BindingFlags.Instance);
        int upstairs = Upstairs(ship, spots);
        report.Append($"  plus {upstairs} spots on the upper decks (no NavMesh there: found by looking down)\n");

        var fails = new List<Fail>();
        int poses = 0;
        foreach (var spot in spots)
        {
            foreach (float tiltWant in Tilts)
            for (int h = 0; h < 12; h++)
            {
                float yawWant = h * 30f;
                mover.Teleport(spot, yawWant);
                Physics.SyncTransforms();
                follow.SnapToTarget();
                fYaw.SetValue(follow, yawWant); fLookYaw.SetValue(follow, yawWant);
                fTilt.SetValue(follow, tiltWant); fLookPitch.SetValue(follow, tiltWant);
                for (float t = 0f; t < SettleSeconds; t += Dt) follow.Tick(Dt);
                poses++;
                foreach (var roof in roofs) roofTick.Invoke(roof, null);
                if (fade != null) fade.Apply();
                var f = Probe(follow, camera, spot, ship);
                if (f != null) { f.yaw = yawWant; f.tilt = tiltWant; fails.Add(f); }
            }
        }

        // ---- Report ----
        var walls = fails.Where(x => !x.prop).ToList();
        var props = fails.Where(x => x.prop).ToList();
        report.Append($"  {poses} poses tested: {walls.Count} see through the ship ({100f * walls.Count / Mathf.Max(1, poses):0.0}%), {props.Count} more only clip a small prop\n");
        foreach (var g in walls.GroupBy(x => x.kind).OrderByDescending(g => g.Count()))
        {
            report.Append($"\n  {g.Key}: {g.Count()} poses\n");
            foreach (var o in g.GroupBy(x => x.what).OrderByDescending(o => o.Count()).Take(12))
            {
                var e = o.First();
                var l = ship != null ? ship.InverseTransformPoint(e.at) : e.at;
                report.Append($"    {o.Count(),5}  {o.Key}   (e.g. player at ship x {l.x:0.0} y {l.y:0.0} z {l.z:0.0}, heading {e.yaw:0}, tilt {e.tilt:0})\n");
                if (o.Count() >= 15) report.Append($"           {e.detail}\n");
            }
        }
        report.Append("\n  Where (ship z, 4 m bands): failing poses / poses\n");
        var allBands = spots.GroupBy(s => Band(ship, s)).ToDictionary(g => g.Key, g => g.Count() * 12 * Tilts.Length);
        foreach (var b in allBands.Keys.OrderBy(k => k))
        {
            int n = walls.Count(x => Band(ship, x.at) == b);
            report.Append($"    z {b * 4,3}-{b * 4 + 4,-3} {n,5} / {allBands[b],-5} {new string('#', Mathf.CeilToInt(40f * n / Mathf.Max(1, allBands[b])))}\n");
        }
        foreach (var g in walls.GroupBy(x => UpperDecksOpen.FloorAt(x.at)).OrderBy(g => g.Key)) report.Append($"  Deck level {g.Key}: {g.Count()} failing poses\n");
        report.Append("  By tilt: " + string.Join(", ", Tilts.Select(t => $"{t:0}°: {walls.Count(x => x.tilt == t)}")) + "\n");

        // ---- Photographs of the worst, varied ----
        RemoveProbes();
        follow.collisionMask = realMask;
        Time.timeScale = 1f;
        shots = walls.GroupBy(x => x.what).OrderByDescending(g => g.Count()).Select(g => g.First()).Take(8).ToList();
        sweepFollow = follow;
        Time.timeScale = 1f;
    }

    static void Set(AutoFollowCamera f, string field, float v) =>
        typeof(AutoFollowCamera).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(f, v);

    static int Band(Transform ship, Vector3 p) => Mathf.FloorToInt((ship != null ? ship.InverseTransformPoint(p).z : p.z) / 4f);
    static string Safe(string s) => new string(s.Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray());

    /// <summary>One pose: is the lens behind a mesh, or does the near plane cut one?</summary>
    static Fail Probe(AutoFollowCamera follow, Camera camera, Vector3 spot, Transform ship)
    {
        var root = follow.target.root;
        Vector3 focus = follow.target.position + Vector3.up * follow.focusHeight;
        Vector3 cam = follow.transform.position;
        int mask = (follow.collisionMask | (1 << ProbeLayer));

        Fail Hit(Vector3 a, Vector3 b, string kind)
        {
            var dir = b - a;
            var all = Physics.RaycastAll(a, dir.normalized, dir.magnitude, mask, QueryTriggerInteraction.Ignore);
            foreach (var h in all.OrderBy(h => h.distance))
            {
                var col = h.collider;
                if (col.transform.IsChildOf(root) || col is CharacterController || col.GetComponentInParent<ICrewActor>() != null) continue;
                var src = col.gameObject.layer == ProbeLayer && col.transform.parent != null ? col.transform.parent : col.transform;
                var r = src.GetComponent<Renderer>();
                if (r != null && (!r.enabled || r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly)) continue; // hidden (RoofFade, CameraPropFade): not on screen
                var size = (r != null ? r.bounds : col.bounds).size;
                bool prop = Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < PropSize;
                string k = kind;
                if (h.normal.y < -0.5f) k += " (a ceiling / floor above)";
                else if (h.normal.y > 0.5f) k += " (a floor below)";
                else k += " (a wall)";
                var own = src.GetComponents<Collider>().Where(x => x.gameObject.layer != ProbeLayer).ToArray();
                Vector3 L(Vector3 w) => ship != null ? ship.InverseTransformPoint(w) : w;
                string detail = $"lens at {F(L(cam))}, focus {F(L(focus))}, arm {Vector3.Distance(focus, cam):0.00} m (full {follow.FullArm:0.00}), " +
                                $"crosses at {F(L(h.point))}; own collider: {(own.Length == 0 ? "none" : string.Join(",", own.Select(x => x.GetType().Name + (x.enabled ? "" : "(off)") + " top y " + L(x.bounds.max).y.ToString("0.00"))))}" +
                                $"; mesh top y {(r != null ? L(r.bounds.max).y.ToString("0.00") : "?")}";
                return new Fail { at = spot, cam = cam, what = Path(src), kind = k, prop = prop, detail = detail };
            }
            return null;
        }

        var f = Hit(focus, cam, "Lens behind geometry");
        if (f != null) return f;
        float n = camera.nearClipPlane, hh = n * Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad), hw = hh * 16f / 9f;
        var tr = follow.transform;
        foreach (var c in new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(-1, 1), new Vector2(1, 1) })
        {
            Vector3 corner = cam + tr.forward * n + tr.right * c.x * hw + tr.up * c.y * hh;
            f = Hit(cam, corner, "Near plane cuts geometry");
            if (f != null) return f;
        }
        return null;
    }

    static string F(Vector3 v) => $"({v.x:0.00}, {v.y:0.00}, {v.z:0.00})";

    static string Path(Transform t)
    {
        var names = new List<string>();
        for (int i = 0; i < 3 && t != null; i++, t = t.parent) names.Insert(0, t.name);
        return string.Join("/", names);
    }

    /// <summary>Spots on the NavMesh, one per 1.6 m cell, inside the ship.</summary>
    /// <summary>Standing room on floors 2, 3 and the top deck, every 2.4 m: floor underfoot and space for a person.</summary>
    static int Upstairs(Transform ship, List<Vector3> spots)
    {
        if (ship == null || !UpperDecksOpen.Ready) { report.Append($"  upper decks not ready (ship {ship != null}, instance {UpperDecksOpen.Instance != null})\n"); return 0; }
        int n = 0, nothing = 0, offFloor = 0, crowded = 0; string eg = "";
        foreach (float floor in new[] { UpperDecksOpen.Floor2, UpperDecksOpen.Floor3, UpperDecksOpen.Top })
        for (float z = 9.2f; z < 64f; z += 2.4f)
        for (float x = -6f; x <= 6.01f; x += 1.5f)
        {
            var at = ship.TransformPoint(new Vector3(x, floor + 0.9f, z));
            if (!Physics.Raycast(at, Vector3.down, out var h, 1.1f, ~(1 << ProbeLayer), QueryTriggerInteraction.Ignore)) { nothing++; continue; }
            if (Mathf.Abs(ship.InverseTransformPoint(h.point).y - floor) > 0.08f) { offFloor++; continue; }
            var inWay = Physics.OverlapCapsule(h.point + Vector3.up * 0.45f, h.point + Vector3.up * 1.4f, 0.32f, ~(1 << ProbeLayer), QueryTriggerInteraction.Ignore);
            if (inWay.Length > 0) { crowded++; eg = inWay[0].name; continue; }
            spots.Add(h.point);
            n++;
        }
        report.Append($"  upper decks: {nothing} over nothing, {offFloor} on something else, {crowded} blocked (e.g. {eg})\n");
        return n;
    }

    static List<Vector3> Spots(Transform ship)
    {
        var tri = NavMesh.CalculateTriangulation();
        var cells = new Dictionary<Vector3Int, Vector3>();
        for (int i = 0; i + 2 < tri.indices.Length; i += 3)
        {
            Vector3 a = tri.vertices[tri.indices[i]], b = tri.vertices[tri.indices[i + 1]], c = tri.vertices[tri.indices[i + 2]];
            // Points spread over the triangle, so big floor triangles give more than their corners.
            for (int u = 0; u <= 4; u++)
            for (int v = 0; u + v <= 4; v++)
            {
                Vector3 p = a + (b - a) * (u / 4f) + (c - a) * (v / 4f);
                var l = ship != null ? ship.InverseTransformPoint(p) : p;
                var key = new Vector3Int(Mathf.FloorToInt(l.x / Grid), Mathf.FloorToInt(l.y / 1.2f), Mathf.FloorToInt(l.z / Grid));
                if (cells.ContainsKey(key)) continue;
                if (!NavMesh.SamplePosition(p, out var hit, 0.3f, NavMesh.AllAreas)) continue;
                cells[key] = hit.position;
            }
        }
        // Keep only spots a player can walk to from the boiler room floor (the NavMesh also has islands on wall tops).
        var start = cells.Values.OrderBy(p => (ship != null ? ship.InverseTransformPoint(p) : p).y).ThenBy(p => Vector3.Distance(p, ship != null ? ship.TransformPoint(new Vector3(0f, 0f, 6f)) : p)).First();
        var path = new NavMeshPath();
        int dropped = 0;
        var kept = new List<Vector3>();
        foreach (var p in cells.Values)
        {
            if (NavMesh.CalculatePath(start, p, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete) kept.Add(p);
            else dropped++;
        }
        report.Append($"  {dropped} NavMesh spots dropped: not reachable on foot (islands on wall tops and furniture)\n");
        return kept;
    }

    static void AddProbes(Transform ship)
    {
        probes.Clear();
        var scope = ship != null ? ship.root.GetComponentsInChildren<MeshFilter>(true) : Object.FindObjectsByType<MeshFilter>(FindObjectsSortMode.None);
        foreach (var mf in scope)
        {
            if (mf.sharedMesh == null) continue;
            var r = mf.GetComponent<MeshRenderer>();
            if (r == null || !r.enabled || !mf.gameObject.activeInHierarchy) continue;
            if (mf.GetComponentInParent<ICrewActor>() != null) continue;
            var go = new GameObject("__probe");
            go.layer = ProbeLayer;
            go.transform.SetParent(mf.transform, false);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = mf.sharedMesh;
            probes.Add(go);
        }
    }

    static void RemoveProbes()
    {
        foreach (var p in probes) if (p != null) Object.DestroyImmediate(p);
        probes.Clear();
    }

    /// <summary>The 3D view only (no HUD), 1280x720.</summary>
    static void Shoot(Camera cam, string path)
    {
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = null;
        RenderTexture.active = rt;
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        rt.Release();
        Object.DestroyImmediate(rt);
    }

    static void Finish(bool ok, string failure)
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        RemoveProbes();
        if (failure != null) report.Append($"  FAIL  {failure}\n");
        if (errors.Count > 0) report.Append($"  {errors.Count} errors:\n    " + string.Join("\n    ", errors.Distinct().Take(10)) + "\n");
        report.Append(ok ? "DONE\n" : "DID NOT FINISH CLEANLY\n");
        System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "report.txt"), report.ToString());
        Debug.Log(report.ToString());
        Time.timeScale = 1f;
        EditorSettings.enterPlayModeOptionsEnabled = savedEnabled;
        EditorSettings.enterPlayModeOptions = savedOptions;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 1);
    }
}
