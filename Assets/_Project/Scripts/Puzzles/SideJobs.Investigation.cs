using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public partial class SideJobs
{
    Vector3? witnessDestination;
    float witnessTimeLimit = -1f;
    float witnessConversationUntil = -1f;
    float nextWitnessCheck;

    void PrepareEncounter()
    {
        if (mystery.Locations == null || mystery.EncounterPlanned || CrewRoster.Instance == null) return;

        var honest = new List<int>();
        foreach (var bot in CrewRoster.Instance.Bots)
            if (!bot.IsStoker) honest.Add(bot.Seat);
        mystery.PlanWitness(honest);

        foreach (var bot in CrewRoster.Instance.Bots)
        {
            if (bot.Seat != mystery.WitnessSeat && !bot.IsStoker) continue;
            AddProp(bot.transform, "Ask " + CrewRegistry.SeatName(bot.Seat), who => QuestionCrew(bot, who),
                available: who => CanQuestion(bot, who));
        }
    }

    /// <summary>Only the idle branch calls this. Orders, repairs, ice warnings and existing conversations take precedence.</summary>
    public static bool TryWitnessDuty(BotBrain bot) => Instance != null && Instance.WitnessDuty(bot);

    bool WitnessDuty(BotBrain bot)
    {
        var records = RecordsDeck.Instance;
        if (mystery == null || mystery != RunRecord.Mystery || records == null || mystery.WitnessSeat != bot.Seat
            || bot.IsStoker || !bot.IsFree || GameManager.Instance == null || GameManager.Instance.State != GameState.Part2)
            return false;

        if (Time.time < witnessConversationUntil)
        {
            bot.Mover.Stop();
            return true;
        }
        if (mystery.WitnessSharedWith > 0 || mystery.ArchiveOpened) return false;

        if (!witnessDestination.HasValue)
        {
            var desk = mystery.WitnessUsesOffice
                ? records.Office
                : records.transform.TransformPoint(new Vector3(0.95f, 0.05f, 51.95f));
            if (Vector3.Distance(bot.Position, desk) > 24f) return false;
            if (!NavMesh.SamplePosition(desk, out var spot, 0.65f, NavMesh.AllAreas)
                || Mathf.Abs(spot.position.y - desk.y) > 0.35f) return false;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(bot.Position, spot.position, NavMesh.AllAreas, path)
                || path.status != NavMeshPathStatus.PathComplete) return false;
            witnessDestination = spot.position;
            witnessTimeLimit = Time.time + 23f;
        }

        if (Time.time >= witnessTimeLimit) return false;
        var destination = witnessDestination.Value;
        if (Vector3.Distance(bot.Position, destination) > 0.55f) bot.Mover.GoTo(destination, 0.42f);
        else bot.Mover.Stop();
        return true;
    }

    bool CanQuestion(BotBrain bot, Component reader)
    {
        if (bot == null || !bot.IsFree || CrewWhispers.Holds(bot) || BotSocial.IsChatting(bot) || bot.WorkingAt != null)
            return false;
        if (GameManager.Instance == null || GameManager.Instance.Part < 2) return false;
        if (mystery.DiscoveredBySeat.Count == 0 && !mystery.ArchiveOpened && bot.Seat != mystery.WitnessSeat) return false;
        if (Mathf.Abs(bot.Position.y - reader.transform.position.y) > 0.7f) return false;
        var high = Vector3.up * 1.35f;
        return !Physics.Linecast(reader.transform.position + high, bot.Position + high, out var obstruction, ~0, QueryTriggerInteraction.Ignore)
            || obstruction.collider.transform.IsChildOf(bot.transform);
    }

    bool SubmitAtSafe(VoyageMystery run, string tried, int seat, Vector3 safe)
    {
        if (RunRecord.Mystery != run) return false;
        bool opened = run.SubmitPassword(tried, seat, Time.time - RunRecord.RunStartTime);
        if (opened || run.PasswordAttempts == 3)
        {
            var signal = opened ? MysterySignal.ArchiveOpened : MysterySignal.AlarmFailed;
            if (NotifyCaptain(signal, seat))
            {
                var audio = AudioBank.Load();
                if (audio != null && AudioManager.Instance != null)
                    AudioManager.Instance.PlayAt(audio.musterBell, safe, 0.45f, audio.sfx, spatial: 0.55f);
            }
        }
        if (opened && RunRecord.StokerSeat > 0)
            run.RecordFiler(CrewRegistry.CrewNameForSeat(RunRecord.StokerSeat));
        return opened;
    }

    bool NotifyCaptain(MysterySignal signal, int seat)
    {
        if (mystery == null || mystery != RunRecord.Mystery || !mystery.RecordCaptainSignal(signal)) return false;
        GameEvents.RaiseMysteryNoticed(signal, seat);
        return true;
    }

    void OnInvestigatorReport(ActiveOrder order, Choice choice)
    {
        if (choice != Choice.Obey || order.Assignee == null || order.Assignee.IsBot
            || mystery == null || mystery != RunRecord.Mystery) return;
        int seat = order.Assignee.Seat;
        if (order.Data.name == "10_CaptainsLog" && mystery.RecordLogRegister(seat))
            PlayerThought.Think($"The log cover says Register {mystery.RouteRegister}.", "purser-log");
        if (order.Data.kind == OrderKind.Normal && mystery.ArchiveOpened)
            NotifyCaptain(MysterySignal.BackOnDuty, seat);
    }

    void WatchRecordsStairs()
    {
        var records = RecordsDeck.Instance;
        if (records == null || Time.time < nextWitnessCheck || (mystery.CaptainSignals & MysterySignal.StairWitnessed) != 0) return;
        nextWitnessCheck = Time.time + 0.4f;
        foreach (var c in CrewRegistry.All)
            if (!c.IsBot && !c.IsLockedOut && c is Component human && records.OnFlight(c.Position)
                && SeenByOfficer(human))
            {
                NotifyCaptain(MysterySignal.StairWitnessed, c.Seat);
                return;
            }
    }

    static bool SeenByOfficer(Component human)
    {
        var stoker = CrewRegistry.Stoker as Component;
        return CanSee(CaptainOnDeck.Instance != null ? CaptainOnDeck.Instance.transform : null, human.transform)
            || CanSee(stoker != null ? stoker.transform : null, human.transform);
    }

    static bool CanSee(Transform watcher, Transform human)
    {
        if (watcher == null) return false;
        Vector3 offset = human.position - watcher.position;
        if (offset.sqrMagnitude > 24f || Mathf.Abs(offset.y) > 1.35f || Vector3.Dot(watcher.forward, offset.normalized) < 0.2f)
            return false;
        var eye = Vector3.up * 1.45f;
        foreach (var hit in Physics.RaycastAll(watcher.position + eye, offset.normalized, offset.magnitude,
            ~0, QueryTriggerInteraction.Ignore))
            if (!hit.collider.transform.IsChildOf(watcher) && !hit.collider.transform.IsChildOf(human)) return false;
        return true;
    }

    void QuestionCrew(BotBrain bot, Component who)
    {
        var actor = who.GetComponent<ICrewActor>();
        if (actor == null || !CanQuestion(bot, who)) return;

        string[] lines;
        if (bot.IsStoker)
        {
            mystery.QuestionStoker(actor.Seat);
            if (!mystery.ArchiveOpened) NotifyCaptain(MysterySignal.StokerReported, actor.Seat);
            lines = mystery.ArchiveOpened
                ? new[] { "A date on a form proves nothing.", "I was told to file it, that's all." }
                : new[] { "No warning reached the bridge.", "Ask the Captain. He'll tell you." };
        }
        else
        {
            witnessConversationUntil = Time.time + 3f;
            if (mystery.ArchiveOpened)
                lines = new[] { "Read the date on that report.", "He signed it before we left port." };
            else if ((MeterSystem.Instance?.CrewTrust ?? 60) < 35 && mystery.DiscoveredBySeat.Count == 0)
                lines = new[] { "I've got work to do.", "Try the clerk's copy by the bunks." };
            else
            {
                mystery.ShareCountersign(actor.Seat);
                lines = new[] { $"Company mark {mystery.CompanyCountersign}.", "Put it after the chart register.", "I was filing it for the Purser." };
            }
        }

        bool focus = GameplayCameraRig.Instance == null || !GameplayCameraRig.Instance.SharedOverview;
        ClueCloseUp.Show(bot.transform, who, CrewRegistry.SeatName(bot.Seat), lines, focus);
    }
}
