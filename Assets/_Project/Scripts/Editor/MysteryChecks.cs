using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Run with -batchmode -executeMethod MysteryChecks.RunBatch (the check exits the editor).</summary>
public static class MysteryChecks
{
    const int ReplaySeed = -931;

    static bool previousOptionsEnabled, running;
    static EnterPlayModeOptions previousOptions;
    static double deadline;
    static VoyageMystery original;
    static int originalStoker;

    public static void RunBatch()
    {
        running = false;
        original = null;
        previousOptionsEnabled = EditorSettings.enterPlayModeOptionsEnabled;
        previousOptions = EditorSettings.enterPlayModeOptions;
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;

        EditorSceneManager.OpenScene(OpeningSceneBuilder.ShipScenePath, OpenSceneMode.Single);
        deadline = EditorApplication.timeSinceStartup + 90;
        EditorApplication.update += Tick;
        EditorApplication.playModeStateChanged += OnPlayMode;
        EditorApplication.EnterPlaymode();
    }

    static void OnPlayMode(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode) running = true;
    }

    static void Tick()
    {
        try
        {
            Require(EditorApplication.timeSinceStartup < deadline, "Timed out waiting for the ship's mystery props.");
            if (!running || RunRecord.Mystery == null) return;
            if (RunRecord.Mystery.Locations == null)
            {
                if (Time.time - RunRecord.RunStartTime < 3f) return;
                CheckRecordsDeck();
                var deck = RecordsDeck.Instance.transform.parent;
                throw new InvalidOperationException("No complete filing layout. Reachable sockets: " +
                    string.Join(", ", MysteryPlacement.FindReachableSites(deck).Select(site => site.Id)));
            }
            var run = RunRecord.Mystery;
            if (original == null)
            {
                // Use the exact same seed for the two comparison runs, regardless of command-line flags.
                if (run.Seed != ReplaySeed)
                {
                    GameManager.Instance.StartSeededRun(ReplaySeed);
                    return;
                }

                CheckRecordsDeck();
                var mood = UnityEngine.Object.FindAnyObjectByType<PartMood>();
                var sites = MysteryPlacement.FindReachableSites(mood.transform);
                foreach (MysteryPoint kind in Enum.GetValues(typeof(MysteryPoint)))
                    Require(sites.Count(site => site.Kind == kind) >= 2, $"Need two reachable {kind} sockets in Ship.");
                foreach (var site in sites)
                {
                    Require(site.CanReach(site.Approach), $"{site.Id}: no clear approach.");
                    Require(!site.CanReach(site.Approach + Vector3.up * 3.7f), $"{site.Id}: usable from the cabin deck.");
                }

                var candidates = sites.Select(site => (site.Kind, site.Id)).ToArray();
                for (int seed = -512; seed < 512; seed++)
                {
                    var a = new VoyageMystery(seed);
                    var b = new VoyageMystery(seed);
                    Require(a.TryPlace(candidates) && b.TryPlace(candidates.Reverse()), $"Incomplete layout for seed {seed}.");
                    Require(a.Password == b.Password && a.Locations.All(loc => b.Locations[loc.Key] == loc.Value),
                        $"Seed {seed} changed with candidate order.");
                    Require(a.Password.Length == VoyageMystery.CodeLength && a.Password.All(c => c >= '0' && c <= '9'),
                        $"Invalid password at seed {seed}.");
                }

                Require(run.EncounterPlanned && run.WitnessSeat > 0 && run.WitnessSeat != RunRecord.StokerSeat,
                    "The witness is missing or confused with the Stoker.");
                run.ShareCountersign(2);
                Require(run.WitnessSharedWith == 2 && run.KnowsCountersign && !run.KnowsRegister, "The witness's hint was not shared.");
                Require(run.Discover(MysteryPoint.DuplicateFiling, 1) && !run.Discover(MysteryPoint.DuplicateFiling, 2),
                    "A discovery should stay attributed to its first finder.");
                Require(!run.SubmitPassword("0000", 2, 5) && run.SubmitPassword(run.Password, 1, 6)
                    && !run.SubmitPassword(run.Password, 2, 7) && run.PasswordAttempts == 2 && run.OpenedBySeat == 1,
                    "The first correct attempt should open the archive once.");
                Require(!run.CaptainAware, "A private discovery or a state-only unlock notified the Captain without a witness or alarm.");
                Require(run.RecordCaptainSignal(MysterySignal.ArchiveOpened) && run.CaptainAware
                    && !run.RecordCaptainSignal(MysterySignal.ArchiveOpened), "The alarm did not notify the Captain exactly once.");
                original = run;
                originalStoker = RunRecord.StokerSeat;
                GameManager.Instance.StartSeededRun(ReplaySeed);
                return;
            }

            Require(run != original && run.Seed == ReplaySeed && run.Password == original.Password
                && original.Locations.All(loc => run.Locations[loc.Key] == loc.Value), "Restart changed the seeded case.");
            Require(run.EncounterPlanned && run.WitnessSeat == original.WitnessSeat
                && run.WitnessUsesOffice == original.WitnessUsesOffice && RunRecord.StokerSeat == originalStoker,
                "Crew roles or the witness's duty changed when replaying the same seed.");
            Require(run.DiscoveredBySeat.Count == 0 && run.WitnessSharedWith == 0 && run.PasswordAttempts == 0 && !run.ArchiveOpened && !run.CaptainAware,
                "Restart kept investigation progress.");
            Require(GameObject.Find("SecretRoom") != null || GameObject.Find("SideJob_Safe") != null, "The archive is absent from the rebuilt ship.");
            Finish(null);
        }
        catch (Exception exception) { Finish(exception.Message); }
    }

    static void CheckRecordsDeck()
    {
        var records = RecordsDeck.Instance;
        Require(records != null, "The ship has no records deck. Run Port > Samprity > Upgrade Records Deck.");
        Require(RoomVolume.RoomAt(records.Office) == RecordsDeck.Room &&
            RoomVolume.RoomAt(new Vector3(records.Office.x, 0.1f, records.Office.z)) == "Quarters",
            "The rooms above and below the office overlap.");
        Require(NavMesh.SamplePosition(records.StairFoot, out var foot, 0.65f, NavMesh.AllAreas), "The lower stairs are off the NavMesh.");
        Require(NavMesh.SamplePosition(records.Office, out var office, 0.65f, NavMesh.AllAreas), "The records office is off the NavMesh.");
        var path = new NavMeshPath();
        if (!NavMesh.CalculatePath(foot.position, office.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
        {
            var samples = new System.Collections.Generic.List<string>();
            for (int i = 0; i <= 10; i++)
            {
                var target = Vector3.Lerp(records.StairFoot, records.Landing, i / 10f);
                var result = new NavMeshPath();
                if (NavMesh.SamplePosition(target, out var hit, 0.56f, NavMesh.AllAreas))
                {
                    NavMesh.CalculatePath(foot.position, hit.position, NavMesh.AllAreas, result);
                    samples.Add($"{target.z:F1}: {hit.position.y:F2}/{result.status}");
                }
                else samples.Add($"{target.z:F1}: no mesh");
            }
            throw new InvalidOperationException("A bot cannot climb to the records office. Stair mesh " + string.Join(", ", samples));
        }
        Require(NavMesh.CalculatePath(office.position, foot.position, NavMesh.AllAreas, path)
            && path.status == NavMeshPathStatus.PathComplete, "A bot cannot return to the working deck.");

        var walker = new GameObject("Records Stair Check");
        try
        {
            walker.transform.position = records.StairFoot + Vector3.up * 0.04f;
            var controller = walker.AddComponent<CharacterController>();
            controller.radius = 0.32f;
            controller.height = 1.8f;
            controller.center = Vector3.up * 0.9f;
            Physics.SyncTransforms();
            var forward = records.transform.forward * 0.06f;
            for (int i = 0; i < 159; i++) controller.Move(forward - Vector3.up * 0.022f);
            Require(records.Upstairs(walker.transform.position), $"The character could not walk upstairs: {walker.transform.position}.");
            for (int i = 0; i < 159; i++) controller.Move(-forward - Vector3.up * 0.07f);
            Require(Mathf.Abs(walker.transform.position.y - records.StairFoot.y) < 0.35f,
                $"The character could not walk back downstairs: {walker.transform.position}.");
        }
        finally { UnityEngine.Object.Destroy(walker); }

        float roof = ShipCeiling.ClearDistance(records.Office + Vector3.up * 1.4f, Vector3.up, 6f);
        Require(roof > 0.5f && roof < 1.7f, $"The follow camera can escape the office ceiling: ceiling distance {roof:F2} m.");
    }

    static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    static void Finish(string failure)
    {
        EditorApplication.update -= Tick;
        EditorApplication.playModeStateChanged -= OnPlayMode;
        EditorSettings.enterPlayModeOptionsEnabled = previousOptionsEnabled;
        EditorSettings.enterPlayModeOptions = previousOptions;
        running = false;
        if (failure == null) Debug.Log("[MysteryChecks] PASS: stairs both ways, bot NavMesh, camera ceiling, reachable sockets, floor separation, 1,024 seeds, and seeded restart.");
        else Debug.LogError("[MysteryChecks] " + failure);
        if (EditorApplication.isPlaying) EditorApplication.ExitPlaymode();
        EditorApplication.delayCall += () => EditorApplication.Exit(failure == null ? 0 : 1);
    }
}
