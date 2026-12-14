using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

/// <summary>
/// Plays a carry order the way a judge would (mentor playtest: the Captain's log at the wheel was missed with two
/// tasks on). QA toolkit.
///   Unity.exe -batchmode -projectPath . -executeMethod CarryPlay.RunBatch      (no -quit: it exits itself)
/// With a keyboard player aboard, hands them the passenger list order and checks: the item glows and calls, the
/// prompt by it says "Pick up ...", E picks it up, the prompt then names the desk, E at the desk doesn't drop it,
/// standing there delivers it and the order is obeyed. Then the same for the Captain's log at the wheel, while the
/// wheel's own prompt would compete. Photos to QA_Captures/carry_play.
/// </summary>
public static class CarryPlay
{
    const string Out = "QA_Captures/carry_play";
    static readonly StringBuilder report = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static bool ok = true, loaded, heldSeen;
    static int step, round;
    static float stepAt, startReal;
    static Keyboard kb;
    static ActiveOrder order;
    static Choice? result;
    static EnterPlayModeOptions savedOptions;
    static bool savedEnabled;
    static readonly string[] Orders = { "02_PassengerList", "10_CaptainsLog" };

    public static void RunBatch()
    {
        System.IO.Directory.CreateDirectory(Out);
        report.Clear().Append("[Carry play checks]\n");
        savedEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        savedOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        Application.logMessageReceived += OnLog;
        EditorApplication.update += Tick;
        startReal = (float)EditorApplication.timeSinceStartup;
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

    static void Press(bool down)
    {
        InputSystem.QueueStateEvent(kb, down ? new KeyboardState(Key.E) : new KeyboardState());
        InputSystem.Update();
    }

    static void Next() { step++; stepAt = Time.realtimeSinceStartup; }
    static float InStep => Time.realtimeSinceStartup - stepAt;

    static void Tick()
    {
        if ((float)EditorApplication.timeSinceStartup - startReal > 400f) { Check(false, $"timed out at round {round} step {step}"); Finish(); return; }
        if (!EditorApplication.isPlaying) return;
        if (!loaded)
        {
            if (GameManager.Instance == null) return;
            loaded = true;
            // Batch mode has no focused window: let the test keyboard through anyway (in memory only, not saved).
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            kb = InputSystem.AddDevice<Keyboard>("CarryPlayKeyboard");
            PlayerSlots.Clear();
            PlayerSlots.Join(kb);
            SceneManager.LoadScene("Ship");
            stepAt = Time.realtimeSinceStartup;
            return;
        }
        var player = Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None).FirstOrDefault();
        var od = OrderDirector.Instance;
        if (player == null || od == null || InStep < 0.2f) return;
        var it = player.GetComponent<Interactor>();
        var mover = player.GetComponent<ThirdPersonMover>();
        var data = od.Orders.FirstOrDefault(o => o.name == Orders[round]);
        var item = Object.FindObjectsByType<CarryItem>(FindObjectsSortMode.None).FirstOrDefault(c => c.Order == data);
        string tag = data != null ? data.name : Orders[round];

        // The card after an order (what it did to the meters) pauses until it's closed, as a player would.
        if (ChoiceFeedback.IsShowing) { ChoiceFeedback.Dismiss(); return; }

        switch (step)
        {
            case 0: // settle, then clear the board and hand the player this order
                if (IntroCard.IsShowing) { IntroCard.Instance.Dismiss(); return; }
                if (InStep < 4f) return;
                if (data == null || item == null) { Check(false, $"{tag}: order and its item exist"); Finish(); return; }
                typeof(OrderDirector).GetField("running", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(od, false);
                var active = (List<ActiveOrder>)typeof(OrderDirector).GetField("active", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(od);
                foreach (var o in active.ToArray()) od.GetType().GetMethod("Resolve", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(od, new object[] { o, Choice.Expired });
                active.Clear();
                order = (ActiveOrder)System.Activator.CreateInstance(typeof(ActiveOrder), BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new object[] { 90 + round, 2, data, (ICrewActor)player }, null);
                typeof(ActiveOrder).GetProperty("TimeLeft").SetValue(order, 300f);
                active.Add(order);
                foreach (var st in StationRegistry.All) if (st is Station sx && sx.IsBroken) { report.Append($"  note: the {sx.Type} was broken by the Stoker; repaired for the test\n"); sx.Repair(); }
                StationRegistry.Get(data.station)?.PrepareForOrder(order);
                StationRegistry.Get(data.deliverTo)?.PrepareForOrder(order);
                result = null;
                GameEvents.OrderResolved += OnResolved;
                GameEvents.RaiseOrderIssued(order);
                // Walk up to the item from the open side of its station.
                var home = item.transform.position;
                var station = StationRegistry.Get(data.station);
                var away = new Vector3(home.x - (station != null ? station.Position.x : home.x), 0f, 0f);
                var stand = home + (away.sqrMagnitude > 0.01f ? away.normalized : Vector3.back) * 1.3f;
                stand.y = player.transform.position.y;
                if (UnityEngine.AI.NavMesh.SamplePosition(stand, out var hit, 2f, UnityEngine.AI.NavMesh.AllAreas)) stand = hit.position;
                mover.Teleport(stand, Quaternion.LookRotation(new Vector3(home.x - stand.x, 0f, home.z - stand.z)).eulerAngles.y);
                Next();
                return;
            case 1: // it calls and the prompt says pick up
                if (InStep < 1.5f) return;
                var guide = item.GetComponent<CarryGuide>();
                Check(guide != null && guide.Calling, $"{tag}: the item glows and calls (a book with a gold outline and label)");
                Check(it.PromptText.StartsWith("Pick up"), $"{tag}: the prompt by it says \"{it.PromptText}\"");
                Photo($"{round}_{data.name}_waiting");
                Press(true);
                Next();
                return;
            case 2:
                heldSeen |= player.InteractHeld;
                if (InStep < 0.3f) return; // hold E a few frames, like a finger does
                Press(false);
                Check(it.IsCarrying, $"{tag}: E picks it up (E seen held: {heldSeen})");
                Next();
                return;
            case 3:
                if (InStep < 0.5f) return;
                Check(it.PromptText.StartsWith("Take it to the"), $"{tag}: while carrying, the prompt names the desk: \"{it.PromptText}\"");
                var desk = StationRegistry.Get(data.deliverTo);
                var p = desk.Position + (new Vector3(-desk.Position.x, 0f, 0f).normalized) * 1.2f;
                if (UnityEngine.AI.NavMesh.SamplePosition(p, out var h2, 2f, UnityEngine.AI.NavMesh.AllAreas)) p = h2.position;
                mover.Teleport(p, Quaternion.LookRotation(new Vector3(desk.Position.x - p.x, 0f, desk.Position.z - p.z)).eulerAngles.y);
                Next();
                return;
            case 4:
                if (InStep < 1f) return;
                Check(it.PromptText.StartsWith("Delivering"), $"{tag}: at the desk the prompt says \"{it.PromptText}\"");
                {
                    var bf = BindingFlags.NonPublic | BindingFlags.Instance;
                    var ds = (Station)typeof(CarryItem).GetField("deliveryStation", bf).GetValue(item);
                    var carrier = (Transform)typeof(CarryItem).GetField("carrier", bf).GetValue(item);
                    float range = (float)typeof(CarryItem).GetField("pickupRange", bf).GetValue(item);
                    var dl = (System.Collections.IDictionary)typeof(Station).GetField("deliverers", bf).GetValue(StationRegistry.Get(data.deliverTo));
                    var wd = typeof(Station).GetField("workDuration", bf)?.GetValue(StationRegistry.Get(data.deliverTo));
                    report.Append($"  note: item desk {(ds != null ? ds.name : "none")} (registry {((Component)StationRegistry.Get(data.deliverTo)).name}), same {ReferenceEquals(ds, StationRegistry.Get(data.deliverTo))}, " +
                        $"carrier {(carrier != null ? carrier.name : "none")}, distance {(carrier != null && ds != null ? Vector3.Distance(carrier.position, ds.Position) : -1f):0.00} of {range + 1f:0.00}, " +
                        $"deliverers {dl.Count}, workDuration {wd}, item enabled {item.isActiveAndEnabled}, desk enabled {((Behaviour)StationRegistry.Get(data.deliverTo)).isActiveAndEnabled}, " +
                        $"marked frames {string.Join(",", dl.Values.Cast<object>())} now {Time.frameCount}, timeScale {Time.timeScale}, desk scripts {string.Join(",", ((Component)StationRegistry.Get(data.deliverTo)).GetComponents<MonoBehaviour>().Select(m => m.GetType().Name + (m.enabled ? "" : "(off)")))}\n");
                }
                Photo($"{round}_{data.name}_delivering");
                Press(true);
                Next();
                return;
            case 5:
                if (InStep < 0.3f) return;
                Press(false);
                Check(it.IsCarrying || result == Choice.Obey, $"{tag}: E at the desk doesn't throw the delivery away");
                Next();
                return;
            case 6:
            {
                var deskSt = StationRegistry.Get(data.deliverTo);
                if (!deskSt.IsDone && InStep < 40f) return;
                Check(deskSt.IsDone, $"{tag}: standing at the desk delivers it (station green after {InStep:0} s, broken {deskSt.IsBroken})");
                Check(it.PromptText.StartsWith("Delivered"), $"{tag}: then the prompt says \"{it.PromptText}\"");
                Photo($"{round}_{data.name}_delivered");
                od.Report(player); // the Report key
                Next();
                return;
            }
            case 7:
                if (result == null && InStep < 3f) return;
                Check(result == Choice.Obey, $"{tag}: reporting it counts as obeyed ({result?.ToString() ?? "nothing"})");
                GameEvents.OrderResolved -= OnResolved;
                round++;
                if (round >= Orders.Length) { Check(errors.Count == 0, errors.Count == 0 ? "No errors or exceptions logged" : $"{errors.Count} errors: " + string.Join(" | ", errors.Distinct().Take(6))); Finish(); return; }
                step = 0; stepAt = Time.realtimeSinceStartup - 10f;
                return;
        }
    }

    static void OnResolved(ActiveOrder o, Choice c) { if (o == order) result = c; }

    /// <summary>The game camera with the overlay HUD drawn into it.</summary>
    static void Photo(string name)
    {
        var cam = Camera.main;
        if (cam == null) return;
        var overlays = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.isRootCanvas && c.renderMode == RenderMode.ScreenSpaceOverlay).ToList();
        foreach (var c in overlays) { c.renderMode = RenderMode.ScreenSpaceCamera; c.worldCamera = cam; c.planeDistance = cam.nearClipPlane + 0.05f; }
        Canvas.ForceUpdateCanvases();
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
        foreach (var c in overlays) c.renderMode = RenderMode.ScreenSpaceOverlay;
    }

    static void Finish()
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        report.Append(ok ? "ALL PASSED" : "SOME CHECKS FAILED");
        System.IO.File.WriteAllText($"{Out}/report.txt", report.ToString());
        Debug.Log(report.ToString());
        EditorSettings.enterPlayModeOptionsEnabled = savedEnabled;
        EditorSettings.enterPlayModeOptions = savedOptions;
        EditorApplication.ExitPlaymode();
        EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 1);
    }
}
