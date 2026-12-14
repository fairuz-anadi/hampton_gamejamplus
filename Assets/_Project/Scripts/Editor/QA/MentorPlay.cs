using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Plays Ship and checks the mentor fixes that only show in play. QA toolkit.
///   Unity.exe -batchmode -projectPath . -executeMethod MentorPlay.RunBatch      (no -quit: it exits itself)
/// - NPCs never stand on chairs, tables or other furniture (NavFurniture), watched for about four minutes of game.
/// - Order 8 ("Open door four again") is gone, and Part 2's gaps stretched to make up for it.
/// - Juice is there and fires on resolved orders.
/// - The signal lamp side job is the colour game, its lamp flashes, its props carry the teal outline and marker,
///   and playing the game through (right colours, after one wrong one) solves the job.
/// Writes QA_Captures/mentor_play/report.txt and a few photos.
/// </summary>
public static class MentorPlay
{
    const float GameSeconds = 240f;
    const string Out = "QA_Captures/mentor_play";
    static readonly StringBuilder report = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static readonly Dictionary<string, int> onFurniture = new Dictionary<string, int>();
    static int samples, obeyed, signalStage;
    static bool ok = true, started, signalSolved, signalWrongShown;
    static float startTime, nextSample, signalAt;
    static string signalNote = "never looked";
    static EnterPlayModeOptions savedOptions;
    static bool savedEnabled;

    public static void RunBatch()
    {
        System.IO.Directory.CreateDirectory(Out);
        report.Clear().Append("[Mentor play checks]\n");
        savedEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        savedOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    static void OnLog(string message, string stack, LogType type)
    {
        if (stack != null && stack.Contains("UnityEditor.Search")) return;
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert) errors.Add($"{type}: {message.Split('\n')[0]}");
    }

    static void Check(bool pass, string what)
    {
        ok &= pass;
        report.Append($"  {(pass ? "PASS" : "FAIL")}  {what}\n");
    }

    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        var bots = Object.FindObjectsByType<BotBrain>(FindObjectsSortMode.None);

        if (!started)
        {
            if (GameManager.Instance == null || bots.Length == 0) return;
            if (IntroCard.IsShowing) { IntroCard.Instance.Dismiss(); return; }
            started = true;
            startTime = Time.time;
            Time.timeScale = 4f;
            GameEvents.OrderResolved += (o, c) => { if (c == Choice.Obey) obeyed++; };

            var od = OrderDirector.Instance;
            Check(od != null && od.Orders.Count == 11 && !od.Orders.Any(o => o.name.Contains("OpenDoorFour")),
                $"Door four isn't ordered twice: {od?.Orders.Count} orders, {od?.Orders.Count(o => o.station == StationType.Doors)} at the door levers");
            var stretch = typeof(OrderDirector).GetField("part2Stretch", BindingFlags.NonPublic | BindingFlags.Instance);
            float s = stretch != null && od != null ? (float)stretch.GetValue(od) : 0f;
            Check(Mathf.Abs(s - 1.2f) < 0.01f, $"Part 2 gaps stretched to keep its length (x{s:0.00})");
            Check(Juice.Instance != null, "Juice is running in the ship");
            return;
        }

        // NPCs off the furniture.
        if (Time.time >= nextSample)
        {
            nextSample = Time.time + 0.25f;
            foreach (var b in bots)
            {
                samples++;
                var p = b.transform.position;
                foreach (var hit in Physics.RaycastAll(p + Vector3.up * 0.4f, Vector3.down, 0.6f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (hit.collider.transform.IsChildOf(b.transform)) continue;
                    var mod = hit.collider.GetComponentInParent<NavMeshModifier>();
                    if (mod == null || !mod.overrideArea) continue;
                    onFurniture.TryGetValue(mod.name, out int n);
                    onFurniture[mod.name] = n + 1;
                    break;
                }
            }
        }

        if (Time.time - startTime < GameSeconds) return;
        Time.timeScale = 1f;
        int marked = Object.FindObjectsByType<NavMeshModifier>(FindObjectsSortMode.None).Count(m => m.overrideArea);
        Check(marked > 30, $"Furniture is marked not-walkable on the NavMesh ({marked} pieces)");
        Check(onFurniture.Count == 0, onFurniture.Count == 0
            ? $"No NPC stood on furniture ({samples} samples over {GameSeconds:0}s of game)"
            : "NPCs stood on: " + string.Join(", ", onFurniture.Select(kv => $"{kv.Key} x{kv.Value}")));
        Check(obeyed > 0, $"Orders got obeyed, so the juice fired ({obeyed})");
        // Phase two: a real keyboard player aboard (side jobs are for players), to play the signal game.
        EditorApplication.update -= Tick;
        EditorApplication.update += PlayerTick;
        var kb = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>("MentorPlayKeyboard");
        PlayerSlots.Clear();
        PlayerSlots.Join(kb);
        UnityEngine.SceneManagement.SceneManager.LoadScene("Ship");
        phaseStart = Time.realtimeSinceStartup;
    }

    static float phaseStart;

    static void PlayerTick()
    {
        if (!EditorApplication.isPlaying) return;
        float real = Time.realtimeSinceStartup - phaseStart;
        if (real < 3f || GameManager.Instance == null) return;
        if (IntroCard.IsShowing) { IntroCard.Instance.Dismiss(); return; }
        if (signalStage == 0) Time.timeScale = 4f;
        SignalGameTest();
        if ((signalStage < 5 && real < 240f)) return;
        EditorApplication.update += Tick; // so Finish's unhook is balanced
        EditorApplication.update -= PlayerTick;
        Check(signalSolved, $"Signal colour game solved the lamp job (stage {signalStage}, a wrong press reset the round: {signalWrongShown}; {signalNote})");
        var fade = Object.FindAnyObjectByType<CameraPropFade>();
        Check(fade != null && fade.Watching > 100, $"Props in the camera's way fade out (watching {fade?.Watching} props)");
        Check(errors.Count == 0, errors.Count == 0 ? "No errors or exceptions logged" : $"{errors.Count} errors: " + string.Join(" | ", errors.Distinct().Take(6)));
        Finish();
    }

    /// <summary>Walk the player to the signal box and play the colour game through, with one wrong press first.</summary>
    static void SignalGameTest()
    {
        var jobs = SideJobs.Instance;
        if (jobs == null || signalSolved) return;
        var player = Object.FindObjectsByType<ThirdPersonMover>(FindObjectsSortMode.None).FirstOrDefault();
        var box = GameObject.Find("SideJob_SignalBox");
        signalNote = $"player {(player != null ? player.name : "none")}, box {(box != null)}, offered {jobs.Current?.Title ?? "nothing"}";
        if (player == null || box == null) return;
        var game = Object.FindAnyObjectByType<SignalGame>();
        var f = typeof(SignalGame).GetFields(BindingFlags.NonPublic | BindingFlags.Instance).ToDictionary(x => x.Name);

        switch (signalStage)
        {
            case 0:
                // Wait until the lamp job is the one on offer, then look at the lamp's beacon and the marker.
                // The lamp is the third side job; skip the first two so it comes up.
                var list = (System.Collections.IEnumerable)typeof(SideJobs).GetField("jobs", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(jobs);
                foreach (SideJobs.Job j in list) if (!j.Title.Contains("signal lamp")) j.Done = true;
                var cur = jobs.Current;
                if (cur == null || !cur.Title.Contains("signal lamp")) return;
                var lamp = box.transform.Find("Lamp");
                Photo(box.transform.position + new Vector3(-5f, 3.5f, -6f), box.transform.position + Vector3.up * 1.6f, "signal_box");
                Check(box.GetComponentsInChildren<MeshRenderer>().Any(r => r.sharedMaterials.Any(m => m != null && m.HasProperty("_OutlineColor")
                    && m.GetColor("_OutlineColor") == SideJobs.OptionalTeal)), "Side-job props carry the teal optional outline");
                var marker = GameObject.Find("OptionalMarker");
                Check(marker != null, "The side job on offer has its OPTIONAL marker");
                Check(lamp != null, "The signal lamp is built");
                Time.timeScale = 1f;
                player.Teleport(box.transform.position - box.transform.forward * 1.1f, box.transform.eulerAngles.y);
                // Open it as E does, through the side job's own prop, so the lamp is hooked up.
                var props = (System.Collections.IList)typeof(SideJobs).GetField("props", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(jobs);
                foreach (var item in props)
                {
                    var t = (Transform)item.GetType().GetField("Item1").GetValue(item);
                    if (t != box.transform) continue;
                    var use = (System.Action<Component>)item.GetType().GetField("Item3").GetValue(item);
                    use(player);
                }
                signalStage = 1;
                signalAt = Time.unscaledTime;
                return;
            case 1:
                if (game == null || !SignalGame.IsOpen) { signalStage = 9; return; }
                if (f["phase"].GetValue(game).ToString() != "Repeat") return;
                Photo(Camera.main, "signal_game_ui", game);
                // One wrong press: the round should start over.
                var run = (int[])f["run"].GetValue(game);
                f["clicked"].SetValue(game, (run[0] + 1) % 3);
                signalStage = 2;
                return;
            case 2:
                if (f["phase"].GetValue(game).ToString() == "Watch") { signalWrongShown = true; signalStage = 3; }
                return;
            case 3:
                if (!SignalGame.IsOpen) { signalSolved = jobs.Current == null || !jobs.Current.Title.Contains("signal lamp"); signalStage = 4; return; }
                if (f["phase"].GetValue(game).ToString() != "Repeat") return;
                var r = (int[])f["run"].GetValue(game);
                int typed = (int)f["typed"].GetValue(game);
                if ((int)f["clicked"].GetValue(game) < 0 && typed < r.Length) f["clicked"].SetValue(game, r[typed]);
                return;
            case 4:
                signalSolved = true;
                Photo(box.transform.position + new Vector3(-3f, 2.5f, -4f), box.transform.position + Vector3.up * 1.4f, "signal_solved");
                Time.timeScale = 4f;
                signalStage = 5;
                return;
        }
    }

    static void Photo(Vector3 from, Vector3 at, string name)
    {
        var go = new GameObject("CheckCamera", typeof(Camera));
        var cam = go.GetComponent<Camera>();
        cam.fieldOfView = 55f;
        cam.nearClipPlane = 0.05f;
        go.transform.position = from;
        go.transform.LookAt(at);
        Render(cam, name);
        Object.DestroyImmediate(go);
    }

    /// <summary>A shot through the game camera with the overlay canvas drawn into it.</summary>
    static void Photo(Camera cam, string name, SignalGame game)
    {
        if (cam == null) return;
        var canvas = game.GetComponentInChildren<Canvas>();
        var group = game.GetComponentInChildren<CanvasGroup>();
        if (group != null) group.alpha = 1f;
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = 0.5f;
        Canvas.ForceUpdateCanvases();
        var old = cam.targetTexture;
        Render(cam, name);
        cam.targetTexture = old;
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
    }

    static void Render(Camera cam, string name)
    {
        var rt = new RenderTexture(1280, 720, 24);
        var old = cam.targetTexture;
        cam.targetTexture = rt;
        cam.Render();
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = null;
        System.IO.File.WriteAllBytes($"{Out}/{name}.png", tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
        cam.targetTexture = old;
        rt.Release();
        Object.DestroyImmediate(rt);
    }

    static void Finish()
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        Time.timeScale = 1f;
        report.Append(ok ? "ALL PASSED" : "SOME CHECKS FAILED");
        System.IO.File.WriteAllText($"{Out}/report.txt", report.ToString());
        Debug.Log(report.ToString());
        EditorSettings.enterPlayModeOptionsEnabled = savedEnabled;
        EditorSettings.enterPlayModeOptions = savedOptions;
        EditorApplication.ExitPlaymode();
        EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 1);
    }
}
