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
/// Plays Ship with one keyboard player who says no three times in a row (the X key, the game's own refuse input),
/// (or, by default, lets the third run out: the last-chance countdown to zero) and films it: the first refusal, the Captain's warning after the second, his last word after the third, the throw
/// over the rail on deck, the Man Overboard film in Results and the ending screen. QA toolkit.
///   Unity.exe -batchmode -projectPath . -executeMethod OverboardReplay.RunBatch      (no -quit: it exits itself)
/// Text boxes and choice cards are read for a few seconds, then closed with Space / Enter, as a player would. Dead
/// time between orders is cut (the recording pauses); everything from the third "no" to the ending screen is one take.
/// The player never walks: refusing needs no walking. Writes QA_Captures/&lt;date&gt;_overboard_replay/ with the video
/// and report.txt (what happened when, in video time).
/// </summary>
public static class OverboardReplay
{
    const int Fps = 15, W = 1280, H = 720;
    const float OrderReadSeconds = 3f, BoxReadSeconds = 2.6f, CardReadSeconds = 3.5f, TailSeconds = 2f, ResultsHoldSeconds = 5f;

    static readonly StringBuilder report = new StringBuilder();
    static readonly List<string> errors = new List<string>();
    static int step, refusals, pendingRelease = -1;
    static bool runOut;
    static float lastChanceAt = -1f;
    static float stepStart, started, lastSpace, orderSeenAt, quietSince, cardSince, boxSince, filmEndedAt;
    static bool reloaded, filmSeen;
    static Keyboard kb;
    static PlayerController player;
    static ActiveOrder target;
    static SequenceRecorder rec;
    static string outDir, lastLine;
    static int dtChecks;
    static EnterPlayModeOptions savedOptions;
    static bool savedEnabled;
    static InputSettings.BackgroundBehavior savedBackground;
    static InputSettings.EditorInputBehaviorInPlayMode savedEditorInput;
    static readonly FieldInfo speakingField = typeof(CaptainDirector).GetField("speaking", BindingFlags.NonPublic | BindingFlags.Instance);
    static readonly FieldInfo textField = typeof(CaptainDirector).GetField("speakingText", BindingFlags.NonPublic | BindingFlags.Instance);

    /// <summary>The third order is left to run out (the forgetful player): the last-chance countdown runs to zero.</summary>
    public static void RunBatch() => Run(true);

    /// <summary>The player presses X on the third order too.</summary>
    public static void RunBatchRefuse() => Run(false);

    static void Run(bool letThirdRunOut)
    {
        runOut = letThirdRunOut;
        lastChanceAt = -1f;
        report.Clear().Append("[Overboard replay]\n");
        errors.Clear();
        step = 0; refusals = 0; dtChecks = 0; pendingRelease = -1;
        reloaded = filmSeen = false;
        target = null; rec = null; lastLine = null;
        cardSince = boxSince = -1f; quietSince = 0f; lastSpace = 0f;
        outDir = System.IO.Path.Combine("QA_Captures", System.DateTime.Now.ToString("yyyy-MM-dd_HHmm") + "_overboard_replay");
        System.IO.Directory.CreateDirectory(outDir);
        savedEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        savedOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        savedBackground = InputSystem.settings.backgroundBehavior;
        savedEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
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
        if (message.StartsWith("[GameManager]")) Log(message);
    }

    static string Stamp => rec != null ? (rec.Recording ? $"{rec.VideoTime,6:0.0}s" : " (cut)") : "  pre ";
    static void Log(string what) => report.Append($"  {Stamp}  {what}\n");

    static void OnIssued(ActiveOrder o)
    {
        if (player == null || o.Assignee != (ICrewActor)player) return;
        target = o;
        orderSeenAt = Time.unscaledTime;
        if (rec != null && !o.Data.IsOff) rec.Recording = true;
        Log($"Order #{o.Number} for {CrewRegistry.SeatName(player.Seat)}: \"{o.Data.name}\"{(o.Data.IsOff ? " (an off order: refusing it would not count, so it is left alone)" : "")}");
    }

    static void OnResolved(ActiveOrder o, Choice choice)
    {
        if (player == null || o.Assignee != (ICrewActor)player) return;
        Log($"Order #{o.Number} answered: {choice}. Refusals in a row now: {MutinyWatch.Streak(player.Seat)}");
        if (target == o) target = null;
    }

    static void OnThrown(int seat, Vector3 at) => Log($"MutinyWatch: seat {seat} hits the water");
    static void OnScene(Scene s, LoadSceneMode m) => Log($"Scene loaded: {s.name}");

    static void Next() { step++; stepStart = Time.realtimeSinceStartup; }
    static void Fail(string why) { report.Append($"  FAIL  {why}\n"); Finish(false); }

    static void Press(Key key)
    {
        if (kb == null || pendingRelease >= 0) return;
        InputSystem.QueueStateEvent(kb, new KeyboardState(key));
        pendingRelease = Time.frameCount + 3;
    }

    static bool BoxWaiting(CaptainDirector cd) => cd != null && speakingField?.GetValue(cd) != null && !cd.IsSpeaking;
    static bool BoxUp(CaptainDirector cd) => cd != null && speakingField?.GetValue(cd) != null;

    static void Tick()
    {
        if (!EditorApplication.isPlaying)
        {
            if (Time.realtimeSinceStartup - started > 120f) Fail("play mode never started");
            return;
        }
        if (Time.realtimeSinceStartup - started > 1500f) { Fail("ran past 25 minutes"); return; }
        if (pendingRelease >= 0 && Time.frameCount >= pendingRelease && kb != null) { InputSystem.QueueStateEvent(kb, new KeyboardState()); pendingRelease = -1; }

        var gm = GameManager.Instance;
        var cd = CaptainDirector.Instance;
        float now = Time.unscaledTime;
        float inStep = Time.realtimeSinceStartup - stepStart;

        // What the Captain says, as it appears.
        if (cd != null && textField != null)
        {
            var line = textField.GetValue(cd) as string;
            if (!string.IsNullOrEmpty(line) && line != lastLine && BoxUp(cd)) { lastLine = line; Log($"Captain: \"{line.Replace("\n", " / ")}\""); }
        }
        if (rec != null && rec.Recording && dtChecks < 3) { dtChecks++; Log($"(frame step check: unscaled {Time.unscaledDeltaTime:0.0000} s, scaled {Time.deltaTime:0.0000} s, want {1f / Fps:0.0000})"); }

        switch (step)
        {
            case 0: // Join with a keyboard the way the menu does, then reload Ship
                if (gm == null) return;
                if (!reloaded)
                {
                    reloaded = true;
                    kb = InputSystem.AddDevice<Keyboard>("OverboardReplayKeyboard");
                    PlayerSlots.Clear();
                    PlayerSlots.Join(kb);
                    SceneManager.LoadScene("Ship");
                    stepStart = Time.realtimeSinceStartup;
                    return;
                }
                player = Object.FindAnyObjectByType<PlayerController>();
                if (player == null) { if (inStep > 20f) Fail("no player joined"); return; }
                GameEvents.OrderIssued -= OnIssued; GameEvents.OrderIssued += OnIssued;
                GameEvents.OrderResolved -= OnResolved; GameEvents.OrderResolved += OnResolved;
                MutinyWatch.ThrownOverboard -= OnThrown; MutinyWatch.ThrownOverboard += OnThrown;
                SceneManager.sceneLoaded -= OnScene; SceneManager.sceneLoaded += OnScene;
                Log($"Ship loaded, one player: {CrewRegistry.SeatName(player.Seat)} (seat {player.Seat})");
                Next();
                break;

            case 1: // The voyage opens: read on (Space every 2.5 s) until the first order for the player
                IntroCard.Instance?.Dismiss();
                if (ChoiceFeedback.IsShowing) ChoiceFeedback.Dismiss();
                if (target == null || target.Data.IsOff)
                {
                    if (Time.realtimeSinceStartup - lastSpace > 2.5f) { lastSpace = Time.realtimeSinceStartup; Press(Key.Space); }
                    if (inStep > 240f) Fail("no order for the player in 4 minutes");
                    return;
                }
                var ffmpeg = FindFfmpeg();
                if (ffmpeg == null) { Fail("ffmpeg not found (pip install imageio-ffmpeg)"); return; }
                rec = SequenceRecorder.Begin(ffmpeg, System.IO.Path.GetFullPath(System.IO.Path.Combine(outDir, "video_only.mp4")),
                                             System.IO.Path.GetFullPath(System.IO.Path.Combine(outDir, "audio.f32")), W, H, Fps);
                rec.Recording = true;
                orderSeenAt = now;
                Log($"Recording starts ({W}x{H}, {Fps} fps, sound {rec.SampleRate} Hz x{rec.Channels}){(rec.Error != null ? ": " + rec.Error : "")}");
                Next();
                break;

            case 2: // Say no three times, reading every box and card first
            {
                if (gm != null && gm.Overboard) { Log("The third no: GameManager.Overboard is set"); Next(); return; }
                if (gm == null) return;
                ReadLikeAPlayer(cd, now);

                bool speaking = cd != null && cd.IsSpeaking;
                // The last chance (two strikes, a normal order): with runOut the player "forgets" and the red countdown
                // runs to zero. Film it appearing and its last 12 s; the long middle is cut.
                if (runOut && target != null && MutinyWatch.IsLastChance(target))
                {
                    if (lastChanceAt < 0f) { lastChanceAt = now; Log($"Last-chance countdown up on order #{target.Number} ({target.Data.timer:0} s). The player does nothing."); }
                    bool keep = now - lastChanceAt < 6f || target.TimeLeft <= 12f;
                    if (keep != rec.Recording) Log(keep ? $"(back to the countdown, {target.TimeLeft:0.0} s left)" : $"(cut: {target.TimeLeft:0} s left)");
                    rec.Recording = keep;
                    break;
                }
                if (target != null && !target.Data.IsOff && !target.IsResolved && !ChoiceFeedback.IsShowing && !speaking
                    && now - orderSeenAt >= OrderReadSeconds && pendingRelease < 0)
                {
                    refusals++;
                    Log($"Player presses X (refuse) on order #{target.Number}: no number {refusals}");
                    Press(Key.X);
                    orderSeenAt = float.MaxValue; // once per order
                }

                // Cut the dead time once this moment is over: no card, nothing on the speaker, and no order to refuse.
                bool busy = ChoiceFeedback.IsShowing || BoxUp(cd) || (target != null && !target.Data.IsOff);
                if (busy) quietSince = now;
                else if (rec.Recording && now - quietSince > TailSeconds) rec.Recording = false;
                if (inStep > 900f) Fail("the third refusal never came");
                break;
            }

            case 3: // On deck: the last word, the throw. Touch nothing: no key may skip the film.
                rec.Recording = true;
                if (SceneManager.GetActiveScene().name != "Results") { if (inStep > 240f) Fail("Results never loaded"); return; }
                if (EndingCinematic.Playing) { if (!filmSeen) Log("The Man Overboard film starts"); filmSeen = true; return; }
                if (!filmSeen) { if (inStep > 300f) Fail("the ending film never started"); return; }
                Log($"The film ends ({EndingCinematic.Elapsed:0.0} s of film); the ending screen is up");
                filmEndedAt = now;
                Next();
                break;

            case 4: // Hold on the ending screen
                if (now - filmEndedAt < ResultsHoldSeconds) return;
                Finish(errors.Count == 0);
                break;
        }
    }

    /// <summary>A finished text box is read for a moment, then Space; a choice card a little longer, then Enter.</summary>
    static void ReadLikeAPlayer(CaptainDirector cd, float now)
    {
        if (ChoiceFeedback.IsShowing)
        {
            if (cardSince < 0f) cardSince = now;
            if (now - cardSince >= CardReadSeconds) { Log("Player closes the card (Enter)"); Press(Key.Enter); cardSince = -1f; }
            return;
        }
        cardSince = -1f;
        if (BoxWaiting(cd))
        {
            if (boxSince < 0f) boxSince = now;
            if (now - boxSince >= BoxReadSeconds) { Press(Key.Space); boxSince = -1f; }
        }
        else boxSince = -1f;
    }

    static string FindFfmpeg()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("python", "-c \"import imageio_ffmpeg;print(imageio_ffmpeg.get_ffmpeg_exe())\"")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var p = System.Diagnostics.Process.Start(psi))
            {
                string path = p.StandardOutput.ReadToEnd().Trim();
                p.WaitForExit(20000);
                return System.IO.File.Exists(path) ? path : null;
            }
        }
        catch { return null; }
    }

    static void Finish(bool ok)
    {
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        GameEvents.OrderIssued -= OnIssued;
        GameEvents.OrderResolved -= OnResolved;
        MutinyWatch.ThrownOverboard -= OnThrown;
        SceneManager.sceneLoaded -= OnScene;

        if (rec != null)
        {
            int frames = rec.FramesWritten;
            long samples = rec.AudioSamplesWritten;
            float peak = rec.AudioPeak;
            report.Append($"  Pacing: {rec.FramesLate} of {rec.FramesRecorded} frames ran past their {1000f / Fps:0} ms slot (worst {rec.WorstFrame * 1000f:0} ms). Late frames make real-time parts run slightly ahead.\n");
            int rate = rec.SampleRate, ch = rec.Channels;
            string recError = rec.Error;
            rec.End();
            rec = null;
            report.Append($"  Video: {frames} frames = {frames / (float)Fps:0.0} s. Sound: {samples / (float)Mathf.Max(1, rate):0.0} s, peak level {peak:0.000}{(peak < 0.001f ? " (SILENT: no sound was captured)" : "")}\n");
            if (recError != null) report.Append($"  Recorder: {recError}\n");
            string video = System.IO.Path.GetFullPath(System.IO.Path.Combine(outDir, "video_only.mp4"));
            string audio = System.IO.Path.GetFullPath(System.IO.Path.Combine(outDir, "audio.f32"));
            string final = System.IO.Path.GetFullPath(System.IO.Path.Combine(outDir, "overboard_replay.mp4"));
            var ffmpeg = FindFfmpeg();
            if (ffmpeg != null && System.IO.File.Exists(video) && samples > 0 && peak >= 0.001f)
            {
                var psi = new System.Diagnostics.ProcessStartInfo(ffmpeg,
                    $"-y -loglevel error -i \"{video}\" -f f32le -ar {rate} -ac {ch} -i \"{audio}\" -c:v copy -c:a aac -b:a 192k -shortest \"{final}\"")
                { UseShellExecute = false, CreateNoWindow = true };
                using (var p = System.Diagnostics.Process.Start(psi)) p.WaitForExit(120000);
                if (System.IO.File.Exists(final)) { System.IO.File.Delete(video); System.IO.File.Delete(audio); }
            }
            else if (System.IO.File.Exists(video)) { System.IO.File.Copy(video, final, true); System.IO.File.Delete(video); }
            report.Append($"  Saved {final}\n");
        }
        if (errors.Count > 0) report.Append($"  {errors.Count} errors:\n    " + string.Join("\n    ", errors.Distinct().Take(15)) + "\n");
        report.Append(ok ? "DONE\n" : "DID NOT FINISH CLEANLY\n");
        System.IO.File.WriteAllText(System.IO.Path.Combine(outDir, "report.txt"), report.ToString());
        Debug.Log(report.ToString());

        Time.captureFramerate = 0;
        EditorSettings.enterPlayModeOptionsEnabled = savedEnabled;
        EditorSettings.enterPlayModeOptions = savedOptions;
        InputSystem.settings.backgroundBehavior = savedBackground;
        InputSystem.settings.editorInputBehaviorInPlayMode = savedEditorInput;
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(ok ? 0 : 1);
    }
}
