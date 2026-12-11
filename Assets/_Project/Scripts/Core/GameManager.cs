using System.Collections;
using System.Globalization;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The run's state machine: Menu -> Part1 -> Part2 -> Part3 -> Iceberg -> Results. Owner: Anadi.
///
/// Hooks for teammates:
///   Riham:    GameEvents.TruthStarted fires when the 12 orders are done. The iceberg waits until the
///             Captain is quiet (CaptainDirector.IsQuiet) plus a beat, and at least truthSeconds.
///   Rabib:    IcebergSequence sets GameManager.Instance.IcebergHandledExternally = true in Awake,
///             listens for GameState.Iceberg, and calls FinishIceberg(angle) at impact.
/// </summary>
public class GameManager : MonoBehaviour
{
    public static GameManager Instance { get; private set; }

    [SerializeField] bool startRunOnPlay = true;
    [Tooltip("Shortest time Part 3 runs before the iceberg. It stretches to fit the Captain's monologue.")]
    [SerializeField] float truthSeconds = 30f;
    [Tooltip("Silence after the Captain's last word, before the lookout bell.")]
    [SerializeField] float afterMonologueBeat = 1.5f;
    [Tooltip("Used only while there is no IcebergSequence in the scene.")]
    [SerializeField] float placeholderIcebergSeconds = 5f;
    [SerializeField] string resultsScene = "Results";
    [Tooltip("Real seconds between the Captain's 'I did warn you' and the Overboard film.")]
    [SerializeField] float overboardBeat = 4f;
    [Tooltip("Co-op: seconds after the Captain's last word before a thrown player splashes and leaves the deck.")]
    [SerializeField] float splashAfter = 1.6f;

    public GameState State { get; private set; } = GameState.Menu;

    /// <summary>1-3 during the story parts, 4 at the iceberg, 0 otherwise.</summary>
    public int Part => State switch
    {
        GameState.Part1 => 1,
        GameState.Part2 => 2,
        GameState.Part3 => 3,
        GameState.Iceberg => 4,
        _ => 0,
    };

    /// <summary>Rabib's IcebergSequence sets this so the placeholder timer doesn't run.</summary>
    public bool IcebergHandledExternally { get; set; }

    /// <summary>A player is going over the side (MutinyWatch): the voyage is ending, nothing else should start.</summary>
    public bool Overboard { get; private set; }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void Start()
    {
        if (startRunOnPlay) StartRun();
    }

    /// <summary>
    /// Restart from the pause menu, F8 or Play again: reloads the scene, so the crew re-spawns and a new Stoker is picked.
    /// </summary>
    public static void Restart()
    {
        string scene = SceneManager.GetActiveScene().name;
        if (Application.CanStreamedLevelBeLoaded(scene)) { LoadScene(scene); return; }
        // Sandbox scenes aren't in Build Settings, so just restart the run in place there.
        Time.timeScale = 1f;
        Instance?.StartRun();
    }

    public static void LoadScene(string sceneName)
    {
        Time.timeScale = 1f;
        if (Application.CanStreamedLevelBeLoaded(sceneName)) SceneManager.LoadScene(sceneName);
        else Debug.LogWarning($"[GameManager] Scene '{sceneName}' isn't in Build Settings.");
    }

    public void StartRun()
    {
        // A command-line seed applies to every restart in a development build or editor session.
        if (Debug.isDebugBuild)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] != "-voyageSeed") continue;
                if (int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed))
                {
                    StartSeededRun(seed);
                    return;
                }
                Debug.LogWarning("[GameManager] -voyageSeed needs a signed 32-bit integer.");
                break;
            }
        }
        StartSeededRun(System.Guid.NewGuid().GetHashCode());
    }

    public void StartSeededRun(int seed)
    {
        StopAllCoroutines();
        Overboard = false;
        RunRecord.Clear();
        RunRecord.Mystery = new VoyageMystery(seed);
        if (Debug.isDebugBuild) Debug.Log($"[GameManager] Mystery seed: {seed}");
        MeterSystem.Instance?.ResetMeters();
        IceWarnings.Instance?.ResetAll();
        var stoker = CrewRegistry.Stoker;
        RunRecord.StokerSeat = stoker != null ? stoker.Seat : 0;
        GameEvents.RaiseVoyageStarted();
        SetState(GameState.Part1);
        OrderDirector.Instance?.Begin();
    }

    /// <summary>Called by OrderDirector before it issues an order. Only ever moves forward.</summary>
    public void EnterPart(int part)
    {
        var target = part switch { 1 => GameState.Part1, 2 => GameState.Part2, _ => GameState.Part3 };
        if (target > State) SetState(target);
    }

    public void OnAllOrdersDone()
    {
        if (State >= GameState.Iceberg || Overboard) return;
        StopAllCoroutines();
        StartCoroutine(TruthThenIceberg());
    }

    IEnumerator TruthThenIceberg()
    {
        if (State < GameState.Part3) SetState(GameState.Part3);
        GameEvents.RaiseTruthStarted();
        // Until the Captain has finished (players page through the speech with Space), then a beat, and never
        // shorter than truthSeconds.
        float start = Time.time;
        yield return null;
        var captain = CaptainDirector.Instance;
        while (captain != null && !captain.IsQuiet) yield return null;
        yield return new WaitForSeconds(Mathf.Max(afterMonologueBeat, truthSeconds - (Time.time - start)));
        StartIceberg();
    }

    /// <summary>Roughly how long Part 3 lasts before the iceberg (the HUD's Grey Cove countdown); the real wait follows the Captain.</summary>
    public float TruthWaitSeconds
    {
        get
        {
            var captain = CaptainDirector.Instance;
            return captain != null ? Mathf.Max(truthSeconds, captain.MonologueSeconds + afterMonologueBeat) : truthSeconds;
        }
    }

    public void StartIceberg()
    {
        if (State >= GameState.Iceberg || Overboard) return;
        StopAllCoroutines();
        OrderDirector.Instance?.Stop();
        SetState(GameState.Iceberg);
        if (!IcebergHandledExternally) StartCoroutine(PlaceholderIceberg());
    }

    IEnumerator PlaceholderIceberg()
    {
        yield return new WaitForSeconds(placeholderIcebergSeconds);
        FinishIceberg(0f);
    }

    /// <summary>Rabib's IcebergSequence calls this at impact with the angle in degrees.</summary>
    public void FinishIceberg(float impactAngle)
    {
        if (State == GameState.Results || Overboard) return;
        StopAllCoroutines();
        OrderDirector.Instance?.Stop();
        var ending = EndingEvaluator.Resolve(impactAngle);
        Debug.Log($"[GameManager] Impact {RunRecord.Impact} ({impactAngle:0}°), Safety {RunRecord.FinalShipSafety}: {ending}");
        var stoker = CrewRegistry.Stoker;
        if (stoker != null) RunRecord.StokerSeat = stoker.Seat;
        SetState(GameState.Results);
        LoadScene(resultsScene);
    }

    /// <summary>
    /// MutinyWatch calls this on a player's third "no" in a row; the Captain has his last word (CaptainDirector says
    /// it from the same answer). With crewmates still aboard, only that player goes over the side and the rest sail
    /// on. The last player aboard ends the voyage: the orders stop, and after a beat the Overboard film plays.
    /// </summary>
    public void ThrowOverboard(int seat)
    {
        if (Overboard || State < GameState.Part1 || State >= GameState.Iceberg) return;
        if (RunRecord.ThrownOverboard.Contains(seat)) return;
        RunRecord.ThrownOverboard.Add(seat);
        RunRecord.OverboardSeat = seat;
        if (!MutinyWatch.LastAboard(seat))
        {
            Debug.Log($"[GameManager] {CrewRegistry.SeatName(seat)} said no {MutinyWatch.Limit} times in a row: overboard. The rest sail on.");
            if (CrewRegistry.BySeat(seat) is PlayerController player) player.GoOverboard(splashAfter);
            return;
        }
        Overboard = true;
        var sky = FindAnyObjectByType<DayNightCycle>(); // the film plays at this same hour (playtest: "it jumps to night")
        RunRecord.OverboardPhase = sky != null ? sky.Phase : -1f;
        StopAllCoroutines();
        OrderDirector.Instance?.Stop();
        ChoiceFeedback.Dismiss();
        Debug.Log($"[GameManager] {CrewRegistry.SeatName(seat)} said no {MutinyWatch.Limit} times in a row: overboard.");
        StartCoroutine(OverboardThenResults(seat));
    }

    IEnumerator OverboardThenResults(int seat)
    {
        if (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused) PauseMenu.Instance.Resume();
        // On the ship, at this hour: his last word, then he throws them over the bow rail (real time throughout).
        yield return OverboardThrow.Play(seat);
        EndingEvaluator.ResolveOverboard(seat);
        var stoker = CrewRegistry.Stoker;
        if (stoker != null) RunRecord.StokerSeat = stoker.Seat;
        SetState(GameState.Results);
        LoadScene(resultsScene);
    }

    void SetState(GameState next)
    {
        if (next == State) return;
        State = next;
        GameEvents.RaiseStateChanged(next);
        if (Part > 0) GameEvents.RaisePartChanged(Part);
    }

    // ---------- Debug helpers (used by DebugTools) ----------

    public void DebugSkipPart()
    {
        switch (State)
        {
            case GameState.Part1: OrderDirector.Instance?.SkipToPart(2); break;
            case GameState.Part2: OrderDirector.Instance?.SkipToPart(3); break;
            case GameState.Part3: StartIceberg(); break;
            case GameState.Iceberg: FinishIceberg(0f); break;
        }
    }
}
