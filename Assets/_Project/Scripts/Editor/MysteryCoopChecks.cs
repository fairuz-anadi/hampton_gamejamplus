using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Exercises the actual ship and input devices. Run with -executeMethod MysteryCoopChecks.RunBatch -mysteryCrew 1|2|3.</summary>
public static class MysteryCoopChecks
{
    static Keyboard keyboard;
    static Mouse mouse;
    static Gamepad[] pads;
    static int crewCount, phase, nextFrame, padKey;
    static Vector2 pointer;
    static readonly Queue<Action> presses = new Queue<Action>();
    static double deadline, openedAt;
    static float acceptInputsAt;
    static bool oldEnabled, released, reacting, readingSoloCounter, useMouse;
    static EnterPlayModeOptions oldOptions;
    static InputSettings.BackgroundBehavior oldBackground;
    static InputSettings.EditorInputBehaviorInPlayMode oldEditorInput;
    static VoyageMystery run;
    static PlayerController first, operatorPlayer;
    static MysteryPlacement.Site counter, archive;

    public static void RunBatch()
    {
        var flags = Environment.GetCommandLineArgs();
        int choice = Array.IndexOf(flags, "-mysteryCrew");
        crewCount = choice >= 0 && choice + 1 < flags.Length && int.TryParse(flags[choice + 1], out int count)
            ? Mathf.Clamp(count, 1, 3) : 2;
        useMouse = crewCount == 1 && flags.Contains("-mysteryMouse");
        phase = nextFrame = padKey = 0;
        pointer = Vector2.zero;
        presses.Clear();
        released = reacting = readingSoloCounter = false;
        keyboard = null;
        oldEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        oldOptions = EditorSettings.enterPlayModeOptions;
        oldBackground = InputSystem.settings.backgroundBehavior;
        oldEditorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        deadline = EditorApplication.timeSinceStartup + 165;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    static void Tick()
    {
        try
        {
            if (EditorApplication.timeSinceStartup > deadline) throw new InvalidOperationException($"Timed out in step {phase}.");
            if (!EditorApplication.isPlaying || Time.frameCount < nextFrame) return;
            switch (phase)
            {
                case 0: JoinCrew(); break;
                case 1: ApproachFilings(); break;
                case 2: ReadFilings(); break;
                case 3: ReviewDiscoveries(); break;
                case 4: OpenKeypad(); break;
                case 5: RejectForeignInput(); break;
                case 6: PrepareKeypadInputs(); break;
                case 7: CheckAlarmAndEvidence(); break;
                case 8: CheckResultsEvidence(); break;
                case 9: EnterCode(); break;
            }
        }
        catch (Exception failure) { Finish(failure.Message); }
    }

    static void JoinCrew()
    {
        PlayerSlots.Clear();
        keyboard = InputSystem.AddDevice<Keyboard>("MysteryKeyboard");
        mouse = InputSystem.AddDevice<Mouse>("MysteryMouse");
        Require(PlayerSlots.Join(keyboard), "Could not join the keyboard seat.");
        pads = new Gamepad[crewCount - 1];
        for (int i = 0; i < pads.Length; i++)
        {
            pads[i] = InputSystem.AddDevice<Gamepad>("MysteryGamepad" + (i + 2));
            Require(PlayerSlots.Join(pads[i]), $"Could not join gamepad seat {i + 2}.");
        }
        SceneManager.LoadScene("Ship");
        Advance(1, 5);
    }

    static void ApproachFilings()
    {
        run = RunRecord.Mystery;
        if (run?.Locations == null || !run.EncounterPlanned || PartCard.IsShowing) return;
        first = CrewRegistry.BySeat(1) as PlayerController;
        operatorPlayer = CrewRegistry.BySeat(crewCount == 1 ? 1 : 2) as PlayerController;
        if (first == null || operatorPlayer == null) return;
        Require((run.WitnessSeat == 0) == (crewCount == 3), "The roster requires a witness even when only the Stoker is available.");
        var activeSites = MysteryPlacement.FindReachableSites(RecordsDeck.Instance.transform.parent)
            .Where(site => run.Locations[site.Kind] == site.Id).ToDictionary(site => site.Kind);
        var register = activeSites[MysteryPoint.RouteRegister];
        counter = activeSites[MysteryPoint.CompanyCountersign];
        archive = activeSites[MysteryPoint.Archive];
        OrderDirector.Instance.Stop();
        CaptainDirector.Instance.Silence();
        Move(first, register.Approach);
        if (crewCount > 1) Move(operatorPlayer, counter.Approach);
        Advance(2, 5);
    }

    static void ReadFilings()
    {
        if (readingSoloCounter && ClueCloseUp.IsOpenFor(first)) return;
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.E));
        if (crewCount > 1)
            InputSystem.QueueStateEvent(pads[0], new GamepadState().WithButton(GamepadButton.South));
        Advance(3, 3);
    }

    static void ReviewDiscoveries()
    {
        Require(run.DiscoveredBySeat.TryGetValue(MysteryPoint.RouteRegister, out int registerSeat) && registerSeat == 1,
            "The keyboard seat could not read the chart dispatch.");
        Require(ClueCloseUp.IsOpenFor(first), "The filing was not displayed.");
        if (crewCount == 1 && !readingSoloCounter)
        {
            readingSoloCounter = true;
            Release();
            Move(first, counter.Approach);
            Advance(2, 5);
            return;
        }
        if (crewCount == 1)
            Require(run.DiscoveredBySeat.TryGetValue(MysteryPoint.CompanyCountersign, out int soloSeat)
                && soloSeat == 1, "The solo player could not read the wireless copy.");
        if (crewCount > 1)
        {
            Require(run.DiscoveredBySeat.TryGetValue(MysteryPoint.CompanyCountersign, out int counterSeat) && counterSeat == 2
                && ClueCloseUp.IsOpenFor(operatorPlayer), "The controller seat could not read at the same time.");
            Require(!FocusMode.Focused, "Reading a private note obscured the shared HUD.");
        }
        Release();
        Move(first, RecordsDeck.Instance.StairFoot);
        Move(operatorPlayer, archive.Approach);
        Advance(4, 14);
    }

    static void OpenKeypad()
    {
        if (ClueCloseUp.IsOpenFor(operatorPlayer)) return;
        var rig = GameplayCameraRig.Instance;
        Require(rig != null && rig.SharedOverview == (crewCount > 1), "Unexpected camera mode.");
        Require((rig.CameraFor(operatorPlayer.Position) != Camera.main) == (crewCount > 1), "The office was not visible in the expected view.");
        if (crewCount > 1)
            Require(rig.CameraFor(first.Position) == Camera.main, "The working deck lost its own camera.");
        if (crewCount == 1) KeyPress(Key.E);
        else Pad(GamepadButton.South);
        acceptInputsAt = Time.unscaledTime + 0.45f;
        Advance(5, 5);
    }

    static void RejectForeignInput()
    {
        Require(CodeLock.IsOpenFor(operatorPlayer) && GameObject.Find("Key 1") != null,
            "The actor in reach could not open the safe keypad.");
        Release();
        if (crewCount > 1)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Digit9, Key.Enter));
            if (pads.Length == 2)
                InputSystem.QueueStateEvent(pads[1], new GamepadState().WithButton(GamepadButton.South));
            MousePress("9");
            }
        Advance(6, 5);
    }

    static void PrepareKeypadInputs()
    {
        if (Time.unscaledTime < acceptInputsAt) return;
        if (!released)
        {
            Release();
            released = true;
            Advance(6, 3);
            return;
        }
        Require(run.PasswordAttempts == 0 && Readout() == "––––", "Input from another seat changed the safe's keypad.");
        QueueKey("1");
        QueueKey("Enter");
        presses.Enqueue(() => Require(run.PasswordAttempts == 0 && Readout() == "1–––",
            "An incomplete keypad entry counted as an attempt."));
        if (crewCount == 1 && !useMouse) presses.Enqueue(() => KeyPress(Key.Backspace));
        else QueueKey("Clear");
        presses.Enqueue(() => Require(Readout() == "––––", "The keypad did not clear the entry."));
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            int expected = attempt;
            foreach (char digit in "0000") QueueKey(digit.ToString());
            QueueKey("Enter");
            presses.Enqueue(() => Require(run.PasswordAttempts == expected, $"Expected {expected} keypad attempts, got {run.PasswordAttempts}."));
        }
        presses.Enqueue(() => Require((run.CaptainSignals & MysterySignal.AlarmFailed) != 0, "Three wrong entries failed to signal the bridge."));
        foreach (char digit in run.Password) QueueKey(digit.ToString());
        presses.Enqueue(() => CaptainDirector.LineStarted += OnCaptainLine);
        QueueKey("Enter");
        Advance(9, 2);
    }

    static void EnterCode()
    {
        if (!released)
        {
            Release();
            released = true;
            Advance(9, 2);
            return;
        }
        if (presses.Count == 0)
        {
            openedAt = EditorApplication.timeSinceStartup;
            Advance(7, 4);
            return;
        }
        released = false;
        presses.Dequeue().Invoke();
        Advance(9, 2);
    }

    static string Readout() => string.Concat(Enumerable.Range(1, VoyageMystery.CodeLength)
        .Select(i => GameObject.Find("Digit " + i).GetComponentInChildren<Text>().text));

    static void QueueKey(string label)
    {
        if (useMouse)
        {
            presses.Enqueue(() => MousePress(label));
            return;
        }
        if (crewCount == 1)
        {
            presses.Enqueue(() => KeyPress(label switch { "Enter" => Key.Enter, "0" => Key.Numpad0, _ => Enum.Parse<Key>("Digit" + label) }));
            return;
        }
        int target = label switch { "Clear" => 9, "0" => 10, "Enter" => 11, _ => int.Parse(label) - 1 };
        while (padKey / 3 != target / 3)
        {
            bool down = padKey < target;
            presses.Enqueue(() => Pad(down ? GamepadButton.DpadDown : GamepadButton.DpadUp));
            padKey += down ? 3 : -3;
        }
        while (padKey % 3 != target % 3)
        {
            bool right = padKey % 3 < target % 3;
            presses.Enqueue(() => Pad(right ? GamepadButton.DpadRight : GamepadButton.DpadLeft));
            padKey += right ? 1 : -1;
        }
        presses.Enqueue(() => Pad(GamepadButton.South));
    }

    static void CheckAlarmAndEvidence()
    {
        Require(run.ArchiveOpened && run.OpenedBySeat == operatorPlayer.Seat && run.PasswordAttempts == 4,
            $"The paired player did not open the archive (attempts {run.PasswordAttempts}, opener {run.OpenedBySeat}).");
        Require((run.CaptainSignals & MysterySignal.ArchiveOpened) != 0 && !string.IsNullOrEmpty(run.FilerName),
            "The open archive did not signal the Captain or record the Stoker's filing.");
        if (!reacting && EditorApplication.timeSinceStartup - openedAt < 12) return;
        Require(reacting, "The Captain never reacted to the first-part opening.");
        if (crewCount == 3)
        {
            GameManager.Instance.ThrowOverboard(first.Seat);
            Require(first.IsOverboard && run.DiscoveredBySeat[MysteryPoint.RouteRegister] == first.Seat && run.ArchiveOpened,
                "The crew lost a clue after its reader went overboard.");
            GameManager.Instance.FinishIceberg(15f);
            Advance(8, 4);
            return;
        }
        Finish(null);
    }

    static void CheckResultsEvidence()
    {
        if (SceneManager.GetActiveScene().name != "Results") return;
        Require(RunRecord.HasEnding && RunRecord.Mystery == run && run.ArchiveOpened, "Results lost the recovered file.");
        Require(UnityEngine.Object.FindObjectsByType<Text>(FindObjectsInactive.Include).Any(text =>
            text.text.Contains("LOSS STATEMENT PREDATES SAILING")), "Results did not display the recovered evidence.");
        Finish(null);
    }

    static void OnCaptainLine(string text) => reacting |= text == CaptainScript.MysteryEarly;

    static void Move(PlayerController player, Vector3 foot)
    {
        player.GetComponent<ThirdPersonMover>().Teleport(foot, 0f);
        Physics.SyncTransforms();
    }

    static void Pad(GamepadButton button) => InputSystem.QueueStateEvent(pads[0], new GamepadState().WithButton(button));

    static void KeyPress(Key key) => InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));

    static void MousePress(string key)
    {
        var rect = GameObject.Find("Key " + key).GetComponent<RectTransform>();
        pointer = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
        InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer }.WithButton(MouseButton.Left));
    }

    static void Release()
    {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        InputSystem.QueueStateEvent(mouse, new MouseState { position = pointer });
        foreach (var pad in pads) InputSystem.QueueStateEvent(pad, new GamepadState());
    }

    static void Advance(int next, int frames)
    {
        phase = next;
        nextFrame = Time.frameCount + frames;
    }

    static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }

    static void Finish(string failure)
    {
        EditorApplication.update -= Tick;
        CaptainDirector.LineStarted -= OnCaptainLine;
        EditorSettings.enterPlayModeOptionsEnabled = oldEnabled;
        EditorSettings.enterPlayModeOptions = oldOptions;
        InputSystem.settings.backgroundBehavior = oldBackground;
        InputSystem.settings.editorInputBehaviorInPlayMode = oldEditorInput;
        if (failure == null) Debug.Log($"[MysteryCoopChecks] PASS with {crewCount} seat(s): clue input, floor views, {(useMouse ? "mouse" : crewCount == 1 ? "keyboard" : "controller")} keypad, alarm and Captain.");
        else Debug.LogError($"[MysteryCoopChecks] {crewCount} seat(s), step {phase}: {failure}");
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        EditorApplication.delayCall += () => EditorApplication.Exit(failure == null ? 0 : 1);
    }
}
