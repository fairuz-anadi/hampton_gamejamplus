using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// The Captain's secret room (after the hidden passage that the code 2845 opens in The Stanley Parable). It replaces
/// the Purser's safe. A false bulkhead closes off the forward strip of the Purser's office. It carries a portrait of
/// the Captain and a small brass keypad marked PRIVATE beside a hidden door. The password (register, then
/// countersign) is typed by hand on that keypad (WallKeypad), through the same SubmitAtSafe as before, so the mystery, its clues,
/// the Captain's reactions and the results are unchanged. The right code swings the door open on a narrow cabin lit by
/// one red lamp. Inside are three things to read:
///   the typewriter:     tonight's orders, typed before he gave them, with the *hic*s written in. The drunk act is staged.
///   the insurance file: the evidence the safe used to hold (ice warning RECEIVED, loss statement dated yesterday...).
///   the private wire:   his last message to Grey Cove.
/// Reading all three, the player thinks "He was never drunk. He's been writing this all night."
/// Everything is built in code under VoyageProps, so it's rebuilt and cleared with the other props, and nothing in the
/// ShipDeck prefab changes. If the room can't fit, BuildSafe falls back to the old safe.
/// Coordinates are RecordsDeck-local. The office floor runs x 2.82-6.48 and z 48-55.82 (the inside of the forward
/// bulkhead), and the forward strip from z 54.4 is free of furniture.
/// </summary>
public partial class SideJobs
{
    const float PanelZ = 54.45f, RoomFront = 55.82f, RoomLeft = 2.86f, RoomRight = 6.42f;
    const float DoorWidth = 0.9f, DoorHeight = 2.05f, WallHeight = 2.7f;

    public const string SecretThought = "He was never drunk. He's been writing this all night.";

    static readonly Color Plaster = new Color(0.86f, 0.8f, 0.68f);
    static readonly Color DarkWood = new Color(0.29f, 0.18f, 0.11f);
    static readonly Color BrassTone = new Color(0.8f, 0.63f, 0.3f);
    static readonly Color Iron = new Color(0.16f, 0.17f, 0.19f);

    Transform secretDoor;
    Light secretLamp;
    bool secretDoorOpen;
    readonly HashSet<string> secretRead = new HashSet<string>();

    /// <summary>Builds the panel, door and room for this voyage's archive. False if there's no records deck.</summary>
    bool BuildSecretRoom(VoyageMystery run, MysteryPlacement.Site site)
    {
        BuildUpstairsProps(); // the log, the broom and the lifeboat winch on the floors above (SideJobs.Upstairs.cs)
        var records = RecordsDeck.Instance;
        if (records == null) return false;

        secretDoorOpen = false;
        secretRead.Clear();

        var root = new GameObject("SecretRoom").transform;
        root.SetParent(placedProps, false);
        root.SetPositionAndRotation(records.transform.position, records.transform.rotation);
        float F = RecordsDeck.Floor;

        // The door lines up with the archive's approach, so the clues' placement still decides where you stand.
        float doorX = Mathf.Clamp(records.transform.InverseTransformPoint(site.Position).x, 3.65f, 5.65f);
        float hingeX = doorX - DoorWidth * 0.5f;

        // The false bulkhead, in three pieces round the doorway, and a side wall closing it off from the landing.
        Wall(root, RoomLeft, hingeX, PanelZ, F);
        Wall(root, doorX + DoorWidth * 0.5f, RoomRight, PanelZ, F);
        Solid(root, "Lintel", new Vector3(doorX, F + (DoorHeight + WallHeight) * 0.5f, PanelZ),
            new Vector3(DoorWidth, WallHeight - DoorHeight, 0.1f), Plaster);
        Solid(root, "SideWall", new Vector3(RoomLeft - 0.02f, F + WallHeight * 0.5f, (PanelZ + RoomFront) * 0.5f),
            new Vector3(0.1f, WallHeight, RoomFront - PanelZ), Plaster);
        // A dado rail so it reads as panelling rather than a plain block.
        Block(root, new Vector3((RoomLeft + RoomRight) * 0.5f, F + 0.95f, PanelZ - 0.06f),
            new Vector3(RoomRight - RoomLeft, 0.05f, 0.03f), DarkWood, false);

        // The hidden door: hinged on its left edge, flush with the panelling.
        secretDoor = new GameObject("SecretDoor").transform;
        secretDoor.SetParent(root, false);
        secretDoor.localPosition = new Vector3(hingeX, F, PanelZ);
        Block(secretDoor, new Vector3(DoorWidth * 0.5f, DoorHeight * 0.5f, 0f), new Vector3(DoorWidth - 0.02f, DoorHeight, 0.07f), Plaster, true);
        Block(secretDoor, new Vector3(DoorWidth * 0.5f, 0.95f, -0.05f), new Vector3(DoorWidth - 0.02f, 0.05f, 0.03f), DarkWood, false);

        // The portrait of the Captain, on the wide side of the door.
        bool leftWide = hingeX - RoomLeft > RoomRight - (doorX + DoorWidth * 0.5f);
        float portraitX = leftWide ? (RoomLeft + hingeX) * 0.5f : (doorX + DoorWidth * 0.5f + RoomRight) * 0.5f;
        var portrait = new GameObject("CaptainPortrait").transform;
        portrait.SetParent(root, false);
        portrait.localPosition = new Vector3(portraitX, F + 1.6f, PanelZ - 0.06f);
        Block(portrait, Vector3.zero, new Vector3(0.62f, 0.78f, 0.04f), BrassTone, false);
        Block(portrait, new Vector3(0f, 0f, -0.012f), new Vector3(0.52f, 0.68f, 0.03f), new Color(0.2f, 0.24f, 0.33f), false);
        Block(portrait, new Vector3(0f, 0.08f, -0.03f), new Vector3(0.2f, 0.26f, 0.01f), new Color(0.82f, 0.68f, 0.56f), false);
        Block(portrait, new Vector3(0f, 0.22f, -0.035f), new Vector3(0.26f, 0.07f, 0.01f), Iron, false);
        Words(portrait, new Vector3(0f, -0.3f, -0.04f), "THE MASTER", 0.0022f, BrassTone, 40);

        // The keypad, half hidden on the latch side of the door.
        float keypadX = doorX + DoorWidth * 0.5f + 0.25f;
        if (keypadX > RoomRight - 0.4f) keypadX = hingeX - 0.45f;
        // A real keypad on the wall, typed by hand (WallKeypad). Same code, same SubmitAtSafe as the old pop-up.
        var wallPad = WallKeypad.Build(root, new Vector3(keypadX, F + 1.3f, PanelZ - 0.07f), font,
            tried => SubmitAtSafe(run, tried, SeatOf(WallKeypad.Open), root.TransformPoint(new Vector3(keypadX, F + 1.3f, PanelZ))),
            OpenSecretDoor,
            () => run.KnowsRegister || run.KnowsCountersign
                ? $"Crew notes\nRegister {(run.KnowsRegister ? run.RouteRegister : "__")}\nCountersign {(run.KnowsCountersign ? run.CompanyCountersign : "__")}"
                : null,
            VoyageMystery.CodeLength);
        var keypad = wallPad.transform;

        // Inside: the red lamp (lit once the door opens) and the three things to read.
        secretLamp = new GameObject("SecretLamp").AddComponent<Light>();
        secretLamp.transform.SetParent(root, false);
        secretLamp.transform.localPosition = new Vector3((RoomLeft + RoomRight) * 0.5f, F + 2.3f, (PanelZ + RoomFront) * 0.5f);
        secretLamp.type = LightType.Point;
        secretLamp.color = new Color(1f, 0.22f, 0.16f);
        secretLamp.intensity = 2.2f;
        secretLamp.range = 4f;
        secretLamp.shadows = LightShadows.None;
        secretLamp.enabled = false;

        var typewriter = Furniture(root, "Typewriter", 4.65f, new Vector3(1.0f, 0.78f, 0.42f), DarkWood);
        Block(typewriter, new Vector3(0f, 0.86f, 0.02f), new Vector3(0.42f, 0.14f, 0.3f), Iron, false);
        Block(typewriter, new Vector3(0f, 1.0f, 0.1f), new Vector3(0.3f, 0.16f, 0.01f), new Color(0.95f, 0.92f, 0.84f), false);
        var file = Furniture(root, "InsuranceFile", 6.0f, new Vector3(0.6f, 1.1f, 0.42f), new Color(0.32f, 0.36f, 0.3f));
        Block(file, new Vector3(0f, 1.13f, 0f), new Vector3(0.34f, 0.04f, 0.26f), new Color(0.78f, 0.66f, 0.42f), false);
        var wire = Furniture(root, "PrivateWire", 3.3f, new Vector3(0.6f, 0.82f, 0.42f), DarkWood);
        Block(wire, new Vector3(0f, 0.86f, 0f), new Vector3(0.16f, 0.05f, 0.1f), BrassTone, false);
        Block(wire, new Vector3(0.18f, 0.92f, 0.05f), new Vector3(0.12f, 0.16f, 0.1f), Iron, false);

        int layer = LayerMask.NameToLayer(RecordsDeck.ViewLayer);
        if (layer >= 0)
            foreach (var child in root.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;

        bool Front(Component who) => records.Upstairs(who.transform.position)
            && root.InverseTransformPoint(who.transform.position).z < PanelZ;
        bool Inside(Component who) => records.Upstairs(who.transform.position)
            && root.InverseTransformPoint(who.transform.position).z > PanelZ;
        bool Focus() => GameplayCameraRig.Instance == null || !GameplayCameraRig.Instance.SharedOverview;

        AddProp(keypad, "Use the keypad", who =>
        {
            if (who.GetComponent<ICrewActor>() == null || run.ArchiveOpened) return;
            wallPad.Use(who);
        }, available: who => !run.ArchiveOpened && !WallKeypad.IsOpen && Front(who));

        AddProp(typewriter, "Read the typewriter", who => ReadSecret(typewriter, who, "THE CAPTAIN'S TYPEWRITER", new[]
        {
            "ORDER 7.  File the ice warning. Unread.  *clink*",
            "ORDER 8.  Open door four.  *hic*  (slur it)",
            "ORDER 11.  Two points north. Slur \"compass\".",
            "This is your Captain speaking. Well, typing.",
        }, Focus()), available: who => secretDoorOpen && Inside(who));

        AddProp(file, "Read the insurance file", who => ReadSecret(file, who, "INSURANCE FILE", new[]
        {
            "Ice warning · stamped RECEIVED",
            "Loss statement · dated yesterday",
            "Cause: Captain intoxicated.",
            string.IsNullOrEmpty(run.FilerName) ? "Payable at Grey Cove." : $"Filed by {run.FilerName}.",
        }, Focus()), available: who => secretDoorOpen && Inside(who));

        AddProp(wire, "Read the private wire", who => ReadSecret(wire, who, "PRIVATE WIRE · LAST MESSAGE", new[]
        {
            "GREY COVE.  ARRIVING MIDNIGHT.",
            "NO BOATS LAUNCHED.  NO WITNESSES.",
            "SIGNED:  THE MASTER",
        }, Focus()), available: who => secretDoorOpen && Inside(who));

        if (run.ArchiveOpened) OpenSecretDoor();
        return true;
    }

    static int SeatOf(WallKeypad pad)
    {
        var user = pad != null ? pad.User : null;
        var actor = user != null ? user.GetComponent<ICrewActor>() : null;
        return actor != null ? actor.Seat : 1;
    }

    void OpenSecretDoor()
    {
        if (secretDoorOpen || secretDoor == null) return;
        secretDoorOpen = true;
        if (secretLamp != null) secretLamp.enabled = true;
        StartCoroutine(SwingDoor(secretDoor));
    }

    IEnumerator SwingDoor(Transform door)
    {
        // Swings inward, into the secret room, so it never blocks the office.
        const float seconds = 1.2f;
        for (float t = 0f; t < seconds && door != null; t += Time.deltaTime)
        {
            float k = t / seconds;
            door.localRotation = Quaternion.Euler(0f, -100f * (1f - (1f - k) * (1f - k)), 0f);
            yield return null;
        }
        if (door != null) door.localRotation = Quaternion.Euler(0f, -100f, 0f);
    }

    void ReadSecret(Transform clue, Component who, string title, string[] lines, bool focus)
    {
        ClueCloseUp.Show(clue, who, title, lines, focus);
        if (secretRead.Add(title) && secretRead.Count == 3) PlayerThought.Think(SecretThought, "secret-room");
    }

    void Wall(Transform root, float x0, float x1, float z, float floor)
    {
        if (x1 - x0 < 0.05f) return;
        Solid(root, "FalseBulkhead", new Vector3((x0 + x1) * 0.5f, floor + WallHeight * 0.5f, z), new Vector3(x1 - x0, WallHeight, 0.1f), Plaster);
    }

    /// <summary>A walled block the player bumps into and the bots walk round.</summary>
    Transform Solid(Transform root, string name, Vector3 local, Vector3 size, Color color)
    {
        var block = Block(root, local, size, color, true);
        block.name = name;
        var obstacle = block.gameObject.AddComponent<NavMeshObstacle>();
        obstacle.shape = NavMeshObstacleShape.Box;
        obstacle.size = Vector3.one; // the cube's own unit size, scaled with it
        obstacle.carving = true;
        return block;
    }

    /// <summary>A piece of furniture against the forward bulkhead, its local origin on the floor.</summary>
    Transform Furniture(Transform root, string name, float x, Vector3 size, Color color)
    {
        var t = new GameObject(name).transform;
        t.SetParent(root, false);
        t.localPosition = new Vector3(Mathf.Clamp(x, RoomLeft + size.x * 0.5f + 0.05f, RoomRight - size.x * 0.5f - 0.05f),
            RecordsDeck.Floor, RoomFront - size.z * 0.5f - 0.02f);
        Block(t, new Vector3(0f, size.y * 0.5f, 0f), size, color, true);
        return t;
    }
}
