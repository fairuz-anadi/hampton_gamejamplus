using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>
/// The mentor's second round, checked from a player's seat. QA toolkit.
///   Unity.exe -batchmode -projectPath . -executeMethod FeedbackPlay.RunBatch      (no -quit: it exits itself)
/// - Light behind Arthur: with the day held still and the crew invisible, a fixed camera watches the boiler room floor
///   while the game camera turns right round the player at three tilts, from three spots. Nothing on the floor should
///   get brighter or darker just because the camera turned.
/// - Photos from the game camera: the boiler, both books at rest, the flashing lamp's pointer from the boiler, the
///   corridor and the bridge.
/// - Windows glow by emission: no real light hangs on any of them.
/// Writes QA_Captures/feedback/report.txt and photos; -tag NAME prefixes them (before/after runs).
/// </summary>
public static class FeedbackPlay
{
    const string Out = "QA_Captures/feedback";
    static readonly StringBuilder report = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static string tag = "";
    static bool ok = true, loaded, savedEnabled;
    static EnterPlayModeOptions savedOptions;
    static int step, spot, pose, shot;
    static float at, startReal;
    static Camera eye;
    static float[] lo, hi;
    static string[] loPose, hiPose;
    static Keyboard kb;

    static readonly Vector3[] BoilerSpots = { new Vector3(0.8f, 0.05f, 5f), new Vector3(-2.6f, 0.05f, 4.2f), new Vector3(2.4f, 0.05f, 6.4f) };
    static readonly float[] Tilts = { -14f, 8f, 30f };
    const int Cols = 12, Rows = 8;

    static readonly (string name, Vector3 at, float yaw, float tilt)[] Shots =
    {
        ("boiler_a", new Vector3(0.6f, 0.05f, 5.2f), 250f, 8f), ("boiler_b", new Vector3(0.6f, 0.05f, 5.2f), 215f, 20f), ("boiler_c", new Vector3(-2.6f, 0.05f, 4.4f), 20f, 8f),
        ("log_at_rest", new Vector3(-0.9f, 0.05f, 67.2f), 330f, 8f), ("log_from_behind", new Vector3(-1.5f, 0.05f, 66.4f), 0f, 4f),
        ("list_at_rest", new Vector3(-2.6f, 0.05f, 60f), 270f, 4f),
        ("lamp_from_boiler", new Vector3(0f, 0.05f, 6.4f), 180f, 4f), ("lamp_from_corridor", new Vector3(0f, 0.05f, 14f), 0f, 0f),
        ("lamp_from_bridge", new Vector3(1.5f, 0.05f, 66.4f), 0f, -4f), ("lamp_near", new Vector3(0f, 0.05f, 71f), 0f, -4f),
    };

    public static void RunBatch()
    {
        var args = System.Environment.GetCommandLineArgs();
        int i = System.Array.IndexOf(args, "-tag");
        tag = i >= 0 ? args[i + 1] + "_" : "";
        System.IO.Directory.CreateDirectory(Out);
        report.Append("[Feedback checks]\n");
        savedEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        savedOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        Application.logMessageReceived += (m, stack, type) =>
        {
            if (stack != null && stack.Contains("UnityEditor.Search")) return;
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors.Add($"{type}: {m.Split('\n')[0]}");
        };
        EditorApplication.update += Tick;
        startReal = (float)EditorApplication.timeSinceStartup;
        EditorApplication.EnterPlaymode();
    }

    static void Check(bool pass, string what) { ok &= pass; report.Append($"  {(pass ? "PASS" : "FAIL")}  {what}\n"); }
    static float In => Time.realtimeSinceStartup - at;
    static void Go(int s) { step = s; at = Time.realtimeSinceStartup; }

    static void Aim(AutoFollowCamera f, float yaw, float tilt)
    {
        foreach (var (n, v) in new[] { ("yaw", yaw), ("lookYaw", yaw), ("tilt", tilt), ("lookPitch", tilt) })
            typeof(AutoFollowCamera).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(f, v);
    }

    static void Tick()
    {
        if ((float)EditorApplication.timeSinceStartup - startReal > 560f) { Check(false, "timed out at step " + step); Finish(); return; }
        if (!EditorApplication.isPlaying) return;
        if (!loaded)
        {
            if (GameManager.Instance == null) return;
            loaded = true;
            kb = InputSystem.AddDevice<Keyboard>("FeedbackKeyboard");
            PlayerSlots.Clear();
            PlayerSlots.Join(kb);
            SceneManager.LoadScene("Ship");
            Go(0);
            return;
        }
        var player = Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None).FirstOrDefault();
        var follow = Camera.main != null ? Camera.main.GetComponent<AutoFollowCamera>() : null;
        var mood = Object.FindAnyObjectByType<PartMood>();
        if (player == null || follow == null || mood == null) return;
        if (IntroCard.IsShowing) { IntroCard.Instance.Dismiss(); return; }
        if (ChoiceFeedback.IsShowing) { ChoiceFeedback.Dismiss(); return; }
        var ship = mood.transform;
        var mover = player.GetComponent<ThirdPersonMover>();

        switch (step)
        {
            case 0: // settle, then hold the day and the fire still
                if (In < 6f) return;
                var near = Object.FindObjectsByType<Light>(FindObjectsSortMode.None).Where(l => l.enabled && l.type == LightType.Point && l.intensity > 0.01f).ToList();
                report.Append($"  {near.Count} real point lights on in the whole ship; reaching the boiler floor: " +
                    string.Join(", ", near.Where(l => Vector3.Distance(l.transform.position, ship.TransformPoint(new Vector3(0f, 0f, 5f))) < l.range).Select(l => $"{l.name} (shadows {l.shadows})")) + "\n");
                report.Append($"  Quality level {QualitySettings.names[QualitySettings.GetQualityLevel()]}, near plane {Camera.main.nearClipPlane}\n");
                int windows = 0, lit = 0, glow = 0;
                foreach (var r in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (r.name != "Window" && r.name != "GableWindow" && r.name != "Porthole") continue;
                    windows++;
                    if (r.GetComponentInChildren<Light>(true) != null) lit++;
                    if (r.sharedMaterial != null && r.sharedMaterial.IsKeywordEnabled("_EMISSION") || r.sharedMaterial.HasProperty("_EmissionColor") && r.sharedMaterial.GetColor("_EmissionColor").maxColorComponent > 0.5f) glow++;
                }
                Check(windows > 0 && lit == 0 && glow == windows, $"{windows} windows, portholes and roof gable windows: {glow} glow by emission, {lit} carry a real light");
                ship.GetComponentInChildren<DayNightCycle>().enabled = false;
                foreach (var f in Object.FindObjectsByType<FireFlicker>(FindObjectsSortMode.None)) f.enabled = false;
                foreach (var f in Object.FindObjectsByType<FurnaceFlames>(FindObjectsSortMode.None)) f.enabled = false;
                // Props hidden for the camera aren't light: off while the floor is measured, so only lighting counts.
                Object.FindAnyObjectByType<CameraPropFade>().enabled = false;
                eye = new GameObject("FloorEye").AddComponent<Camera>();
                eye.enabled = false;
                eye.transform.SetPositionAndRotation(ship.TransformPoint(new Vector3(0f, 6f, 5f)), ship.rotation * Quaternion.Euler(90f, 0f, 0f));
                eye.orthographic = true; eye.orthographicSize = 2.6f; eye.nearClipPlane = 0.1f; eye.farClipPlane = 8f;
                eye.aspect = 10f / 5.2f;
                spot = pose = 0;
                Go(1);
                return;
            case 1:
                if (pose == 0 && lo == null)
                {
                    lo = Enumerable.Repeat(float.MaxValue, Cols * Rows).ToArray(); hi = new float[Cols * Rows];
                    loPose = new string[Cols * Rows]; hiPose = new string[Cols * Rows];
                    mover.Teleport(ship.TransformPoint(BoilerSpots[spot]), 180f);
                    follow.SnapToTarget();
                }
                HideCrew(true);
                float yaw = pose % 12 * 30f, tilt = Tilts[pose / 12];
                Aim(follow, yaw, tilt);
                if (In < (pose == 0 ? 4f : 0.9f)) return;
                Measure($"heading {yaw:0} tilt {tilt:0}");
                at = Time.realtimeSinceStartup;
                if (++pose < 12 * Tilts.Length) return;
                {
                    int worst = Enumerable.Range(0, lo.Length).OrderByDescending(k => hi[k] - lo[k]).First();
                    int jumps = Enumerable.Range(0, lo.Length).Count(k => hi[k] - lo[k] > 0.04f);
                    Check(jumps == 0, $"Boiler spot {spot + 1}: turning the camera changes the light on {jumps} of {lo.Length} floor patches " +
                        $"(worst {lo[worst]:0.000} at {loPose[worst]} -> {hi[worst]:0.000} at {hiPose[worst]})");
                }
                lo = null; pose = 0;
                if (++spot < BoilerSpots.Length) return;
                HideCrew(false);
                Object.FindAnyObjectByType<CameraPropFade>().enabled = true;
                shot = -1;
                Go(2);
                return;
            case 2: // the lamp job on offer, then the photos
            {
                var sj = Object.FindAnyObjectByType<SideJobs>();
                var bf = BindingFlags.NonPublic | BindingFlags.Instance;
                if (sj == null || !(bool)typeof(SideJobs).GetField("built", bf).GetValue(sj)) return;
                typeof(SideJobs).GetField("offering", bf).SetValue(sj, true);
                var code = (string)typeof(SideJobs).GetField("lampCode", bf).GetValue(sj);
                foreach (var j in (System.Collections.IList)typeof(SideJobs).GetField("jobs", bf).GetValue(sj))
                    if ((string)j.GetType().GetField("Code").GetValue(j) != code) j.GetType().GetField("Done").SetValue(j, true);
                Go(3);
                return;
            }
            case 3:
                if (shot < 0) { shot = 0; mover.Teleport(ship.TransformPoint(Shots[0].at), Shots[0].yaw); follow.SnapToTarget(); at = Time.realtimeSinceStartup; return; }
                Aim(follow, Shots[shot].yaw, Shots[shot].tilt);
                if (In < 2.2f) return;
                Photo(Shots[shot].name);
                if (++shot < Shots.Length)
                {
                    mover.Teleport(ship.TransformPoint(Shots[shot].at), Shots[shot].yaw); follow.SnapToTarget();
                    at = Time.realtimeSinceStartup;
                    return;
                }
                foreach (var item in Object.FindObjectsByType<CarryItem>(FindObjectsSortMode.None))
                {
                    var p = item.transform.position;
                    float gap = Physics.Raycast(p + Vector3.up * 0.3f, Vector3.down, out var h, 3f, ~0, QueryTriggerInteraction.Ignore) ? p.y - 0.0175f - h.point.y : 99f;
                    Check(Mathf.Abs(gap) < 0.03f, $"{item.name} lies on {(h.collider != null ? h.collider.name : "nothing")} ({gap * 100f:0.0} cm of air under it)");
                    bool nav = UnityEngine.AI.NavMesh.SamplePosition(new Vector3(p.x, 0.05f, p.z), out var nh, 2f, UnityEngine.AI.NavMesh.AllAreas);
                    var d = nh.position - p; d.y = 0f;
                    Check(nav && d.magnitude < 1.1f, $"{item.name}: crew can stand {d.magnitude:0.00} m from it (bots reach 1.2 m)");
                }
                Check(errors.Count == 0, errors.Count == 0 ? "No errors logged" : string.Join(" | ", errors.Distinct().Take(6)));
                Finish();
                return;
        }
    }

    static void HideCrew(bool hide)
    {
        foreach (var c in CrewRegistry.All)
            if (c is Component comp) foreach (var r in comp.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = hide;
        foreach (var cc in Object.FindObjectsByType<CaptainOnDeck>(FindObjectsSortMode.None)) foreach (var r in cc.GetComponentsInChildren<Renderer>(true)) r.forceRenderingOff = hide;
    }

    static void Measure(string name)
    {
        const int W = 240, H = 128;
        var rt = new RenderTexture(W, H, 24);
        eye.targetTexture = rt;
        eye.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        if (pose == 0) System.IO.File.WriteAllBytes($"{Out}/{tag}floor{spot + 1}.png", tex.EncodeToPNG());
        var px = tex.GetPixels();
        for (int c = 0; c < Cols; c++)
        for (int r = 0; r < Rows; r++)
        {
            float sum = 0f; int n = 0;
            for (int y = r * H / Rows; y < (r + 1) * H / Rows; y++)
            for (int x = c * W / Cols; x < (c + 1) * W / Cols; x++) { sum += px[y * W + x].grayscale; n++; }
            float v = sum / n; int k = r * Cols + c;
            if (v < lo[k]) { lo[k] = v; loPose[k] = name; }
            if (v > hi[k]) { hi[k] = v; hiPose[k] = name; }
        }
        eye.targetTexture = null;
        Object.DestroyImmediate(tex); rt.Release(); Object.DestroyImmediate(rt);
    }

    static void Photo(string name)
    {
        var cam = Camera.main;
        var overlays = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToList();
        foreach (var c in overlays) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = cam; c.planeDistance = cam.nearClipPlane + 0.05f; }
        Canvas.ForceUpdateCanvases();
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes($"{Out}/{tag}{name}.png", tex.EncodeToPNG());
        cam.targetTexture = null;
        Object.DestroyImmediate(tex); rt.Release(); Object.DestroyImmediate(rt);
        foreach (var c in overlays) c.renderMode = RenderMode.ScreenSpaceOverlay;
    }

    static void Finish()
    {
        EditorApplication.update -= Tick;
        report.Append(ok ? "ALL PASSED" : "SOME CHECKS FAILED");
        System.IO.File.WriteAllText($"{Out}/{tag}report.txt", report.ToString());
        Debug.Log(report.ToString());
        EditorSettings.enterPlayModeOptionsEnabled = savedEnabled;
        EditorSettings.enterPlayModeOptions = savedOptions;
        EditorApplication.ExitPlaymode();
        EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 1);
    }
}
