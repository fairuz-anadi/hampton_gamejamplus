using UnityEngine;

/// <summary>
/// Things to find on the floors UpperDecksOpen opens, rebuilt with the other voyage props:
///   the Captain's log, on the desk in his cabin (floor 3): he knew you'd come up here;
///   the broom, in the broom closet (floor 2): it is a broom;
///   the lifeboat winch, on the top deck: lower the boat and row out of the story (StanleyEvents' Lifeboat ending).
/// Ship-local coordinates (UpperDecksOpen's constants).
/// </summary>
public partial class SideJobs
{
    float lifeboatArmedUntil;

    void BuildUpstairsProps()
    {
        var mood = FindAnyObjectByType<PartMood>();
        if (mood == null) return;
        var ship = mood.transform;
        var root = new GameObject("UpstairsProps").transform;
        root.SetParent(placedProps, false);
        root.SetPositionAndRotation(ship.position, ship.rotation);
        bool Focus() => GameplayCameraRig.Instance == null || !GameplayCameraRig.Instance.SharedOverview;
        bool In(Component who, string room) => Rooms.At(who.transform.position) == room;

        // The Captain's log, on his desk.
        var log = new GameObject("CaptainLog").transform;
        log.SetParent(root, false);
        log.localPosition = UpperDecksOpen.CaptainDesk + new Vector3(-0.25f, 0.76f, 0.02f);
        Block(log, new Vector3(0f, 0.025f, 0f), new Vector3(0.32f, 0.05f, 0.24f), new Color(0.42f, 0.12f, 0.1f), false);
        Block(log, new Vector3(0f, 0.052f, 0f), new Vector3(0.28f, 0.004f, 0.2f), new Color(0.93f, 0.88f, 0.76f), false);
        AddProp(log, "Read the Captain's log", who =>
        {
            var actor = who.GetComponent<ICrewActor>();
            string name = actor != null ? CrewRegistry.SeatName(actor.Seat) : "sailor";
            ClueCloseUp.Show(log, who, "THE CAPTAIN'S LOG", new[]
            {
                "Day 1.  The crew does exactly as it's told. Lovely crew.",
                "Day 2.  One of them keeps wandering off. Upstairs, of all places.",
                $"If you are reading this, {name}, you are in my cabin. Go back to work.",
                "P.S.  Grey Cove is lovely at midnight. Nobody will be watching.",
            }, Focus());
            PlayerThought.Think("He knew I'd come up here.", "captain_log");
        }, available: who => In(who, UpperDecksOpen.CaptainCabinRoom));

        // The broom.
        var broom = new GameObject("BroomProp").transform;
        broom.SetParent(root, false);
        broom.localPosition = new Vector3(-2.38f, UpperDecksOpen.Floor2 + 0.75f, 51.55f);
        AddProp(broom, "Inspect the broom", who => ClueCloseUp.Show(broom, who, "A BROOM", new[]
        {
            "It is a broom.",
            "There is nothing else in here.",
            "Why are you still in here?",
        }, Focus()), available: who => In(who, UpperDecksOpen.ClosetRoom));

        // The lifeboat winch, by the port boat in the bay over the Purser's office.
        var winch = new GameObject("LifeboatWinch").transform;
        winch.SetParent(root, false);
        winch.localPosition = new Vector3(-4.25f, UpperDecksOpen.Top, 52.6f);
        Block(winch, new Vector3(0f, 0.3f, 0f), new Vector3(0.36f, 0.6f, 0.5f), new Color(0.2f, 0.21f, 0.23f), true);
        Block(winch, new Vector3(0f, 0.68f, 0f), new Vector3(0.3f, 0.2f, 0.56f), new Color(0.62f, 0.5f, 0.26f), false);
        Block(winch, new Vector3(0.24f, 0.62f, 0.2f), new Vector3(0.08f, 0.34f, 0.05f), new Color(0.62f, 0.12f, 0.1f), false);
        Words(winch, new Vector3(0.185f, 0.36f, 0f), "BOAT 4", 0.0012f, new Color(0.9f, 0.86f, 0.7f), 60, Quaternion.Euler(0f, -90f, 0f));
        lifeboatArmedUntil = 0f;
        AddProp(winch, "Lower the lifeboat", who =>
        {
            var actor = who.GetComponent<ICrewActor>();
            var gm = GameManager.Instance;
            if (actor == null || gm == null) return;
            if (gm.State < GameState.Part2)
            {
                PlayerThought.Think("The falls are lashed tight. Not yet.", "lifeboat_early");
                return;
            }
            if (Time.time > lifeboatArmedUntil)
            {
                lifeboatArmedUntil = Time.time + 6f;
                PlayerThought.Think("Lower it? There's no climbing back aboard. (Use it again to go.)", "lifeboat_arm");
                return;
            }
            StanleyEvents.LowerLifeboat(actor.Seat);
        }, available: who => In(who, UpperDecksOpen.TopRoom));
    }
}
