using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

public enum MysteryPoint
{
    Archive,
    RouteRegister,
    CompanyCountersign,
    DuplicateFiling,
}

[Flags]
public enum MysterySignal
{
    None = 0,
    StairWitnessed = 1,
    FilingWitnessed = 2,
    StokerReported = 4,
    AlarmFailed = 8,
    ArchiveOpened = 16,
    BackOnDuty = 32,
}

/// <summary>The shared case for one voyage. It outlives the ship scene so Results can read it.</summary>
public sealed class VoyageMystery
{
    public const int CodeLength = 4;

    public int Seed { get; }
    public string RouteRegister { get; }
    public string CompanyCountersign { get; }
    public string Password => RouteRegister + CompanyCountersign;
    public IReadOnlyDictionary<MysteryPoint, string> Locations { get; private set; }
    public IReadOnlyDictionary<MysteryPoint, int> DiscoveredBySeat { get; }
    public int PasswordAttempts { get; private set; }
    public int WitnessSeat { get; private set; }
    public bool WitnessUsesOffice { get; private set; }
    public int WitnessSharedWith { get; private set; }
    public int StokerQuestionedBy { get; private set; }
    public bool EncounterPlanned { get; private set; }
    public MysterySignal CaptainSignals { get; private set; }
    public bool CaptainAware => CaptainSignals != MysterySignal.None;
    public string FilerName { get; private set; }
    public int LogRegisterReadBy { get; private set; }
    public int TelegramReadBy { get; private set; }
    public bool KnowsRegister => LogRegisterReadBy > 0 || discoveries.ContainsKey(MysteryPoint.RouteRegister) || discoveries.ContainsKey(MysteryPoint.DuplicateFiling);
    public bool KnowsCountersign => WitnessSharedWith > 0 || TelegramReadBy > 0 || discoveries.ContainsKey(MysteryPoint.CompanyCountersign)
        || discoveries.ContainsKey(MysteryPoint.DuplicateFiling);
    public int OpenedBySeat { get; private set; }
    public float? OpenedAtSeconds { get; private set; }
    public bool ArchiveOpened => OpenedAtSeconds.HasValue;

    readonly Dictionary<MysteryPoint, int> discoveries = new Dictionary<MysteryPoint, int>();

    public VoyageMystery(int seed)
    {
        Seed = seed;
        RouteRegister = (10 + Draw(0x2934D102u, 90)).ToString("D2", CultureInfo.InvariantCulture);
        CompanyCountersign = Draw(0x581AC603u, 100).ToString("D2", CultureInfo.InvariantCulture);
        DiscoveredBySeat = new ReadOnlyDictionary<MysteryPoint, int>(discoveries);
    }

    /// <summary>Choose once from reachable sockets. A case is playable only if both documentary routes exist.</summary>
    public bool TryPlace(IEnumerable<(MysteryPoint kind, string id)> validated)
    {
        if (Locations != null) return true;

        var candidates = new Dictionary<MysteryPoint, List<string>>();
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (kind, id) in validated)
        {
            if (string.IsNullOrEmpty(id) || !usedIds.Add(id)) return false;
            if (!candidates.TryGetValue(kind, out var ids))
                candidates.Add(kind, ids = new List<string>());
            ids.Add(id);
        }

        var selected = new Dictionary<MysteryPoint, string>();
        foreach (MysteryPoint kind in Enum.GetValues(typeof(MysteryPoint)))
        {
            if (!candidates.TryGetValue(kind, out var ids)) return false;
            // Scene creation order and other gameplay's random draws do not affect the case.
            ids.Sort(StringComparer.Ordinal);
            selected.Add(kind, ids[Draw(0xA62294D9u + (uint)kind, ids.Count)]);
        }
        Locations = new ReadOnlyDictionary<MysteryPoint, string>(selected);
        return true;
    }

    public bool Discover(MysteryPoint clue, int seat)
    {
        if (seat <= 0 || clue == MysteryPoint.Archive || Locations == null || !Locations.ContainsKey(clue)) return false;
        return discoveries.TryAdd(clue, seat);
    }

    internal int ChooseStoker(int count) => Draw(0x2700871Du, count);

    public void PlanWitness(IEnumerable<int> availableSeats)
    {
        if (EncounterPlanned) return;
        var seats = new List<int>(availableSeats);
        seats.RemoveAll(seat => seat <= 0);
        seats.Sort();
        if (seats.Count > 0) WitnessSeat = seats[Draw(0x1C71ABC7u, seats.Count)];
        WitnessUsesOffice = seats.Count >= 2 && Draw(0x25D81507u, 2) == 0;
        EncounterPlanned = true;
    }

    public void ShareCountersign(int seat)
    {
        if (WitnessSeat > 0 && seat > 0 && WitnessSharedWith == 0) WitnessSharedWith = seat;
    }

    public bool RecordCaptainSignal(MysterySignal signal)
    {
        if (signal == MysterySignal.None || (CaptainSignals & signal) != 0) return false;
        CaptainSignals |= signal;
        return true;
    }

    public bool RecordLogRegister(int seat)
    {
        if (seat <= 0 || LogRegisterReadBy != 0) return false;
        LogRegisterReadBy = seat;
        return true;
    }

    public void ReadTelegram(int seat)
    {
        if (seat > 0 && TelegramReadBy == 0) TelegramReadBy = seat;
    }

    public void RecordFiler(string name)
    {
        if (FilerName == null && !string.IsNullOrEmpty(name)) FilerName = name;
    }

    public void QuestionStoker(int seat)
    {
        if (seat > 0 && StokerQuestionedBy == 0) StokerQuestionedBy = seat;
    }

    public bool SubmitPassword(string entry, int seat, float elapsedSeconds)
    {
        if (seat <= 0 || ArchiveOpened || Locations == null || entry == null || entry.Length != CodeLength) return false;
        foreach (char digit in entry)
            if (digit < '0' || digit > '9') return false;

        PasswordAttempts++;
        if (!string.Equals(entry, Password, StringComparison.Ordinal)) return false;

        OpenedBySeat = seat;
        OpenedAtSeconds = elapsedSeconds;
        return true;
    }

    int Draw(uint salt, int count)
    {
        // Fixed 32-bit mixing keeps a seed reproducible across runtimes without touching UnityEngine.Random.
        unchecked
        {
            uint value = (uint)Seed + salt;
            value = (value ^ (value >> 16)) * 0x7FEB352Du;
            value = (value ^ (value >> 15)) * 0x846CA68Bu;
            value ^= value >> 16;
            return (int)(value % (uint)count);
        }
    }
}
