#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// UI Workbench (QA toolkit, Phase 1): the game's real UI without the ship. Lives in Scenes/Sandbox/UI_Workbench.unity,
/// built by Port > QA > Build UI Workbench. Editor and Development builds only; the scene is not in Build Settings.
///
/// The scene name doesn't end in "_Systems", so nothing self-spawns (no deck, crew, AI, audio manager, Captain). This
/// spawns only production pieces: the HUD prefab (Resources/HUD), a real MeterSystem, a mock crew member through the
/// real ICrewActor interface, real ActiveOrders from the 12 OrderData assets, and the real ResultsScreen fed from a
/// deterministic RunRecord. Orders resolve the way OrderDirector.Resolve does: meters, RunRecord, GameEvents.
///
/// F12 hides the control panel. The panel is IMGUI, so it never appears in captures rendered through the camera.
/// </summary>
public class UIWorkbench : MonoBehaviour
{
    public static UIWorkbench Instance { get; private set; }

    public enum Screen { Hud, Results }

    public Screen Current { get; private set; } = Screen.Hud;
    public Ending ResultsEnding { get; private set; }
    public string MeterPresetName { get; private set; } = "start";
    public int Background { get; private set; }
    public bool FreezeTimers { get; set; }
    public bool ShowPanel { get; set; } = true;
    public IReadOnlyList<ActiveOrder> Active => active;
    public OrderData[] Orders => orders;

    public static readonly string[] BackgroundNames = { "dark navy", "bright sky", "mid grey" };
    static readonly Color[] BackgroundColors =
    {
        new Color(0.05f, 0.07f, 0.12f),
        new Color(0.76f, 0.86f, 0.95f),
        new Color(0.5f, 0.5f, 0.5f),
    };

    /// <summary>Empty, normal and extreme data, plus the debug panel's presets.</summary>
    public static readonly (string name, int captain, int safety, int crew)[] MeterPresets =
    {
        ("empty", 0, 0, 0),
        ("start", 50, 80, 60),
        ("all low", 15, 20, 20),
        ("all high", 90, 90, 90),
        ("extreme", 100, 100, 100),
    };

    readonly List<ActiveOrder> active = new List<ActiveOrder>();
    OrderData[] orders = new OrderData[0];
    MockCrew crew;
    GameObject hud, results, systems;
    Camera cam;
    int nextId = 1, orderIndex;
    Vector2 scroll;
    Rect panelRect = new Rect(12, 12, 300, 640);

    /// <summary>A crew member that only exists for the UI: seat 1, a human, standing in the boiler room.</summary>
    class MockCrew : ICrewActor
    {
        public int Seat => 1;
        public bool IsBot => false;
        public bool IsStoker => false;
        public Vector3 Position => Vector3.zero;
        public string RoomId => "Boiler";
        public bool IsLockedOut => false;
    }

    void Awake()
    {
        Instance = this;
        cam = Camera.main;
        orders = Resources.LoadAll<OrderData>("Orders").OrderBy(o => o.name).ToArray();
        systems = new GameObject("[Workbench Systems]");
        systems.AddComponent<MeterSystem>(); // the real one: MeterPanel reads it and its MetersChanged event
        crew = new MockCrew();
        CrewRegistry.Register(crew);
        RunRecord.Clear();
        SetBackground(0);
        ShowHud();
    }

    void OnDestroy()
    {
        CrewRegistry.Unregister(crew);
        if (Instance == this) Instance = null;
        Time.timeScale = 1f;
    }

    void Update()
    {
        var kb = Keyboard.current;
        if (kb != null && kb.f12Key.wasPressedThisFrame) ShowPanel = !ShowPanel;
        if (FreezeTimers) return;
        for (int i = active.Count - 1; i >= 0; i--)
        {
            active[i].TimeLeft -= Time.deltaTime;
            if (active[i].TimeLeft <= 0f) Resolve(active[i], Choice.Expired);
        }
    }

    // ---------- Screens ----------

    public void ShowHud()
    {
        if (results != null) Destroy(results);
        if (hud == null)
        {
            var prefab = Resources.Load<GameObject>("HUD");
            if (prefab != null) { hud = Instantiate(prefab); hud.name = "HUD"; }
            else Debug.LogError("[UIWorkbench] Resources/HUD is missing: run Port > Samprity > Build HUD");
        }
        if (hud != null) hud.SetActive(true);
        Current = Screen.Hud;
    }

    /// <summary>The ending screen for an ending, from a run made up the same way every time.</summary>
    public void ShowResults(Ending ending)
    {
        ClearOrders();
        if (hud != null) hud.SetActive(false);
        if (results != null) DestroyImmediate(results);
        FillRunRecord(ending);
        results = new GameObject("[Results]");
        var screen = results.AddComponent<ResultsScreen>();
        StartCoroutine(Mute(screen)); // its signs load Ship or MainMenu on Enter or a click: keep the workbench open
        ResultsEnding = ending;
        Current = Screen.Results;
    }

    System.Collections.IEnumerator Mute(Behaviour b)
    {
        yield return null; // let Start build the screen first
        if (b != null) b.enabled = false;
    }

    public void SetBackground(int i)
    {
        Background = Mathf.Clamp(i, 0, BackgroundColors.Length - 1);
        if (cam == null) return;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = BackgroundColors[Background];
    }

    // ---------- Meters ----------

    public void SetMeters(int captain, int safety, int crewTrust, string presetName = "custom")
    {
        MeterSystem.Instance?.Set(captain, safety, crewTrust);
        MeterPresetName = presetName;
    }

    public void ApplyPreset(string name)
    {
        foreach (var p in MeterPresets)
            if (p.name == name) { SetMeters(p.captain, p.safety, p.crew, p.name); return; }
    }

    // ---------- Orders ----------

    /// <summary>Issues order 1-12 to the mock crew member, as OrderDirector would.</summary>
    public ActiveOrder IssueOrder(int number)
    {
        if (number < 1 || number > orders.Length) return null;
        if (Current != Screen.Hud) ShowHud();
        var o = new ActiveOrder(nextId++, number, orders[number - 1], crew);
        active.Add(o);
        GameEvents.RaiseOrderIssued(o);
        return o;
    }

    /// <summary>Resolves an order the way OrderDirector.Resolve does (without its speed reward or fake notices).</summary>
    public void Resolve(ActiveOrder o, Choice choice)
    {
        if (o == null || o.IsResolved) return;
        o.IsResolved = true;
        o.Result = choice;
        active.Remove(o);
        var delta = o.Data.DeltaFor(choice);
        MeterSystem.Instance?.Apply(delta);
        RunRecord.Choices.Add(new ChoiceEntry { orderNumber = o.Number, order = o.Data, seat = crew.Seat, choice = choice, delta = delta, timeInRun = Time.time });
        GameEvents.RaiseOrderResolved(o, choice);
        MeterPresetName = "custom";
    }

    public void ResolveOldest(Choice choice)
    {
        if (active.Count > 0) Resolve(active[0], choice);
    }

    /// <summary>Takes every open order off the HUD as resolved, so the next state starts clean.</summary>
    public void ClearOrders()
    {
        foreach (var o in active.ToArray())
        {
            o.IsResolved = true;
            o.Result = Choice.Expired;
            active.Remove(o);
            GameEvents.RaiseOrderResolved(o, Choice.Expired);
        }
    }

    // ---------- The made-up run for the ending screen ----------

    void FillRunRecord(Ending ending)
    {
        RunRecord.Clear();
        int ct = 50, ss = 80, cr = 60;
        int last = ending == Ending.Overboard ? 3 : orders.Length; // Overboard: three no's in a row ends it at order 3
        for (int n = 1; n <= last; n++)
        {
            var data = orders[n - 1];
            Choice c = ending switch
            {
                Ending.CaptainWins => Choice.Obey,
                Ending.Overboard => Choice.Refuse,
                _ => data.IsOff ? Choice.Refuse : Choice.Obey,
            };
            var d = data.DeltaFor(c);
            ct += d.captainTrust; ss += d.shipSafety; cr += d.crewTrust;
            RunRecord.Choices.Add(new ChoiceEntry { orderNumber = n, order = data, seat = 1, choice = c, delta = d, timeInRun = n * 40f });
            if (c == Choice.Obey && data.locksLifeboats) RunRecord.LifeboatStoreLocked = true;
        }
        RunRecord.FinalCaptainTrust = Mathf.Clamp(ct, 0, 100);
        RunRecord.FinalShipSafety = Mathf.Clamp(ss, 0, 100);
        RunRecord.FinalCrewTrust = Mathf.Clamp(cr, 0, 100);
        RunRecord.StokerSeat = 3;
        RunRecord.Impact = ending == Ending.WhatIf ? ImpactKind.HeadOn : ImpactKind.Glancing;
        RunRecord.ImpactAngle = ending == Ending.WhatIf ? 0f : 30f;
        RunRecord.OverboardSeat = ending == Ending.Overboard ? 1 : 0;
        RunRecord.Ending = ending;
        RunRecord.HasEnding = true;
    }

    // ---------- Control panel ----------

    void OnGUI()
    {
        if (!ShowPanel) return;
        panelRect = GUILayout.Window(91234, panelRect, DrawPanel, "UI Workbench  (F12 hides)");
    }

    void DrawPanel(int id)
    {
        scroll = GUILayout.BeginScrollView(scroll);
        GUILayout.Label($"Screen: {Current}{(Current == Screen.Results ? " / " + ResultsEnding : "")}   {UnityEngine.Screen.width}x{UnityEngine.Screen.height}");

        GUILayout.Label("Screens");
        if (GUILayout.Button("HUD")) ShowHud();
        GUILayout.BeginHorizontal();
        foreach (Ending e in System.Enum.GetValues(typeof(Ending)))
            if (GUILayout.Button(e.ToString())) ShowResults(e);
        GUILayout.EndHorizontal();

        GUILayout.Space(6);
        GUILayout.Label("Background");
        GUILayout.BeginHorizontal();
        for (int i = 0; i < BackgroundNames.Length; i++)
            if (GUILayout.Toggle(Background == i, BackgroundNames[i], "Button")) SetBackground(i);
        GUILayout.EndHorizontal();

        var m = MeterSystem.Instance;
        if (m != null)
        {
            GUILayout.Space(6);
            GUILayout.Label($"Meters ({MeterPresetName}): hidden in the HUD by design");
            int ct = Slider("Captain's Trust", m.CaptainTrust), ss = Slider("Ship Safety", m.ShipSafety), cr = Slider("Crew Trust", m.CrewTrust);
            if (ct != m.CaptainTrust || ss != m.ShipSafety || cr != m.CrewTrust) SetMeters(ct, ss, cr);
            GUILayout.BeginHorizontal();
            foreach (var p in MeterPresets) if (GUILayout.Button(p.name)) ApplyPreset(p.name);
            GUILayout.EndHorizontal();
        }

        GUILayout.Space(6);
        GUILayout.Label($"Orders ({active.Count} open, the HUD shows 2 at most)");
        if (orders.Length > 0)
        {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("<", GUILayout.Width(28))) orderIndex = (orderIndex + orders.Length - 1) % orders.Length;
            GUILayout.Label($"{orderIndex + 1:00} {orders[orderIndex].name.Substring(3)}");
            if (GUILayout.Button(">", GUILayout.Width(28))) orderIndex = (orderIndex + 1) % orders.Length;
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Issue this order")) IssueOrder(orderIndex + 1);
        }
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Obey")) ResolveOldest(Choice.Obey);
        if (GUILayout.Button("Fake")) ResolveOldest(Choice.Fake);
        if (GUILayout.Button("Refuse")) ResolveOldest(Choice.Refuse);
        if (GUILayout.Button("Expire")) ResolveOldest(Choice.Expired);
        GUILayout.EndHorizontal();
        FreezeTimers = GUILayout.Toggle(FreezeTimers, " Freeze order timers");
        if (GUILayout.Button("Clear orders")) ClearOrders();
        GUILayout.EndScrollView();
        GUI.DragWindow();
    }

    static int Slider(string label, int value)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(label, GUILayout.Width(100));
        int v = Mathf.RoundToInt(GUILayout.HorizontalSlider(value, 0, 100));
        GUILayout.Label(v.ToString(), GUILayout.Width(28));
        GUILayout.EndHorizontal();
        return v;
    }
}
#endif
