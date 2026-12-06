using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Validates the UI Workbench headless and photographs each state. QA toolkit, Phase 1 check (and Phase 3's start).
///   Unity.exe -batchmode -projectPath . -executeMethod UIWorkbenchChecks.RunBatch     (no -quit: it exits itself)
/// Steps through the HUD with empty / start / extreme meters, one and two orders, an obeyed order, a bright background,
/// then the ending screen for all four endings. Any error or exception fails the run. Captures go outside Assets, to
/// QA_Captures/&lt;date&gt;_workbench/, with manifest.json and report.txt. Same capture method as EndingChecks and
/// OpeningChecks: the camera renders into a texture with overlay canvases switched to camera space for the shot.
/// Batch timing is not real time: captures prove layout and state, never smoothness.
/// </summary>
public static class UIWorkbenchChecks
{
    [System.Serializable] class Entry
    {
        public string scene, screen, state, resolution, path, meters, background, orders;
        public float secondsAfterTrigger;
    }
    [System.Serializable] class Manifest { public string createdAt, unityVersion, note; public List<Entry> captures = new List<Entry>(); }

    class Step
    {
        public string state;
        public System.Action act;
        public float wait;          // real seconds to wait after act before the capture
        public Vector2Int[] sizes;  // resolutions to capture
    }

    static readonly Vector2Int FullHd = new Vector2Int(1920, 1080);
    static readonly Vector2Int Hd = new Vector2Int(1280, 720);
    static readonly Vector2Int UltraWide = new Vector2Int(2560, 1080);
    static readonly Vector2Int FourThree = new Vector2Int(1280, 960);

    static readonly StringBuilder report = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static readonly Manifest manifest = new Manifest();
    static List<Step> steps;
    static int index;
    static bool acted, ok;
    static float actedAt, started;
    static string outDir;
    static bool savedEnabled;
    static EnterPlayModeOptions savedOptions;

    public static void RunBatch()
    {
        report.Clear().Append("[UI Workbench checks]\n");
        errors.Clear();
        manifest.captures.Clear();
        ok = true;
        index = 0;
        acted = false;
        if (!System.IO.File.Exists(UIWorkbenchBuilder.ScenePath)) UIWorkbenchBuilder.Build();
        outDir = System.IO.Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_workbench");
        System.IO.Directory.CreateDirectory(outDir);
        savedEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        savedOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        EditorSceneManager.OpenScene(UIWorkbenchBuilder.ScenePath, OpenSceneMode.Single);
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
        started = Time.realtimeSinceStartup;
        EditorApplication.EnterPlaymode();
    }

    static List<Step> BuildSteps()
    {
        var wb = UIWorkbench.Instance;
        var all = new[] { FullHd, Hd, UltraWide, FourThree };
        var one = new[] { FullHd };
        var list = new List<Step>
        {
            new Step { state = "meters-empty", act = () => { wb.FreezeTimers = true; wb.ApplyPreset("empty"); }, wait = 1.2f, sizes = one },
            new Step { state = "meters-start", act = () => wb.ApplyPreset("start"), wait = 1.2f, sizes = one },
            new Step { state = "meters-extreme", act = () => wb.ApplyPreset("extreme"), wait = 1.2f, sizes = one },
            new Step { state = "order01-issued", act = () => { wb.ApplyPreset("start"); wb.IssueOrder(1); }, wait = 1.5f, sizes = one },
            new Step { state = "two-orders", act = () => wb.IssueOrder(7), wait = 1.5f, sizes = all },
            new Step { state = "order01-obeyed", act = () => wb.ResolveOldest(Choice.Obey), wait = 0.5f, sizes = one },
            new Step { state = "two-orders-bright-bg", act = () => { wb.IssueOrder(9); wb.SetBackground(1); }, wait = 1.5f, sizes = one },
        };
        foreach (Ending e in System.Enum.GetValues(typeof(Ending)))
        {
            var ending = e;
            list.Add(new Step
            {
                state = "results-" + ending,
                act = () => { wb.SetBackground(0); wb.ShowResults(ending); },
                wait = 2f,
                sizes = ending == Ending.ManySaved ? all : one,
            });
        }
        return list;
    }

    static void OnLog(string message, string stack, LogType type)
    {
        if (stack != null && stack.Contains("UnityEditor.Search")) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
            errors.Add($"{type}: {message.Split('\n')[0]}");
    }

    static void Check(bool pass, string what)
    {
        ok &= pass;
        report.Append($"  {(pass ? "PASS" : "FAIL")}  {what}\n");
    }

    static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (!EditorApplication.isPlaying)
        {
            if (now - started > 120f) { Check(false, "Play mode never started"); Finish(); }
            return;
        }
        var wb = UIWorkbench.Instance;
        if (steps == null)
        {
            if (wb == null) { if (now - started > 60f) { Check(false, "the workbench never appeared"); Finish(); } return; }
            Check(true, "the workbench starts in its own scene");
            Check(Object.FindAnyObjectByType<HUD>() != null, "it spawns the production HUD prefab");
            Check(MeterSystem.Instance != null, "it runs the real MeterSystem");
            Check(wb.Orders.Length == 12, $"it loads the 12 real orders ({wb.Orders.Length})");
            Check(Object.FindAnyObjectByType<GameManager>() == null && Object.FindAnyObjectByType<AudioManager>() == null,
                "no gameplay systems spawned (no GameManager, no AudioManager)");
            steps = BuildSteps();
        }
        if (index >= steps.Count) { Finish(); return; }

        var step = steps[index];
        if (!acted)
        {
            try { step.act(); }
            catch (System.Exception ex) { errors.Add($"Exception in step {step.state}: {ex.Message}"); }
            acted = true;
            actedAt = now;
            return;
        }
        if (now - actedAt < step.wait) return;

        foreach (var size in step.sizes) Capture(step, size, now - actedAt);
        StateChecks(step.state, wb);
        index++;
        acted = false;
    }

    static void StateChecks(string state, UIWorkbench wb)
    {
        var m = MeterSystem.Instance;
        switch (state)
        {
            case "meters-empty": Check(m.CaptainTrust == 0 && m.ShipSafety == 0 && m.CrewTrust == 0, "empty preset sets every meter to 0"); break;
            case "meters-extreme": Check(m.CaptainTrust == 100 && m.ShipSafety == 100 && m.CrewTrust == 100, "extreme preset sets every meter to 100"); break;
            case "two-orders": Check(wb.Active.Count == 2, $"two orders open ({wb.Active.Count})"); break;
            case "order01-obeyed": Check(wb.Active.Count == 1 && RunRecord.Choices.Count == 1, "obeying closes the order and records the choice"); break;
            default:
                if (state.StartsWith("results-"))
                    Check(Object.FindAnyObjectByType<ResultsScreen>() != null && wb.Current == UIWorkbench.Screen.Results, $"{state}: the ending screen is up");
                break;
        }
    }

    static void Capture(Step step, Vector2Int size, float after)
    {
        var cam = Camera.main;
        if (cam == null) { Check(false, "no camera to capture with"); return; }
        var wb = UIWorkbench.Instance;
        string screen = wb.Current == UIWorkbench.Screen.Results ? "results" : "hud";
        string file = $"UI_Workbench__{screen}__{step.state}__{size.x}x{size.y}.png";

        var rt = new RenderTexture(size.x, size.y, 24);
        var target = cam.targetTexture;
        cam.targetTexture = rt; // first, so camera-space canvases lay out at this resolution
        var canvases = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
            .Where(cv => cv.isRootCanvas && cv.isActiveAndEnabled && cv.renderMode == RenderMode.ScreenSpaceOverlay).ToList();
        foreach (var cv in canvases) { cv.renderMode = RenderMode.ScreenSpaceCamera; cv.worldCamera = cam; cv.planeDistance = cam.nearClipPlane + 0.05f; }
        Canvas.ForceUpdateCanvases();
        cam.Render();
        // Second pass: the first one makes legacy Text request its glyphs at this resolution's size; the font atlas
        // rebuilds, and this render uses the sharp glyphs instead of ones made for the small batch-mode window.
        Canvas.ForceUpdateCanvases();
        cam.Render();
        cam.targetTexture = target;
        foreach (var cv in canvases) cv.renderMode = RenderMode.ScreenSpaceOverlay;

        RenderTexture.active = rt;
        var tex = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        string path = System.IO.Path.Combine(outDir, file);
        System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        rt.Release();
        Object.DestroyImmediate(rt);

        var m = MeterSystem.Instance;
        manifest.captures.Add(new Entry
        {
            scene = "UI_Workbench",
            screen = screen,
            state = step.state,
            resolution = $"{size.x}x{size.y}",
            path = path.Replace('\\', '/'),
            meters = m != null ? $"captain {m.CaptainTrust}, safety {m.ShipSafety}, crew {m.CrewTrust} ({wb.MeterPresetName})" : "",
            background = UIWorkbench.BackgroundNames[wb.Background],
            orders = string.Join(", ", wb.Active.Select(o => "#" + o.Number)),
            secondsAfterTrigger = after,
        });
    }

    static void Finish()
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        Check(errors.Count == 0, errors.Count == 0 ? "no errors or exceptions" : $"{errors.Count} errors:\n    " + string.Join("\n    ", errors.Distinct().Take(20)));
        report.Append($"  {manifest.captures.Count} captures in {outDir}\n");
        report.Append(ok ? "ALL PASS\n" : "SOME CHECKS FAILED\n");

        manifest.createdAt = System.DateTime.Now.ToString("s");
        manifest.unityVersion = Application.unityVersion;
        manifest.note = $"Batch-mode captures (batch screen {Screen.width}x{Screen.height}): layout and state only. " +
                        "Timing here is not real-time and says nothing about smoothness.";
        if (outDir != null)
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "manifest.json"), JsonUtility.ToJson(manifest, true));
            System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "report.txt"), report.ToString());
        }
        Debug.Log(report.ToString());

        steps = null;
        EditorSettings.enterPlayModeOptionsEnabled = savedEnabled;
        EditorSettings.enterPlayModeOptions = savedOptions;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 1);
    }
}
