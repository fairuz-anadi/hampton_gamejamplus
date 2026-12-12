using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// The code he couldn't have meant to say, after the 2845 moment in The Stanley Parable, where the Narrator reads out
/// the Boss's keypad code and remarks that Stanley couldn't possibly have known it.
/// Once per voyage in Part 2, when Captain's Trust is high enough for his private lines (MeterRules.
/// CaptainSharesPrivateLines), the Captain lets half of the Purser's safe code slip over the speaker. A moment later
/// he realises what he said. He gives the half the crew doesn't know yet, the countersign first and otherwise the
/// register, so obeying him becomes a real temptation: it is the fastest way into the safe. The half then shows in the
/// keypad's "Crew notes" line, the same as if a clue had been found, and the listener thinks about it out loud.
/// It never gives both halves, never fires once the safe is open, and never talks over an order, a part card or a
/// story line. It uses VoyageMystery's existing "known" records (ReadTelegram / RecordLogRegister) and changes no
/// shared script. Spawns itself in Ship. Owner: Anadi (mystery).
/// </summary>
public class CaptainLeak : MonoBehaviour
{
    [Tooltip("Seconds into Part 2 before he can let it slip, so the crew has had time to hear about the safe.")]
    public float earliest = 40f;
    [Tooltip("Seconds between checks while waiting for a quiet moment.")]
    public float checkEvery = 1f;

    /// <summary>{half} = "countersign" or "register", {digits} = the two digits spelled out, e.g. "four, two".</summary>
    public const string Slip = "The Purser keeps the company papers under {half} {digits}. Lovely number. Nobody aboard knows it but me.\n...Why did I say that out loud? Forget that number, crew. Forget it.";
    public const string Thought = "{Half} {code}. Half a code. But a code for what?";

    static readonly string[] Words = { "oh", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine" };

    static CaptainLeak instance;
    float part2At = -1f, nextCheck;
    bool done;

    /// <summary>Which half he gave this voyage ("" if none yet). For checks and the results screen.</summary>
    public static string LeakedHalf { get; private set; } = "";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive || scene.name != "Ship" || instance != null) return;
        LeakedHalf = "";
        new GameObject("[CaptainLeak]").AddComponent<CaptainLeak>();
    }

    void Awake() => instance = this;
    void OnDestroy() { if (instance == this) instance = null; }

    void Update()
    {
        if (done || Time.time < nextCheck) return;
        nextCheck = Time.time + checkEvery;

        var gm = GameManager.Instance;
        if (gm == null || gm.Overboard) return;
        if (gm.State != GameState.Part2)
        {
            if (gm.State > GameState.Part2) done = true; // Part 2 is over: the moment has passed
            return;
        }
        if (part2At < 0f) part2At = Time.time;
        if (Time.time - part2At < earliest) return;

        var run = RunRecord.Mystery;
        if (run == null || run.Locations == null || run.ArchiveOpened) return;
        if (run.KnowsRegister && run.KnowsCountersign) { done = true; return; } // nothing left to give away
        if (!MeterRules.CaptainSharesPrivateLines) return;

        var captain = CaptainDirector.Instance;
        if (captain == null || !captain.OpeningDone || !captain.IsQuiet || PartCard.IsShowing || Time.timeScale == 0f) return;

        ICrewActor listener = null;
        foreach (var c in CrewRegistry.All)
            if (!c.IsBot) { listener = c; break; }
        if (listener == null) return;

        bool countersign = !run.KnowsCountersign;
        string code = countersign ? run.CompanyCountersign : run.RouteRegister;
        string half = countersign ? "countersign" : "register";

        captain.SayStory(Slip.Replace("{half}", half).Replace("{digits}", Spell(code)));
        if (countersign) run.ReadTelegram(listener.Seat);
        else run.RecordLogRegister(listener.Seat);
        PlayerThought.Think(Thought.Replace("{Half}", countersign ? "Countersign" : "Register").Replace("{code}", code), "captain-leak");

        LeakedHalf = half;
        done = true;
    }

    static string Spell(string digits)
    {
        var parts = new string[digits.Length];
        for (int i = 0; i < digits.Length; i++)
            parts[i] = digits[i] >= '0' && digits[i] <= '9' ? Words[digits[i] - '0'] : digits[i].ToString();
        return string.Join(", ", parts);
    }
}
