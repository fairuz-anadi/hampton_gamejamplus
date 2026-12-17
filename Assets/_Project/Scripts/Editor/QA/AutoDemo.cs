using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// The game plays itself, from the intro film to the results, with captions that say what is happening and which key
/// is being pressed. For watching how everything works. Editor only: nothing here is in a build, and no game file or
/// scene is changed. It presses a made-up keyboard, so it goes through the same code a player does; the only help it
/// gets is that the next order waits while it shows an optional job, and a nudge free if it gets stuck on something.
///   In Unity:      Port > Watch The Game Play Itself
///   From outside:  Unity.exe -projectPath . -executeMethod AutoDemo.Run       (create Temp/AutoDemo.request if open)
///   Rehearsal:     Unity.exe -batchmode -projectPath . -executeMethod AutoDemo.RunBatch   (exits itself, 0 = reached results)
/// Every caption is also logged as "[Demo] ...". Add -demoShots to save pictures to QA_Captures/demo.
///   Film:          add -demoFilm (with RunBatch) to film the whole run at 1920x1080 with sound and no caption box, to
///                  QA_Captures/film/playthrough.mp4. The log says at which second of the film each step starts.
/// </summary>
[InitializeOnLoad]
public static class AutoDemo
{
    const string On = "AutoDemo.On", Batch = "AutoDemo.Batch", Request = "Temp/AutoDemo.request";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static AutoDemo()
    {
        EditorApplication.playModeStateChanged += OnPlayMode;
        EditorApplication.update += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || !System.IO.File.Exists(Request)) return;
            AssetDatabase.Refresh();
            if (EditorApplication.isCompiling) return;
            System.IO.File.Delete(Request);
            Run();
        };
    }

    [MenuItem("Port/Watch The Game Play Itself")]
    public static void Run()
    {
        SessionState.SetBool(On, true);
        PlayShip.Run();
    }

    public static void RunBatch()
    {
        SessionState.SetBool(On, true);
        SessionState.SetBool(Batch, true);
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }

    static void OnPlayMode(PlayModeStateChange change)
    {
        if (!SessionState.GetBool(On, false)) return;
        if (change == PlayModeStateChange.EnteredPlayMode) Begin();
        if (change == PlayModeStateChange.ExitingPlayMode) TidyUp();
    }

    // ---------- Set up and tidy up ----------

    static Keyboard kb;
    static readonly HashSet<Key> down = new HashSet<Key>();
    static InputSettings.BackgroundBehavior savedBackground;
    static InputSettings.EditorInputBehaviorInPlayMode savedEditorInput;
    static bool savedRunInBackground;
    static MonoBehaviour host;
    static Canvas panel;
    static Text title, body, keys;
    static string lastCaption;
    static float nextShot;
    static int shot, stuckNudges;

    static void Begin()
    {
        savedBackground = InputSystem.settings.backgroundBehavior;
        savedEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
        savedRunInBackground = Application.runInBackground;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        Application.runInBackground = true;
        kb = InputSystem.AddDevice<Keyboard>("AutoDemoKeyboard");
        down.Clear();
        stuckNudges = shot = 0;
        nextShot = 0f;
        lastCaption = null;
        player = null;
        cam = null;
        BuildPanel();
        if (Filming)
        {
            PlayModeWindow.SetCustomRenderingResolution(1920, 1080, "Film"); // the HUD lays itself out for the film's size
            panel.GetComponent<CanvasGroup>().alpha = 0f;
        }
        host.StartCoroutine(Demo());
        host.StartCoroutine(Pager());
        host.StartCoroutine(EveryFrame());
    }

    static SequenceRecorder film;
    static readonly string FilmFolder = System.IO.Path.GetFullPath("QA_Captures/film");

    static bool Filming => Environment.GetCommandLineArgs().Contains("-demoFilm");

    /// <summary>
    /// The clock the demo waits on. Filming is slower than real time on a laptop, so then it's the film's own clock
    /// (30 frames a second): what takes a second in the film takes a second of the demo's patience.
    /// </summary>
    static float Now => film != null ? Time.frameCount / 30f : Time.realtimeSinceStartup;

    static void StartFilm()
    {
        System.IO.Directory.CreateDirectory(FilmFolder);
        film = SequenceRecorder.Begin("ffmpeg", FilmFolder + "/video_only.mp4", FilmFolder + "/audio.f32", 1920, 1080, 30);
        film.Recording = true;
        Debug.Log($"[Demo] filming, screen {Screen.width}x{Screen.height}, sound {film.SampleRate} Hz, {film.Channels} ch {film.Error}");
    }

    static void EndFilm()
    {
        if (film == null) return;
        Debug.Log($"[Demo] film: {film.VideoTime:0} s, {film.FramesLate} of {film.FramesRecorded} frames late, worst {film.WorstFrame:0.00} s, sound peak {film.AudioPeak:0.00} {film.Error}");
        int rate = film.SampleRate, channels = film.Channels;
        film.End();
        film = null;
        var join = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ffmpeg",
            $"-y -loglevel error -i \"{FilmFolder}/video_only.mp4\" -f f32le -ar {rate} -ac {channels} -i \"{FilmFolder}/audio.f32\" -c:v copy -c:a aac -b:a 256k \"{FilmFolder}/playthrough.mp4\"")
            { UseShellExecute = false, CreateNoWindow = true });
        join.WaitForExit(120000);
    }

    static void TidyUp()
    {
        EndFilm();
        SessionState.SetBool(On, false);
        InputSystem.settings.backgroundBehavior = savedBackground;
        InputSystem.settings.editorInputBehaviorInPlayMode = savedEditorInput;
        Application.runInBackground = savedRunInBackground;
        if (kb != null && kb.added) InputSystem.RemoveDevice(kb);
        kb = null;
    }

    static void BuildPanel()
    {
        var canvas = new GameObject("[AutoDemo]", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup)).GetComponent<Canvas>();
        Object.DontDestroyOnLoad(canvas.gameObject);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30000;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        panel = canvas;
        // Runs the coroutines, on its own object: the ending film switches every canvas off, and that would stop them.
        // (Any runtime behaviour will do; one written in an Editor folder can't be added.)
        host = new GameObject("[AutoDemoHost]").AddComponent<LayoutElement>();
        Object.DontDestroyOnLoad(host.gameObject);
        var group = canvas.GetComponent<CanvasGroup>();
        group.blocksRaycasts = group.interactable = false;

        var box = new GameObject("Box", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter)).GetComponent<RectTransform>();
        box.SetParent(canvas.transform, false);
        box.anchorMin = box.anchorMax = box.pivot = new Vector2(1f, 0.5f);
        box.anchoredPosition = new Vector2(-24f, -20f);
        box.sizeDelta = new Vector2(430f, 100f);
        var back = box.GetComponent<Image>();
        back.sprite = UiShapes.Rounded;
        back.type = Image.Type.Sliced;
        back.color = new Color(0.03f, 0.05f, 0.09f, 0.9f);
        var layout = box.GetComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(22, 22, 16, 18);
        layout.spacing = 8f;
        layout.childForceExpandHeight = false;
        box.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        title = Line(box, 27, new Color(1f, 0.8f, 0.35f), FontStyle.Bold);
        body = Line(box, 24, Color.white, FontStyle.Normal);
        keys = Line(box, 22, new Color(0.5f, 0.95f, 0.85f), FontStyle.Bold);
    }

    static Text Line(Transform parent, int size, Color colour, FontStyle style)
    {
        var t = new GameObject("Line", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.fontStyle = style;
        t.color = colour;
        t.lineSpacing = 1.08f;
        t.raycastTarget = false;
        return t;
    }

    static void Say(string head, string text)
    {
        title.text = head;
        body.text = text;
        if (head + text == lastCaption) return;
        lastCaption = head + text;
        var m = MeterSystem.Instance;
        Debug.Log($"[Demo] {(film != null ? film.VideoTime : Now):0.0}s {head} | {text.Replace('\n', ' ')}" + (m != null ? $"  (Captain {m.CaptainTrust}, Safety {m.ShipSafety}, Crew {m.CrewTrust})" : ""));
    }

    // ---------- The made-up keyboard ----------

    static void Hold(Key key, bool on)
    {
        if (kb == null || (on ? !down.Add(key) : !down.Remove(key))) return;
        InputSystem.QueueStateEvent(kb, new KeyboardState(down.ToArray()));
    }

    static void ReleaseAll() { foreach (var k in down.ToArray()) Hold(k, false); }

    static IEnumerator Tap(Key key, float seconds = 0.15f)
    {
        Hold(key, true);
        yield return Wait(seconds);
        Hold(key, false);
        yield return Wait(0.12f);
    }

    static IEnumerator Wait(float seconds)
    {
        for (float until = Now + seconds; Now < until;) yield return null;
    }

    static IEnumerator EveryFrame()
    {
        bool shots = Environment.GetCommandLineArgs().Contains("-demoShots");
        while (true)
        {
            if (kb != null) kb.MakeCurrent(); // the Captain, the cards and the menus read the keyboard used last
            if (panel != null) { panel.gameObject.SetActive(true); panel.enabled = true; }
            // Out of the way of a story note, which opens in the same place.
            bool note = player != null && ClueCloseUp.IsOpenFor(Me);
            ((RectTransform)title.transform.parent).anchoredPosition = new Vector2(-24f, note ? -250f : -20f);
            var names = down.Select(k => k.ToString().Replace("Digit", "").ToUpper()).ToArray();
            keys.text = names.Length > 0 ? "KEY   " + string.Join("  +  ", names) : " ";
            if (shots && Now > nextShot)
            {
                nextShot = Now + 12f;
                System.IO.Directory.CreateDirectory("QA_Captures/demo");
                ScreenCapture.CaptureScreenshot($"QA_Captures/demo/{shot++:000}.png");
            }
            yield return null;
        }
    }

    /// <summary>Reads the Captain's boxes at a reading pace and presses Space; closes the cards that stop the game.</summary>
    static IEnumerator Pager()
    {
        while (true)
        {
            yield return null;
            if (State < GameState.Part1 || State >= GameState.Results || IntroCard.IsShowing || PartCard.IsShowing) continue;
            if (ChoiceFeedback.IsShowing)
            {
                yield return Wait(4.5f);
                if (ChoiceFeedback.IsShowing) yield return Tap(Key.Space);
                yield return Wait(0.4f);
                continue;
            }
            var captain = CaptainDirector.Instance;
            if (captain == null || captain.IsQuiet || captain.IsTyping || captain.HoldingForOrder) continue;
            string text = captain.VisibleText;
            yield return Wait(1.6f);
            if (captain != null && !captain.IsTyping && !captain.IsQuiet && !captain.HoldingForOrder && captain.VisibleText == text && !ChoiceFeedback.IsShowing)
                yield return Tap(Key.Space);
        }
    }

    // ---------- The player ----------

    static PlayerController player;
    static Interactor hands;
    static ThirdPersonMover mover;
    static AutoFollowCamera cam;
    static readonly FieldInfo LookYaw = typeof(AutoFollowCamera).GetField("lookYaw", Any), LookPitch = typeof(AutoFollowCamera).GetField("lookPitch", Any);
    static readonly FieldInfo NextIssueAt = typeof(OrderDirector).GetField("nextIssueAt", Any);

    static bool FindPlayer()
    {
        if (player == null)
        {
            player = Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None).FirstOrDefault();
            if (player == null) return false;
            hands = player.GetComponent<Interactor>();
            mover = player.GetComponent<ThirdPersonMover>();
        }
        if (cam == null) cam = Object.FindAnyObjectByType<AutoFollowCamera>();
        return cam != null;
    }

    static ICrewActor Me => player.GetComponent<ICrewActor>();
    static Vector3 At => player.transform.position;
    static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
    static GameState State => GameManager.Instance != null ? GameManager.Instance.State : GameState.Menu;
    static ActiveOrder MyOrder => OrderDirector.Instance != null && player != null ? OrderDirector.Instance.GetOrderFor(Me) : null;
    static bool Frozen => Time.timeScale <= 0f || ChoiceFeedback.IsShowing || PartCard.IsShowing || IntroCard.IsShowing;

    static void Look(Vector3 at)
    {
        var d = at - At;
        if (d.x * d.x + d.z * d.z < 0.01f || cam == null) return;
        LookYaw.SetValue(cam, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg);
        LookPitch.SetValue(cam, 0f);
    }

    static float YawTo(Vector3 at)
    {
        var d = at - At;
        return Mathf.DeltaAngle(cam.Yaw, Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg);
    }

    static bool PathTo(Vector3 to, NavMeshPath path) =>
        NavMesh.SamplePosition(At, out var a, 1.5f, NavMesh.AllAreas) && NavMesh.CalculatePath(a.position, to, NavMesh.AllAreas, path)
        && path.status == NavMeshPathStatus.PathComplete;

    /// <summary>The nearest walkable spot about r metres from a thing, the one with the shortest walk.</summary>
    static bool Beside(Vector3 thing, float r, out Vector3 spot)
    {
        spot = thing;
        float best = float.MaxValue;
        var path = new NavMeshPath();
        for (int i = 0; i < 12; i++)
        {
            var p = thing + Quaternion.Euler(0f, i * 30f, 0f) * Vector3.forward * r;
            if (!NavMesh.SamplePosition(p, out var hit, 1.2f, NavMesh.AllAreas) || Flat(hit.position, thing) > r + 0.25f || !PathTo(hit.position, path)) continue;
            float length = 0f;
            for (int c = 1; c < path.corners.Length; c++) length += Vector3.Distance(path.corners[c - 1], path.corners[c]);
            if (length < best) { best = length; spot = hit.position; }
        }
        return best < float.MaxValue;
    }

    static bool arrived;

    /// <summary>Walks there as a player would: look along the way, hold W. Sets arrived. stop = give up early.</summary>
    static IEnumerator Walk(Vector3 to, float near = 0.35f, Func<bool> stop = null)
    {
        arrived = false;
        var path = new NavMeshPath();
        if (NavMesh.SamplePosition(to, out var goal, 2f, NavMesh.AllAreas)) to = goal.position;
        float repathAt = 0f, checkAt = Time.time + 1.5f, giveUp = Time.time + 60f;
        var checkFrom = At;
        int stuck = 0, corner = 1;
        while (player != null && State < GameState.Results)
        {
            if (stop != null && stop()) break;
            if (Frozen) { Hold(Key.W, false); checkAt = Time.time + 1.5f; checkFrom = At; yield return null; continue; }
            if (Flat(At, to) < near && Mathf.Abs(At.y - to.y) < 1.5f) { arrived = true; break; }
            if (Time.time >= repathAt)
            {
                repathAt = Time.time + 0.7f;
                if (PathTo(to, path)) corner = 1;
            }
            var next = path.corners.Length > 1 ? path.corners[Mathf.Min(corner, path.corners.Length - 1)] : to;
            if (corner < path.corners.Length - 1 && Flat(At, next) < 0.4f) { corner++; continue; }
            Look(next);
            Hold(Key.W, Mathf.Abs(YawTo(next)) < 32f);

            if (Time.time > checkAt)
            {
                if (Vector3.Distance(checkFrom, At) < 0.35f)
                {
                    stuck++;
                    var side = stuck % 2 == 0 ? Key.A : Key.D;
                    Hold(Key.W, false);
                    if (stuck >= 4)
                    {
                        // Somebody or something is in the way and stepping aside didn't help: put them back on the path.
                        stuckNudges++;
                        Debug.Log($"[Demo] stuck at {At}, going to {to}: moved along");
                        mover.Teleport(Vector3.MoveTowards(next, At, 0.2f) + Vector3.up * 0.1f, cam.Yaw);
                        stuck = 0;
                    }
                    else { Hold(side, true); yield return Wait(0.45f); Hold(side, false); }
                    repathAt = 0f;
                }
                checkAt = Time.time + 1.5f;
                checkFrom = At;
            }
            if (Time.time > giveUp) { Debug.Log($"[Demo] gave up walking to {to} from {At}"); break; }
            yield return null;
        }
        Hold(Key.W, false);
    }

    static Station StationFor(StationType type) => StationRegistry.Get(type) as Station;

    static Vector3 WorkSpot(Station s)
    {
        var path = new NavMeshPath();
        foreach (var t in s.GetComponentsInChildren<Transform>())
            if (t.name.StartsWith("WorkSpot_") && NavMesh.SamplePosition(t.position, out var hit, 1f, NavMesh.AllAreas) && PathTo(hit.position, path)) return hit.position;
        return Beside(s.Position, 1.4f, out var b) ? b : s.Position;
    }

    static IEnumerator FaceFor(Vector3 at, float seconds)
    {
        for (float until = Now + seconds; Now < until;) { Look(at); yield return null; }
    }

    // ---------- The show ----------

    static IEnumerator Demo()
    {
        if (Filming) { yield return null; yield return null; StartFilm(); }
        Say("DEMO", "The game will now play itself.\nSit back and watch. This box tells you what is going on.");
        if (SceneManager.GetActiveScene().name != "MainMenu") { SceneManager.LoadScene("MainMenu"); yield return null; yield return null; }
        if (OnlyFinish)
        {
            PlayerSlots.Clear();
            PlayerSlots.Join(kb);
            yield return Wait(1f);
            SceneManager.LoadScene("Ship");
        }
        else yield return Menu();
        while (State < GameState.Part1 || !FindPlayer()) yield return null;
        yield return Voyage();
        yield return Iceberg();
        yield return TheEnd();
    }

    /// <summary>-demoIceberg: straight to the ship and the iceberg, to rehearse the finish quickly.</summary>
    static bool OnlyFinish => Environment.GetCommandLineArgs().Contains("-demoIceberg");

    static IEnumerator Menu()
    {
        OpeningDirector opening = null;
        while ((opening = Object.FindAnyObjectByType<OpeningDirector>()) == null) yield return null;
        yield return Wait(4f);
        if (opening.State == OpeningDirector.Phase.Intro)
            Say("1. THE INTRO", "A short film shows the ship and tells the story.\nPlayers can skip it with Space. I will let it run (about 1 minute).");
        while (opening != null && opening.State != OpeningDirector.Phase.Menu) yield return null;
        yield return Wait(1.5f);
        Say("2. THE MENU", "Up to 3 people can play together.\nComputer crew fill the empty places, so there are always 4 on board.");
        yield return Wait(6f);
        PlayerSlots.Clear();
        PlayerSlots.Join(kb);
        var menu = Object.FindAnyObjectByType<OpeningMenu>();
        Say("2. THE MENU", "I press Begin Voyage. Each player can type a name. The Captain will call them by it.");
        if (menu != null) typeof(OpeningMenu).GetMethod("OnBeginClicked", Any).Invoke(menu, null);
        yield return Wait(4f);
        for (int i = 0; i < 5 && menu != null && menu.NamesOpen; i++) { yield return Tap(Key.Enter); yield return Wait(0.6f); }
        if (opening != null && opening.State == OpeningDirector.Phase.Menu) opening.Begin();
    }

    static readonly HashSet<string> told = new HashSet<string>();
    static int extra, iceTries;
    static float factAt;

    static IEnumerator Voyage()
    {
        told.Clear();
        extra = iceTries = 0;
        factAt = 0f;
        yield return Wait(1f);
        Say("3. THE KEYS", "W A S D = walk, mouse = look\nE = work or pick up\nR = tell the Captain \"done\"\nX = say no\nQ = call for help");
        yield return Wait(9f);
        while (IntroCard.IsShowing) { yield return Tap(Key.Enter); yield return Wait(0.5f); }
        Say("4. PART ONE", "You are crew on a ship. The Captain gives orders over the speaker.\nSpace shows his next line.");
        yield return Wait(5f);

        if (OnlyFinish) GameManager.Instance.StartIceberg();
        bool atWheel = false;
        while (State < GameState.Iceberg)
        {
            yield return null;
            if (Frozen || !FindPlayer()) continue;
            if (State == GameState.Part2 && told.Add("part2"))
            {
                Say("PART TWO", "Now the Captain is drinking. Some of his orders are BAD for the ship.\nFrom here you must think before you obey.");
                yield return Wait(6f);
            }
            if (State == GameState.Part3 && told.Add("part3"))
            {
                Say("PART THREE", "The last part. One final order, then the truth comes out.");
                yield return Wait(4f);
            }
            if (MusterVote.Instance != null && MusterVote.Instance.IsRunning && !MusterVote.Instance.Votes.ContainsKey(Me.Seat)) { yield return Vote(); continue; }
            if (Me.IsLockedOut)
            {
                Say("LOCKED OUT", "The crew voted against me. I can't work for a minute.\nOne computer crew member is secretly breaking things. The vote is for catching him.");
                yield return Wait(1f);
                continue;
            }

            var order = MyOrder;
            if (order != null) { yield return DoOrder(order); continue; }

            var od = OrderDirector.Instance;
            if (od != null && od.AllOrdersDone)
            {
                if (!atWheel)
                {
                    atWheel = true;
                    Say("THE TRUTH", "All the orders are over. The Captain now tells the truth about this voyage.\nI walk to the ship's wheel, because the iceberg is next.");
                    var wheel = StationFor(StationType.Wheel);
                    if (wheel != null) yield return Walk(WorkSpot(wheel), 0.6f, () => State >= GameState.Iceberg);
                }
                continue;
            }
            yield return Between();
        }
        ReleaseAll();
    }

    static IEnumerator Vote()
    {
        Say("A VOTE", "The crew think someone is breaking things on purpose, and they are right: one of them is.\nF picks who to blame. The person with most votes can't work for 60 seconds.");
        yield return Wait(2f);
        yield return Tap(Key.F);
        yield return Wait(3f);
    }

    // ---------- Orders ----------

    static readonly Dictionary<StationType, string> Where = new Dictionary<StationType, string>
    {
        { StationType.Boiler, "the boiler room" }, { StationType.Wheel, "the ship's wheel" },
        { StationType.Doors, "the door levers" }, { StationType.Wireless, "the wireless desk" },
    };

    enum Plan { Obey, Fake, Refuse, ObeyBad }

    static Plan PlanFor(OrderData d)
    {
        if (d.name.StartsWith("04")) return Plan.Fake;
        if (d.name.StartsWith("07")) return Plan.ObeyBad;
        return d.IsOff ? Plan.Refuse : Plan.Obey;
    }

    static IEnumerator DoOrder(ActiveOrder order)
    {
        var d = order.Data;
        var plan = PlanFor(d);
        string head = $"ORDER: {d.resultsLine}";
        Func<bool> over = () => order.IsResolved || State >= GameState.Iceberg;

        if (plan == Plan.Refuse)
        {
            Say(head, d.kind == OrderKind.Final
                ? "His last order: full speed in the dark. That is madness, so I will say no."
                : "This is a BAD order. Doing it makes the ship less safe, so I will say no.");
            yield return Wait(6f);
            if (over()) yield break;
            Say(head, "X = say no.\nThe Captain trusts me less, but the ship is safer.\nSaying no to GOOD orders 3 times in a row gets you thrown overboard!");
            yield return Tap(Key.X, 0.25f);
            yield return AfterChoice(order);
            yield break;
        }

        if (d.isCarry)
        {
            yield return Carry(order, head, over);
        }
        else
        {
            var station = StationFor(d.station);
            Say(head, plan == Plan.Fake
                ? $"The job is at {Where[d.station]}. This time I will CHEAT, so you can see what happens.\nI walk there but do no work."
                : plan == Plan.ObeyBad
                    ? "This is a BAD order: he wants an ice warning hidden. I will obey this one, so you can see what it costs."
                    : $"The job is at {Where[d.station]}. The pointer on screen shows the way.\nThe clock shows how long I have.");
            yield return Walk(WorkSpot(station), 0.6f, over);
            if (over()) { yield return AfterChoice(order); yield break; }
            yield return FaceFor(station.Position, 0.6f);
            if (plan == Plan.Fake)
            {
                Say(head, "R = \"It's done!\" But the light here is still red, so that is a lie.\nThe Captain may find out later, and the ship gets less safe.");
                yield return Wait(3f);
                if (!over()) yield return Tap(Key.R, 0.25f);
                yield return AfterChoice(order);
                yield break;
            }
            yield return Work(station, head, over);
        }
        if (over()) { yield return AfterChoice(order); yield break; }
        Say(head, "The light turned green: the work is done.\nR = tell the Captain.");
        yield return Wait(1.2f);
        for (int i = 0; i < 4 && !over(); i++) { yield return Tap(Key.R, 0.25f); yield return Wait(0.4f); }
        yield return AfterChoice(order, plan == Plan.ObeyBad);
    }

    static IEnumerator Work(Station station, string head, Func<bool> over)
    {
        float helpAt = 0f;
        while (!over() && !(station.IsDone && !station.IsBroken))
        {
            if (Frozen) { ReleaseAll(); yield return null; continue; }
            if (Vector3.Distance(At, station.Position) > 2.3f) { Hold(Key.E, false); yield return Walk(WorkSpot(station), 0.6f, over); yield return null; continue; }
            Look(station.Position);
            bool two = station.NeededHolders > 1;
            if (two && station.ActiveHolders < station.NeededHolders && Time.time > helpAt)
            {
                Say(head, station.IsBroken
                    ? "Someone has broken this! It needs fixing first. Q = call a crewmate to help."
                    : "This job needs TWO people. Q = call a crewmate to help.");
                Hold(Key.E, false);
                yield return Tap(Key.Q, 0.25f);
                helpAt = Time.time + 9f;
                Hold(Key.E, true);
                yield return Wait(2f);
                continue;
            }
            if (!two || station.ActiveHolders >= station.NeededHolders)
                Say(head, station.IsBroken ? "It is broken. Hold E to fix it." : "Hold E to work until the bar is full.");
            else Say(head, "I hold E and wait for my crewmate. They are walking here now.");
            Hold(Key.E, true);
            yield return null;
        }
        Hold(Key.E, false);
    }

    static IEnumerator Carry(ActiveOrder order, string head, Func<bool> over)
    {
        var item = Object.FindObjectsByType<CarryItem>(FindObjectsSortMode.None).FirstOrDefault(c => c.Order == order.Data);
        var desk = StationFor(order.Data.deliverTo);
        if (item == null || desk == null) { Debug.Log("[Demo] no item or desk for " + order.Data.name); yield break; }
        Say(head, $"A carrying job. The thing to pick up has a gold outline.\nI get it, then take it to {Where[order.Data.deliverTo]}.");
        while (!over() && !(desk.IsDone && !desk.IsBroken))
        {
            yield return null;
            if (Frozen) continue;
            if (!hands.IsCarrying)
            {
                if (Beside(item.Position, 0.85f, out var spot)) yield return Walk(spot, 0.3f, over);
                if (over()) yield break;
                yield return FaceFor(item.Position, 0.5f);
                Say(head, "E = pick it up.");
                yield return Tap(Key.E, 0.25f);
                yield return Wait(0.4f);
                continue;
            }
            if (Vector3.Distance(At, desk.Position) > 2.2f)
            {
                Say(head, $"Got it. Now I carry it to {Where[order.Data.deliverTo]}.");
                yield return Walk(WorkSpot(desk), 0.6f, over);
                continue;
            }
            if (desk.IsBroken)
            {
                yield return Tap(Key.E, 0.25f);
                yield return Work(desk, head, () => over() || !desk.IsBroken);
                continue;
            }
            Look(desk.Position);
            Say(head, "I just stand here and it gets handed over.");
        }
    }

    static IEnumerator AfterChoice(ActiveOrder order, bool bad = false)
    {
        yield return Wait(0.5f);
        var m = MeterSystem.Instance;
        var last = RunRecord.Choices.LastOrDefault(c => c.order == order.Data);
        if (last == null || m == null) yield break;
        string S(int n) => n > 0 ? "+" + n : n.ToString();
        string what = last.choice switch
        {
            Choice.Obey => bad ? "I did the bad order. Look how much Safety it cost!" : "Job done.",
            Choice.Fake => "I lied about the work.",
            Choice.Refuse => "I said no.",
            _ => "I was too slow, and the order ran out.",
        };
        Say("WHAT CHANGED", $"{what}\nCaptain's trust {S(last.delta.captainTrust)}  (now {m.CaptainTrust})\nShip's safety {S(last.delta.shipSafety)}  (now {m.ShipSafety})\nCrew's trust {S(last.delta.crewTrust)}  (now {m.CrewTrust})");
        Debug.Log($"[Demo] RESULT {order.Data.name}: {last.choice}, {order.TimeLeft:0}s left");
        yield return Wait(5f);
    }

    // ---------- Between orders ----------

    /// <summary>The next order waits a little while an optional job is being shown (the demo only).</summary>
    static void HoldOrders(float seconds)
    {
        var od = OrderDirector.Instance;
        if (od != null) NextIssueAt.SetValue(od, Mathf.Max((float)NextIssueAt.GetValue(od), Time.time + seconds));
    }

    static bool Busy() => MyOrder != null || State >= GameState.Part3;

    static IEnumerator Between()
    {
        var ice = IceWarningCarry.All.FirstOrDefault(w => w.IsWaiting && !w.IsCarried);
        if (ice != null && !told.Contains("ice") && iceTries < 3) { iceTries++; yield return IceWarning(ice); yield break; }
        if (CaptainDirector.Instance != null && !CaptainDirector.Instance.IsQuiet) yield break; // he's still talking

        var job = SideJobs.Instance != null ? SideJobs.Instance.Current : null;
        switch (extra)
        {
            case 0:
                extra++;
                Say("THE THREE BARS", "Captain's trust: does he like me?\nShip's safety: will the ship survive?\nCrew's trust: do the others like me?\nThey decide the ending, so watch them.");
                yield return Wait(8f);
                break;
            case 1:
                extra++;
                yield return TalkToCaptain();
                break;
            case 2:
                if (job == null) break;
                extra++;
                if (job.Title.Contains("locker")) yield return Crates(job);
                break;
            case 3:
                if (job == null || !job.Title.Contains("lamp")) break;
                extra++;
                yield return Lamp();
                break;
            case 4:
                extra++;
                Say("THE SABOTEUR", "One of the computer crew is secretly breaking things.\nWhen something breaks, hold E there to fix it.\nRing the bell with F to start a vote against someone.");
                yield return Wait(9f);
                break;
            default:
                if (Time.time < factAt) break;
                var facts = State == GameState.Part1 ? PartOneFacts : PartTwoFacts;
                Say("GOOD TO KNOW", facts[extra++ % facts.Length]);
                factAt = Time.time + 11f;
                break;
        }
    }

    static readonly string[] PartOneFacts =
    {
        "Orders come every 25 to 50 seconds.\nIn between, players can explore, talk to the Captain, or do the teal optional jobs.",
        "Doing an order quickly earns 2 extra points of the Captain's trust.",
        "If the Captain finds out I lied about a job, his trust drops by 10.",
    };
    static readonly string[] PartTwoFacts =
    {
        "Good and bad orders look the same on screen. Players must listen to what he really asks for.",
        "Every time an ice warning is lost, the ship gets less safe. Other crew members can carry them too.",
        "Up to 3 real players can share the jobs. With friends, you can argue about which orders to obey!",
        "Refusing a BAD order never gets you thrown overboard. Refusing good ones does.",
    };

    static IEnumerator TalkToCaptain()
    {
        var captain = CaptainOnDeck.Instance;
        if (captain == null || !Beside(captain.Position, 1.3f, out _)) { Debug.Log("[Demo] can't walk to the Captain just now"); yield break; }
        Say("THE CAPTAIN", "He also walks around the ship. I will go and talk to him.");
        for (int i = 0; i < 8 && !Busy() && !CaptainTalk.IsOpen; i++)
        {
            HoldOrders(6f);
            if (Beside(captain.Position, 1.2f, out var spot)) yield return Walk(spot, 0.4f, () => { HoldOrders(6f); return Busy() || Flat(At, captain.Position) < 1.5f; });
            yield return FaceFor(captain.Position, 0.3f);
            if (Flat(At, captain.Position) < 1.8f) { yield return Tap(Key.E, 0.2f); yield return Wait(0.4f); }
        }
        if (!CaptainTalk.IsOpen) { Debug.Log("[Demo] the talk didn't open"); yield break; }
        Say("THE CAPTAIN", "E = talk, and E again for his next line.\nThis is just for fun. It changes nothing.");
        for (int i = 0; i < 6 && CaptainTalk.IsOpen && !Busy(); i++) { HoldOrders(6f); yield return Wait(3f); if (CaptainTalk.IsOpen) yield return Tap(Key.E, 0.2f); }
    }

    static IEnumerator Crates(SideJobs.Job job)
    {
        const string Head = "OPTIONAL JOB: the locker";
        Say(Head, "Teal things are optional jobs. Here I must find 3 crates with numbers on them and add them up.");
        Func<bool> stop = () => { HoldOrders(8f); return Busy(); };
        for (int i = 1; i <= 3; i++)
        {
            var crate = GameObject.Find($"SideJob_Crate{i}");
            if (crate == null || !Beside(crate.transform.position, 1.15f, out var spot)) { Debug.Log($"[Demo] can't reach crate {i}"); yield break; }
            yield return Walk(spot, 0.3f, stop);
            if (Busy()) yield break;
            Say(Head, $"Crate {i} of 3 found. Its number is painted on it.");
            yield return FaceFor(crate.transform.position, 2.5f);
        }
        Say(Head, "Now to the locker, to type in the total.");
        var locker = job.Lock;
        yield return Walk(locker.position - locker.forward * 1.1f, 0.3f, stop);
        yield return FaceFor(locker.position, 0.5f);
        HoldOrders(25f);
        yield return Tap(Key.E, 0.2f);
        yield return Wait(1f);
        if (!CodeLock.IsOpen) { Debug.Log("[Demo] the locker's lock didn't open"); yield break; }
        Say(Head, $"The three numbers add up to {job.Code}. I type it in and press Enter.");
        yield return Wait(1.5f);
        foreach (char c in job.Code) { yield return Tap(c == '0' ? Key.Digit0 : Key.Digit1 + (c - '1'), 0.2f); yield return Wait(0.5f); }
        yield return Tap(Key.Enter, 0.2f);
        yield return Wait(2f);
        Say(Head, job.Done ? "It opens! Each optional job shows a small piece of the story." : "Hmm, that was not it.");
        yield return CloseNote(5f);
    }

    static IEnumerator CloseNote(float read)
    {
        yield return Wait(read);
        for (int i = 0; i < 4 && ClueCloseUp.IsOpenFor(Me); i++) { yield return Tap(Key.E, 0.2f); yield return Wait(0.8f); }
    }

    static IEnumerator Lamp()
    {
        const string Head = "OPTIONAL JOB: the flashing lamp";
        var box = GameObject.Find("SideJob_SignalBox");
        if (box == null) yield break;
        Say(Head, "The pointer shows a flashing lamp at the front of the ship. Another ship is sending us a message.");
        yield return Walk(box.transform.position - box.transform.forward * 1.1f, 0.35f, () => { HoldOrders(8f); return Busy(); });
        if (!arrived) yield break;
        yield return FaceFor(box.transform.position, 0.5f);
        HoldOrders(10f);
        yield return Tap(Key.E, 0.2f);
        yield return Wait(0.6f);
        if (!SignalGame.IsOpen) { Debug.Log("[Demo] the signal game didn't open"); yield break; }
        Say(Head, "The lamp flashes colours. I must copy them in the same order.\n1 = red   2 = green   3 = white");
        var game = Object.FindAnyObjectByType<SignalGame>();
        FieldInfo F(string n) => typeof(SignalGame).GetField(n, Any);
        float until = Now + 70f;
        while (SignalGame.IsOpen && Now < until)
        {
            HoldOrders(8f);
            if (F("phase").GetValue(game).ToString() == "Repeat")
            {
                var run = (int[])F("run").GetValue(game);
                int typed = (int)F("typed").GetValue(game);
                if (typed < run.Length) { int press = run[typed]; yield return Wait(0.35f); yield return Tap(Key.Digit1 + press, 0.15f); }
            }
            yield return null;
        }
        Say(Head, "All three rounds right. The message is received!");
        yield return CloseNote(5f);
    }

    static IEnumerator IceWarning(IceWarningCarry note)
    {
        const string Head = "AN ICE WARNING";
        Say(Head, "A real warning has come in by radio: ice ahead! It is NOT one of the Captain's orders.\nTaking it to the bridge makes the ship safer.");
        Func<bool> gone = () => { HoldOrders(8f); return State >= GameState.Part3 || (!note.IsWaiting && !hands.IsCarrying); };
        for (int i = 0; i < 4 && !gone() && !hands.IsCarrying; i++)
        {
            if (Beside(note.Position, 0.9f, out var spot)) yield return Walk(spot, 0.35f, () => gone() || note.IsCarried);
            if (note.IsCarried && !hands.IsCarrying) { Say(Head, "A computer crew member got there first and is taking it. That helps the ship too."); yield return Wait(5f); yield break; }
            yield return FaceFor(note.Position, 0.4f);
            yield return Tap(Key.E, 0.25f);
            yield return Wait(0.2f);
        }
        if (!hands.IsCarrying) { Say(Head, "Too late this time. The warning was lost."); yield return Wait(4f); yield break; }
        var bridge = GameObject.Find("DropPoint_Bridge");
        var to = bridge != null ? bridge.transform.position : StationFor(StationType.Wheel).Position;
        Say(Head, "I have the note. I must reach the bridge before time runs out.");
        yield return Walk(to, 0.9f, gone);
        bool inTime = arrived && note.IsWaiting;
        yield return Tap(Key.E, 0.25f);
        yield return Wait(0.4f);
        if (inTime && !note.IsWaiting) told.Add("ice");
        Say(Head, inTime && !note.IsWaiting ? "Delivered! The ship is safer now." : "Too late this time. The warning was lost.");
        yield return Wait(5f);
    }

    // ---------- Iceberg and ending ----------

    static IEnumerator Iceberg()
    {
        ReleaseAll();
        var berg = Object.FindAnyObjectByType<IcebergSequence>();
        var wheel = StationFor(StationType.Wheel);
        Say("THE ICEBERG", "We are going to hit it! Players have 30 seconds at the wheel.\nThe surprise: hitting it STRAIGHT ON is the safest. Turning away tears the side open.");
        while (State == GameState.Iceberg && berg != null && wheel != null && player != null)
        {
            yield return null;
            if (berg.SecondsLeft <= 0f) { ReleaseAll(); continue; }
            if (Vector3.Distance(At, wheel.Position) > 2.3f)
            {
                ReleaseAll();
                yield return Walk(WorkSpot(wheel), 0.6f, () => State != GameState.Iceberg || berg.SecondsLeft <= 0f);
                continue;
            }
            if (berg.SecondsLeft < 24f) Say("THE ICEBERG", wheel.IsBroken ? "The wheel is jammed! Hold E to fix it." : "Hold E to grip the wheel, and A or D to turn.\nI bring the marker to the middle and keep it there.");
            Hold(Key.E, true);
            float h = berg.Heading;
            Hold(Key.A, hands.IsSteering && h > 1.2f);
            Hold(Key.D, hands.IsSteering && h < -1.2f);
        }
        ReleaseAll();
    }

    static IEnumerator TheEnd()
    {
        while (State != GameState.Results && SceneManager.GetActiveScene().name != "Results") yield return null;
        yield return Wait(1f);
        string how = RunRecord.Ending switch
        {
            Ending.WhatIf => "This is the BEST ending. We hit it straight on and the ship was safe enough, so everybody lives.",
            Ending.ManySaved => "This is the middle ending. The ship sinks, but many people are saved.",
            Ending.CaptainWins => "This is the bad ending. The Captain got his record, and the ship paid for it.",
            _ => "This is the ending for saying no too often: thrown overboard.",
        };
        Say("THE ENDING", $"{how}\nThere are 4 endings. Your choices, the three bars and the steering decide which one you get.");
        Debug.Log($"[Demo] Ending: {RunRecord.Ending}, safety {RunRecord.FinalShipSafety}, nudges {stuckNudges}");
        yield return Wait(3f);
        float logAt = 0f;
        while (EndingCinematic.Playing)
        {
            if (Now > logAt)
            {
                logAt = Now + 5f;
                Debug.Log($"[Demo] film: shot {EndingCinematic.Shot}, {EndingCinematic.Elapsed:0.0}s, time scale {Time.timeScale}, frame {Time.deltaTime * 1000f:0} ms");
            }
            yield return null;
        }
        yield return Wait(1f);
        Say("THE RESULTS", "The last page lists every order and what I did: obeyed, lied, or said no.\nIt also shows who was secretly breaking things.");
        yield return Wait(20f);
        Say("THE END", "That was the whole game.\nTo play it yourself: stop Play, then press Play again.");
        EndFilm();
        Debug.Log("[Demo] finished");
        if (SessionState.GetBool(Batch, false)) { EditorApplication.ExitPlaymode(); EditorApplication.delayCall += () => EditorApplication.Exit(0); }
    }
}
