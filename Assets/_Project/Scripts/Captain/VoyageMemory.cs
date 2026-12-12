using UnityEngine;

/// <summary>
/// "The end is never the end." The Captain remembers how the last voyage ended, across restarts and sessions
/// (PlayerPrefs), and says so when the next one begins (StanleyEvents plays the line once he's done his opening).
/// Endings are remembered by key: the four Results endings by their name, plus "BroomCloset" and "Lifeboat"
/// (StoryEnding) and "Countdown" (thrown over after the countdown).
/// </summary>
public static class VoyageMemory
{
    const string VoyagesKey = "PP.Memory.Voyages", LastKey = "PP.Memory.LastEnding", ClosetKey = "PP.Memory.ClosetVisits";

    /// <summary>How many voyages have started, this one included.</summary>
    public static int Voyages => PlayerPrefs.GetInt(VoyagesKey, 0);

    /// <summary>How the voyage before this one ended, or "" (none yet, or it was abandoned).</summary>
    public static string LastEnding { get; private set; } = "";

    static bool recordedThisVoyage;

    /// <summary>Called as a voyage starts: what's remembered becomes "last time", and the count goes up.</summary>
    public static void BeginVoyage()
    {
        LastEnding = PlayerPrefs.GetString(LastKey, "");
        PlayerPrefs.SetString(LastKey, "");
        PlayerPrefs.SetInt(VoyagesKey, Voyages + 1);
        PlayerPrefs.Save();
        recordedThisVoyage = false;
    }

    /// <summary>Remembers how this voyage ended (the first ending recorded wins).</summary>
    public static void RecordEnding(string key)
    {
        if (recordedThisVoyage || string.IsNullOrEmpty(key)) return;
        recordedThisVoyage = true;
        PlayerPrefs.SetString(LastKey, key);
        PlayerPrefs.Save();
    }

    public static void CountClosetVisit()
    {
        PlayerPrefs.SetInt(ClosetKey, ClosetVisits + 1);
        PlayerPrefs.Save();
    }

    public static int ClosetVisits => PlayerPrefs.GetInt(ClosetKey, 0);

    /// <summary>The Captain's welcome back, or null on a first voyage.</summary>
    public static string WelcomeBack()
    {
        if (Voyages <= 1) return null;
        switch (LastEnding)
        {
            case "BroomCloset":
                return "Welcome aboard, crew. And welcome back to whoever spent the last voyage in the broom closet.\n" +
                       "I've had it locked. (I haven't. I can't. It's a broom closet.)";
            case "Lifeboat":
                return "Back again? Last voyage somebody lowered a lifeboat and rowed right off the edge of my story.\n" +
                       "The sea brought you back. It always does.";
            case "Countdown":
            case nameof(Ending.Overboard):
                return "Ah. You again. Last voyage ended with someone in the sea.\n" +
                       "Let's try that again, shall we? The end is never the end.";
            case nameof(Ending.CaptainWins):
                return "Good morning, crew. Last time you did everything I asked. Everything.\n" +
                       "Let's see if you're quite so obedient today.";
            case nameof(Ending.ManySaved):
            case nameof(Ending.WhatIf):
                return "Good morning, crew. Funny. I could swear we've done this before.\n" +
                       "Last time, someone stopped listening to me. Let's not do that again.";
            default:
                return "Good morning, crew. Again. Voyage number " + Voyages + ".\n" +
                       "Same ship. Same sea. Same Captain. Do try to do as you're told this time.";
        }
    }
}
