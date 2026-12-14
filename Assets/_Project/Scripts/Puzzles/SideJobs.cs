using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Easy side jobs that need a little thinking (playtest: "add tasks with passwords, or that need the player's
/// intelligence"). They fill the quiet between the Captain's orders and show in the mission panel when you have no
/// order. Each one is a number code worked out from clues on the deck, new every run:
///   The purser's safe (records deck): company filing marks from the voyage's shared case.
///   The cargo locker (corridor):       add up the numbers stencilled on three crates along the promenade.
///   The signal lamp (bow):             flash the lamp's colours back to it at the signal box (SignalGame; it used
///                                      to be counting blinks, which the mentor found a weird, unfindable task).
/// Opening each one turns up a small piece of the story. Optional: nothing is lost by skipping them, and the Captain's
/// orders always come first. Props are built in code where there's free deck; E on them reads a clue or opens the
/// lock (CodeLock). The archive uses authored sockets, independently of the side-job queue.
/// </summary>
public partial class SideJobs : MonoBehaviour
{
    public static SideJobs Instance { get; private set; }

    [Tooltip("Seconds into the voyage before the first side job is offered.")]
    public float firstAfter = 25f;
    [Tooltip("Seconds between finishing one side job and offering the next.")]
    public float gap = 15f;
    public float useRange = 1.7f;

    /// <summary>One side job, as the mission panel shows it.</summary>
    public class Job
    {
        public string Title;
        public System.Func<string>[] Steps;
        public System.Func<int> Step;
        public string Code;
        public Transform Lock;
        public string LockName, RewardTitle;
        public string[] RewardLines;
        public bool Done;
        public string StepText => Steps[Mathf.Clamp(Step(), 0, Steps.Length - 1)]();
    }

    /// <summary>The side job on offer right now, or null (none yet, all done, or between jobs).</summary>
    public Job Current
    {
        get
        {
            if (!offering) return null;
            foreach (var j in jobs) if (!j.Done) return j;
            return null;
        }
    }

    readonly List<Job> jobs = new List<Job>();
    readonly List<(Transform t, string verb, System.Action<Component> use, MysteryPlacement.Site? site, System.Func<Component, bool> available)> props =
        new List<(Transform, string, System.Action<Component>, MysteryPlacement.Site?, System.Func<Component, bool>)>();
    readonly List<Vector3> taken = new List<Vector3>();
    readonly Dictionary<Component, bool> wasHeld = new Dictionary<Component, bool>();
    bool built, offering;
    float nextOfferAt;
    VoyageMystery mystery;
    Transform placedProps;
    System.Random rnd;
    Font font;

    // The signal lamp.
    Renderer lampBulb;
    Light lampLight;
    string lampCode;
    readonly Material[] signalBulbs = new Material[3];
    int signalShown = -1;
    Material bulbOn, bulbOff;

    // The prompt over whatever's in reach.
    RectTransform canvasRect, prompt;
    CanvasGroup promptGroup;
    Text promptText;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || Instance != null) return;
        new GameObject("[SideJobs]").AddComponent<SideJobs>();
    }

    void Awake() => Instance = this;

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        Destroy(bulbOn);
        Destroy(bulbOff);
        foreach (var m in signalBulbs) if (m != null) Destroy(m);
    }

    void OnEnable() => GameEvents.OrderResolved += OnInvestigatorReport;
    void OnDisable() => GameEvents.OrderResolved -= OnInvestigatorReport;

    void ResetProps(VoyageMystery next)
    {
        if (placedProps != null)
        {
            CodeLock.Close();
            ClueCloseUp.Hide();
            placedProps.gameObject.SetActive(false);
            Destroy(placedProps.gameObject);
        }

        Destroy(bulbOn);
        Destroy(bulbOff);
        for (int i = 0; i < signalBulbs.Length; i++) { Destroy(signalBulbs[i]); signalBulbs[i] = null; }
        SignalGame.Close();
        lampBulb = null;
        lampLight = null;
        props.Clear();
        outlined.Clear();
        jobs.Clear();
        taken.Clear();
        wasHeld.Clear();
        built = offering = false;
        mystery = next;
        witnessDestination = null;
        witnessTimeLimit = -1f;
        witnessConversationUntil = -1f;
        nextWitnessCheck = 0f;
    }

    void Update()
    {
        var gm = GameManager.Instance;
        bool voyage = gm != null && gm.State >= GameState.Part1 && gm.State <= GameState.Part3 && !gm.Overboard;
        if (!voyage || RunRecord.Mystery == null) { offering = false; if (prompt != null) promptGroup.alpha = 0f; return; }
        if (mystery != RunRecord.Mystery) ResetProps(RunRecord.Mystery);

        // The deck's NavMesh is baked at runtime (CrewRoster); place props once it's there.
        if (!built)
        {
            if (Time.time - RunRecord.RunStartTime < 2f || !NavMesh.SamplePosition(new Vector3(0f, 0f, 30f), out _, 3f, NavMesh.AllAreas)) return;
            Build();
            built = true;
            nextOfferAt = RunRecord.RunStartTime + firstAfter;
        }
        if (!offering && Time.time >= nextOfferAt) offering = true;

        PrepareEncounter();
        WatchRecordsStairs();
        BlinkLamp();
        Interact();
        MarkOptional();
    }

    // ---------- Using the props ----------

    void Interact()
    {
        Component nearWho = null;
        int nearIndex = -1;
        float nearest = useRange;
        foreach (var c in CrewRegistry.All)
        {
            if (c.IsBot || !(c is Component comp)) continue;
            var source = comp.GetComponent<IInteractSource>();
            bool held = source != null && source.InteractHeld;
            wasHeld.TryGetValue(comp, out bool was);
            wasHeld[comp] = held;
            if (c.IsLockedOut || !CanUse(c, comp)) continue;
            float actorRange = useRange;
            int actorProp = -1;

            for (int i = 0; i < props.Count; i++)
            {
                var prop = props[i];
                if (prop.t == null || (!prop.site.HasValue && Mathf.Abs(prop.t.position.y - comp.transform.position.y) > 1.4f))
                    continue;
                float distance = Flat(prop.t.position - comp.transform.position);
                if (distance >= actorRange) continue;
                if (prop.site.HasValue && !prop.site.Value.CanReach(comp.transform.position)) continue;
                if (prop.available != null && !prop.available(comp)) continue;
                actorRange = distance;
                actorProp = i;
            }
            if (actorProp < 0) continue;
            if (held && !was) props[actorProp].use(comp);
            if (actorRange < nearest) { nearest = actorRange; nearWho = comp; nearIndex = actorProp; }
        }

        // The prompt, over the prop.
        float dt = Time.unscaledDeltaTime;
        var rig = GameplayCameraRig.Instance;
        var camera = nearWho != null && rig != null ? rig.CameraFor(nearWho.transform.position) : Camera.main;
        bool show = nearWho != null && !CodeLock.IsOpenFor(nearWho) && !SignalGame.IsOpenFor(nearWho) && !ClueCloseUp.IsOpenFor(nearWho.GetComponent<ICrewActor>()) && camera != null;
        promptGroup.alpha = Mathf.MoveTowards(promptGroup.alpha, show ? 1f : 0f, dt * 6f);
        if (show)
        {
            promptText.text = $"{HudText.KeyFor(HudText.Key.Interact, nearWho)}   {props[nearIndex].verb}";
            Vector3 sp = camera.WorldToScreenPoint(props[nearIndex].t.position + Vector3.up * 0.9f);
            if (sp.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out var local)) prompt.anchoredPosition = local;
        }
    }

    /// <summary>Free hands and nothing else wanting their E: no station, no Captain, no bottle, no open card.</summary>
    static bool CanUse(ICrewActor actor, Component who)
    {
        if (CaptainTalk.IsOpen || ChartView.IsOpen || CodeLock.IsOpenFor(who) || SignalGame.IsOpenFor(who) || ClueCloseUp.IsOpenFor(actor) || PartCard.IsShowing
            || (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused)) return false;
        var it = who.GetComponent<Interactor>();
        if (it != null && (it.NearestStation != null || it.IsCarrying || it.IsSteering)) return false;
        if (ShipClues.NearBottle(who.transform.position) || ShipClues.ReadingPaper) return false;
        var cap = CaptainOnDeck.Instance;
        if (cap != null && Vector3.Distance(cap.Position, who.transform.position) < 2f) return false;
        return true;
    }

    void Solved(Job job, Component who)
    {
        if (job.Done) return;
        job.Done = true;
        nextOfferAt = Time.time + gap;
        offering = false;
        ClueCloseUp.Show(job.Lock, who, job.RewardTitle, job.RewardLines);
        if (Juice.Instance != null && job.Lock != null)
        {
            Juice.Instance.Burst(job.Lock.position + Vector3.up * 1.2f, OptionalTeal, 30);
            Juice.Instance.Word(job.Lock.position, "SOLVED!", OptionalTeal);
        }
        Debug.Log($"[SideJobs] Solved: {job.Title}");
    }

    // ---------- The archive and side jobs ----------

    void Build()
    {
        rnd = new System.Random();
        var theme = UiTheme.Load();
        font = theme != null && theme.title != null ? theme.title : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (prompt == null) BuildPrompt();

        placedProps = new GameObject("VoyageProps").transform;
        placedProps.SetParent(transform, false);
        BuildArchive();
        BuildCrates();
        BuildLamp();
        Debug.Log($"[SideJobs] Ready: {jobs.Count} side jobs.");
    }

    void BuildArchive()
    {
        var run = mystery;
        var mood = FindAnyObjectByType<PartMood>();
        var valid = MysteryPlacement.FindReachableSites(mood != null ? mood.transform : null);
        var candidates = valid.ConvertAll(site => (site.Kind, site.Id));
        if (!run.TryPlace(candidates))
        {
            Debug.LogWarning("[SideJobs] Archive unavailable: each clue and the safe need a reachable socket on this deck.");
            return;
        }

        foreach (var site in valid)
        {
            // Keep the unrelated crate and signal puzzles clear of every authored approach for replay.
            taken.Add(site.Position);
            taken.Add(site.Approach);
            if (run.Locations[site.Kind] != site.Id) continue;
            if (site.Kind == MysteryPoint.Archive) BuildSafe(run, site);
            else BuildArchiveDocument(run, site);
        }
        BuildOfficeLetter();
    }

    void BuildOfficeLetter()
    {
        var records = RecordsDeck.Instance;
        if (records == null) return;
        var letter = new GameObject("PurserLetter").transform;
        letter.SetParent(placedProps, false);
        letter.SetPositionAndRotation(records.transform.TransformPoint(new Vector3(4.7f, RecordsDeck.Floor + 1.017f, 51.52f)),
            records.transform.rotation * Quaternion.Euler(0f, 12f, 0f));
        const string title = "LETTER TO THE PURSER";
        var lines = new[]
        {
            "I don't know where to wait.",
            "You crossed out Grey Cove twice.",
            "Please write when you get in.",
        };
        var sheet = new Vector3(0.37f, 0.012f, 0.24f);
        Block(letter, Vector3.zero, sheet, new Color(0.93f, 0.86f, 0.72f), false);
        ClueCloseUp.PrintOnPaper(letter, Vector3.up * (sheet.y * 0.5f + 0.001f), Quaternion.Euler(90f, 0f, 0f),
            new Vector2(sheet.x, sheet.z), title, string.Join("\n", lines), UiTheme.Load()?.italic);
        foreach (var child in letter.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = LayerMask.NameToLayer(RecordsDeck.ViewLayer);
        AddProp(letter, "Read the letter", who =>
        {
            bool focus = GameplayCameraRig.Instance == null || !GameplayCameraRig.Instance.SharedOverview;
            ClueCloseUp.Show(letter, who, title, lines, focus);
        }, available: who => records.Upstairs(who.transform.position));
    }

    void BuildSafe(VoyageMystery run, MysteryPlacement.Site site)
    {
        if (BuildSecretRoom(run, site)) return; // the password now opens the Captain's secret room (SideJobs.SecretRoom.cs)
        var safe = Prop("SideJob_Safe", site.Position, MysteryPlacement.SafeSize, new Color(0.2f, 0.22f, 0.25f));
        safe.rotation = site.Rotation;
        Block(safe, new Vector3(0f, 0.5f, -0.31f), new Vector3(0.22f, 0.22f, 0.04f), new Color(0.8f, 0.66f, 0.3f), false);
        Words(safe, new Vector3(0f, 0.75f, -0.32f), "PURSER", 0.004f, new Color(0.86f, 0.68f, 0.34f), 40);
        Words(safe, new Vector3(0f, 0.2f, -0.32f), "ALARM TO BRIDGE", 0.0025f, new Color(0.86f, 0.68f, 0.34f), 28);
        int layer = LayerMask.NameToLayer(RecordsDeck.ViewLayer);
        foreach (var child in safe.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;

        string[] Evidence() => new[]
        {
            "Ice warning · stamped RECEIVED",
            "Loss statement · dated yesterday",
            "Cause: Captain intoxicated.",
            string.IsNullOrEmpty(run.FilerName) ? "Payable at Grey Cove." : $"Filed by {run.FilerName}.",
        };
        AddProp(safe, "Inspect the purser's safe", who =>
        {
            bool focus = GameplayCameraRig.Instance == null || !GameplayCameraRig.Instance.SharedOverview;
            if (run.ArchiveOpened)
            {
                ClueCloseUp.Show(safe, who, "PURSER'S FILE", Evidence(), focus);
                return;
            }

            var actor = who.GetComponent<ICrewActor>();
            if (actor == null) return;
            CodeLock.Open("REGISTER, THEN COUNTERSIGN", VoyageMystery.CodeLength, safe, who,
                tried => SubmitAtSafe(run, tried, actor.Seat, site.Position),
                () => ClueCloseUp.Show(safe, who, "PURSER'S FILE", Evidence(), focus),
                () => RunRecord.Mystery == run && GameManager.Instance != null
                    && GameManager.Instance.State >= GameState.Part1 && GameManager.Instance.State <= GameState.Part3
                    && !GameManager.Instance.Overboard && !PartCard.IsShowing
                    && site.CanReach(who.transform.position), focus,
                run.KnowsRegister || run.KnowsCountersign
                    ? $"Crew notes   {(run.KnowsRegister ? run.RouteRegister : "__")} · {(run.KnowsCountersign ? run.CompanyCountersign : "__")}"
                    : null, useKeypad: true);
        }, site);
    }

    void BuildArchiveDocument(VoyageMystery run, MysteryPlacement.Site site)
    {
        var document = new GameObject("Mystery_" + site.Id).transform;
        document.SetParent(placedProps, false);
        document.SetPositionAndRotation(site.Position, site.Rotation);
        Block(document, Vector3.zero, MysteryPlacement.DocumentSize, new Color(0.37f, 0.25f, 0.15f), false);
        var sheet = new Vector3(0.35f, 0.23f, 0.012f);
        var sheetCentre = new Vector3(0f, 0.035f, -0.028f);
        Block(document, sheetCentre, sheet, new Color(0.94f, 0.86f, 0.68f), false);

        var (title, lines) = site.Kind switch
        {
            MysteryPoint.RouteRegister => ("CHART DISPATCH", new[] { $"Route register {run.RouteRegister}.", "Pencilled course to be filed privately." }),
            MysteryPoint.CompanyCountersign => ("WIRELESS COUNTERFOIL", new[] { $"Company countersign {run.CompanyCountersign}.", "Private traffic. Purser's copy." }),
            _ => ("CLERK'S CARBON", new[] { $"Route register {run.RouteRegister}.", $"Countersign {run.CompanyCountersign}.", "Keep a copy off the bridge." }),
        };
        ClueCloseUp.PrintOnPaper(document, sheetCentre + Vector3.back * (sheet.z * 0.5f + 0.001f), Quaternion.identity,
            new Vector2(sheet.x, sheet.y), title, string.Join("\n", lines),
            site.Kind == MysteryPoint.CompanyCountersign ? UiTheme.Load()?.typewriter : null);
        AddProp(document, "Read the filing", who =>
        {
            var actor = who.GetComponent<ICrewActor>();
            if (actor != null && RunRecord.Mystery == run && run.Discover(site.Kind, actor.Seat)
                && site.Kind != MysteryPoint.DuplicateFiling && SeenByOfficer(who))
                NotifyCaptain(MysterySignal.FilingWitnessed, actor.Seat);
            bool focus = GameplayCameraRig.Instance == null || !GameplayCameraRig.Instance.SharedOverview;
            ClueCloseUp.Show(document, who, title, lines, focus);
        }, site);
    }

    void AddProp(Transform prop, string verb, System.Action<Component> use, MysteryPlacement.Site? site = null,
        System.Func<Component, bool> available = null)
        => props.Add((prop, verb, use, site, available));

    void BuildCrates()
    {
        var spots = new List<Vector3>();
        for (int i = 0; i < 3; i++)
        {
            // Spread along the promenade: one in each third.
            float z0 = 18f + i * 12.5f;
            var p = FloorSpot(z0, z0 + 11f, new Vector3(0.75f, 0.75f, 0.75f));
            if (p == null) return;
            spots.Add(p.Value);
        }
        var lockPos = FloorSpot(8.8f, 15.5f, new Vector3(0.6f, 1.5f, 0.5f));
        if (lockPos == null) return;

        var numbers = new int[3];
        int sum = 0;
        var seen = new bool[3];
        for (int i = 0; i < 3; i++)
        {
            numbers[i] = rnd.Next(11, 30);
            sum += numbers[i];
            var crate = Prop($"SideJob_Crate{i + 1}", spots[i], new Vector3(0.75f, 0.75f, 0.75f), new Color(0.55f, 0.38f, 0.2f));
            // The number on every side and the top, so it reads from anywhere.
            for (int f = 0; f < 4; f++)
            {
                var face = Quaternion.Euler(0f, f * 90f, 0f);
                Words(crate, face * new Vector3(0f, 0.38f, -0.39f), numbers[i].ToString(), 0.012f, new Color(0.95f, 0.92f, 0.8f), 60, face);
            }
            Words(crate, new Vector3(0f, 0.77f, 0f), numbers[i].ToString(), 0.012f, new Color(0.95f, 0.92f, 0.8f), 60, Quaternion.Euler(90f, 0f, 0f));
            int k = i;
            AddProp(crate, "Look at the crate", who =>
            {
                seen[k] = true;
                ClueCloseUp.Show(crate, who, $"CRATE No. {numbers[k]}", new[] { $"Stencilled on every side: {numbers[k]}." });
            });
            // Walking right up to one counts as reading it too.
            var watch = crate.gameObject.AddComponent<SeenWhenNear>();
            watch.onSeen = () => seen[k] = true;
        }

        var locker = Prop("SideJob_Locker", lockPos.Value, new Vector3(0.6f, 1.5f, 0.5f), new Color(0.32f, 0.36f, 0.4f));
        Words(locker, new Vector3(0f, 1.25f, -0.26f), "CARGO", 0.004f, new Color(0.86f, 0.68f, 0.34f), 40);
        var job = new Job
        {
            Title = "Open the cargo locker",
            Code = sum.ToString(),
            Lock = locker,
            RewardTitle = "INSIDE THE LOCKER",
            RewardLines = new[] { "Lifejackets. Forty of them.", "There are two thousand people aboard." },
        };
        int Seen() { int n = 0; foreach (var s in seen) if (s) n++; return n; }
        job.Steps = new System.Func<string>[] { () => $"Find 3 numbered crates  {Seen()}/3", () => "Add them up · locker", () => "Opened" };
        job.Step = () => job.Done ? 2 : Seen() >= 3 ? 1 : 0;
        jobs.Add(job);
        AddProp(locker, "Open the locker", who =>
        {
            if (job.Done) { ClueCloseUp.Show(locker, who, job.RewardTitle, job.RewardLines); return; }
            CodeLock.Open("CARGO LOCKER", job.Code, locker, who, () => Solved(job, who));
        });
    }

    void BuildLamp()
    {
        var boxPos = FloorSpot(72.4f, 75.6f, new Vector3(0.6f, 1.1f, 0.5f));
        if (boxPos == null) return;
        lampCode = "signal";

        var box = Prop("SideJob_SignalBox", boxPos.Value, new Vector3(0.6f, 1.1f, 0.5f), new Color(0.45f, 0.12f, 0.1f));
        Words(box, new Vector3(0f, 0.9f, -0.26f), "SIGNAL", 0.004f, new Color(0.95f, 0.92f, 0.8f), 40);
        // The lamp on a post beside it, high enough to see from the bridge.
        var post = Block(box, new Vector3(0.45f, 1.3f, 0f), new Vector3(0.08f, 2.6f, 0.08f), new Color(0.2f, 0.2f, 0.22f), false);
        _ = post;
        var bulb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        Destroy(bulb.GetComponent<Collider>());
        bulb.name = "Lamp";
        bulb.transform.SetParent(box, false);
        bulb.transform.localPosition = new Vector3(0.45f, 2.75f, 0f);
        bulb.transform.localScale = Vector3.one * 0.32f;
        lampBulb = bulb.GetComponent<Renderer>();
        bulbOn = Unlit(new Color(1f, 0.92f, 0.6f));
        bulbOff = Unlit(new Color(0.18f, 0.16f, 0.12f));
        for (int i = 0; i < 3; i++) signalBulbs[i] = Unlit(SignalGame.Colours[i]);
        lampBulb.sharedMaterial = bulbOff;
        lampLight = new GameObject("LampLight", typeof(Light)).GetComponent<Light>();
        lampLight.transform.SetParent(bulb.transform, false);
        lampLight.type = LightType.Point;
        lampLight.color = new Color(1f, 0.85f, 0.55f);
        lampLight.range = 6f;
        lampLight.intensity = 0f;

        bool nearBox = false;
        var job = new Job
        {
            Title = "Answer the signal lamp · bow",
            Code = lampCode,
            Lock = box,
            RewardTitle = "THE LAMP ANSWERS",
            RewardLines = new[] { "Three short. Three long. Three short.", "Someone out there is asking for help." },
        };
        job.Steps = new System.Func<string>[] { () => "Find the flashing lamp · bow", () => "Flash its colours back · signal box", () => "Answered" };
        job.Step = () => job.Done ? 2 : nearBox ? 1 : 0;
        jobs.Add(job);
        var watch = box.gameObject.AddComponent<SeenWhenNear>();
        watch.range = 3f;
        watch.onSeen = () => nearBox = true;
        AddProp(box, "Use the signal box", who =>
        {
            if (job.Done) { ClueCloseUp.Show(box, who, job.RewardTitle, job.RewardLines); return; }
            SignalGame.Open(box, who, c => signalShown = c, () => Solved(job, who));
        });
    }

    /// <summary>While its job is on offer the lamp is a beacon you can find: a slow double flash, like a ship
    /// calling. While someone plays the signal box, SignalGame drives it (signalShown: a colour, or -1 for dark).</summary>
    void BlinkLamp()
    {
        if (lampBulb == null) return;
        var cur = Current;
        int colour = -1;
        if (SignalGame.IsOpen) colour = signalShown;
        else if (cur != null && cur.Code == lampCode && !cur.Done)
        {
            float t = Mathf.Repeat(Time.time, 2.4f);
            if (t < 0.25f || (t > 0.45f && t < 0.7f)) colour = 2;
        }
        lampBulb.sharedMaterial = colour >= 0 && signalBulbs[colour] != null ? signalBulbs[colour] : bulbOff;
        lampLight.intensity = colour >= 0 ? 3.5f : 0f;
        if (colour >= 0) lampLight.color = SignalGame.Colours[colour];
    }

    // ---------- Finding free deck ----------

    /// <summary>A walkable spot between z0 and z1 with room for a prop this size, clear of stations and other props.</summary>
    Vector3? FloorSpot(float z0, float z1, Vector3 size)
    {
        var xs = new[] { -4.9f, 4.9f, -3.8f, 3.8f, -2.4f, 2.4f };
        var tries = new List<Vector3>();
        for (float z = z0 + 0.5f; z <= z1 - 0.5f; z += 0.7f)
            foreach (var x in xs) tries.Add(new Vector3(x, 0f, z));
        // Shuffle, so the props aren't in the same place every run.
        for (int i = tries.Count - 1; i > 0; i--) { int j = rnd.Next(i + 1); (tries[i], tries[j]) = (tries[j], tries[i]); }
        foreach (var p in tries)
        {
            if (!NavMesh.SamplePosition(p, out var hit, 0.5f, NavMesh.AllAreas) || Flat(hit.position - p) > 0.35f) continue;
            var floor = hit.position;
            var half = size * 0.5f + new Vector3(0.25f, 0f, 0.25f);
            if (Physics.CheckBox(floor + Vector3.up * (size.y * 0.5f + 0.08f), half, Quaternion.identity, ~0, QueryTriggerInteraction.Ignore)) continue;
            bool clear = true;
            foreach (var s in StationRegistry.All) if (Flat(s.Position - floor) < 2.6f) { clear = false; break; }
            foreach (var t in taken) if (Mathf.Abs(t.y - floor.y) < 1.6f && Flat(t - floor) < 2.2f) { clear = false; break; }
            if (!clear) continue;
            taken.Add(floor);
            return floor;
        }
        Debug.LogWarning($"[SideJobs] No free deck between z {z0} and {z1} for a {size} prop.");
        return null;
    }

    // ---------- Building bits ----------

    /// <summary>A solid prop standing on the deck, facing the ship's centreline, that crew walk round.</summary>
    Transform Prop(string name, Vector3 floor, Vector3 size, Color color)
    {
        var root = new GameObject(name).transform;
        root.SetParent(placedProps, false);
        var face = new Vector3(-floor.x, 0f, 0f);
        root.SetPositionAndRotation(floor, Quaternion.LookRotation(face.sqrMagnitude > 0.01f ? -face.normalized : Vector3.back));
        Block(root, new Vector3(0f, size.y * 0.5f, 0f), size, color, true);
        var obstacle = root.gameObject.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.center = new Vector3(0f, size.y * 0.5f, 0f);
        obstacle.size = size;
        obstacle.carving = true;
        return root;
    }

    static Transform Block(Transform parent, Vector3 local, Vector3 size, Color color, bool collider)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        if (!collider) Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = Lit(color);
        return go.transform;
    }

    /// <summary>Words painted on a prop: a small world-space canvas, so it's hidden behind walls like anything else.</summary>
    void Words(Transform parent, Vector3 local, string text, float scale, Color color, int size, Quaternion? rot = null)
    {
        var canvas = new GameObject("Words", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var rt = (RectTransform)canvas.transform;
        rt.SetParent(parent, false);
        rt.localPosition = local;
        rt.localRotation = rot ?? Quaternion.identity;
        rt.localScale = Vector3.one * scale;
        rt.sizeDelta = new Vector2(600f, 200f);
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(rt, false);
        t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.text = text;
        t.raycastTarget = false;
        var tr = t.rectTransform;
        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one;
        tr.offsetMin = tr.offsetMax = Vector2.zero;
    }

    static readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();

    static Material Lit(Color c)
    {
        if (mats.TryGetValue(c, out var m) && m != null) return m;
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        m = new Material(shader) { color = c };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.25f);
        mats[c] = m;
        return m;
    }

    static Material Unlit(Color c)
    {
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        var m = new Material(shader) { color = c };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        return m;
    }

    void BuildPrompt()
    {
        var canvas = new GameObject("SideJobPrompt", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 29;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasRect = (RectTransform)canvas.transform;
        prompt = new GameObject("Prompt", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        prompt.SetParent(canvasRect, false);
        prompt.sizeDelta = new Vector2(340f, 46f);
        promptGroup = prompt.GetComponent<CanvasGroup>();
        promptGroup.alpha = 0f;
        promptGroup.blocksRaycasts = false;
        var back = UiShapes.Panel(prompt, "Back", new Color(0.03f, 0.04f, 0.07f, 0.75f));
        back.rectTransform.anchorMin = Vector2.zero; back.rectTransform.anchorMax = Vector2.one;
        back.rectTransform.offsetMin = back.rectTransform.offsetMax = Vector2.zero;
        promptText = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        promptText.transform.SetParent(prompt, false);
        var theme = UiTheme.Load();
        promptText.font = theme != null && theme.body != null ? theme.body : font;
        promptText.fontSize = 24;
        promptText.color = new Color(0.97f, 0.93f, 0.84f);
        promptText.alignment = TextAnchor.MiddleCenter;
        promptText.raycastTarget = false;
        var r = promptText.rectTransform;
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = r.offsetMax = Vector2.zero;
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    /// <summary>Calls back once any human player walks within range (a crate read in passing).</summary>
    class SeenWhenNear : MonoBehaviour
    {
        public float range = 1.6f;
        public System.Action onSeen;
        bool seen;

        void Update()
        {
            if (seen) return;
            foreach (var c in CrewRegistry.All)
                if (!c.IsBot && c is Component comp && Mathf.Abs(comp.transform.position.y - transform.position.y) <= 1.4f
                    && Flat(comp.transform.position - transform.position) < range)
                {
                    seen = true;
                    onSeen?.Invoke();
                    return;
                }
        }
    }
}
