using System.Collections.Generic;
using UnityEngine;

/// <summary>One line on the results screen: who got which order and what it cost. This is the ChoiceLog.</summary>
public class ChoiceEntry
{
    public int orderNumber;
    public OrderData order;
    public int seat;          // 0 if nobody was assigned
    public bool byBot;
    public bool byStoker;
    public Choice choice;
    public MeterDelta delta;
    public float timeInRun;
    public bool fakeNoticed;  // set later if the Captain caught a fake
    public bool fakeWitnessed; // a crewmate in the room saw the red light

    /// <summary>"#3 Close door four · Ezra (bot) · faked it, the Captain noticed · Captain +2, Safety -4"</summary>
    public string Describe()
    {
        string task = order != null ? order.resultsLine : "?";
        string who = seat > 0 ? CrewRegistry.SeatName(seat) + (byBot ? " (bot)" : "") : "nobody";
        string what = choice switch
        {
            Choice.Obey => "obeyed",
            Choice.Fake => "faked it",
            Choice.Refuse => "refused",
            _ => "let it run out",
        };
        if (fakeNoticed) what += ", the Captain noticed";
        if (fakeWitnessed) what += ", a crewmate saw";
        return $"#{orderNumber} {task} · {who} · {what} · {delta}";
    }
}

/// <summary>
/// Everything about the current run that must survive loading the Results scene.
/// Filled in by OrderDirector, GameManager and EndingEvaluator, read by the results screen (Samprity) and the Captain (Riham).
/// </summary>
public static class RunRecord
{
    public static readonly List<ChoiceEntry> Choices = new List<ChoiceEntry>(16);

    public static int FinalCaptainTrust;
    public static int FinalShipSafety;
    public static int FinalCrewTrust;

    /// <summary>Angle between heading and iceberg at impact. NaN until the iceberg scene reports it.</summary>
    public static float ImpactAngle = float.NaN;
    public static ImpactKind Impact;
    /// <summary>Set by obeying order 9. Rabib's Door levers set it back to false when two crew reopen the store.</summary>
    public static bool LifeboatStoreLocked;
    public static int StokerSeat;
    public static float RunStartTime;
    public static VoyageMystery Mystery { get; internal set; }

    public static int IceWarningsDelivered;
    public static int IceWarningsLost;
    public static int IceWarningsHidden;

    /// <summary>False until the iceberg has been hit and the ending decided.</summary>
    public static bool HasEnding;
    public static Ending Ending;
    /// <summary>The last seat the Captain threw overboard (the one the Overboard film shows). 0 if nobody.</summary>
    public static int OverboardSeat;
    /// <summary>Every seat thrown overboard this run, in order. In co-op the others can sail on without them.</summary>
    public static readonly List<int> ThrownOverboard = new List<int>(3);
    /// <summary>The ship's time of day (DayNightCycle phase, 0-1) when the voyage ended overboard, so the film plays at
    /// the same hour instead of always at night. Negative if not recorded.</summary>
    public static float OverboardPhase = -1f;
    /// <summary>The throw was shown on the ship (OverboardThrow), so the Results film starts after the fall.</summary>
    public static bool OverboardSeenOnDeck;

    public static void Clear()
    {
        Choices.Clear();
        FinalCaptainTrust = FinalShipSafety = FinalCrewTrust = 0;
        ImpactAngle = float.NaN;
        Impact = ImpactKind.HeadOn;
        LifeboatStoreLocked = false;
        StokerSeat = 0;
        RunStartTime = Time.time;
        Mystery = null;
        IceWarningsDelivered = IceWarningsLost = IceWarningsHidden = 0;
        HasEnding = false;
        Ending = Ending.CaptainWins;
        OverboardSeat = 0;
        OverboardPhase = -1f;
        OverboardSeenOnDeck = false;
        ThrownOverboard.Clear();
    }

    /// <summary>The most recent choice a given seat made, or null.</summary>
    public static ChoiceEntry LastChoiceBy(int seat)
    {
        for (int i = Choices.Count - 1; i >= 0; i--)
            if (Choices[i].seat == seat) return Choices[i];
        return null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Choices.Clear(); ImpactAngle = float.NaN; HasEnding = false; Mystery = null; }
}
