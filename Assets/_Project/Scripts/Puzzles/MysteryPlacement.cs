using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>Authored filings on the working deck and safe approaches in the upstairs office.</summary>
public static class MysteryPlacement
{
    public static readonly Vector3 SafeSize = new Vector3(0.7f, 0.85f, 0.6f);
    public static readonly Vector3 DocumentSize = new Vector3(0.46f, 0.33f, 0.045f);

    struct Socket
    {
        public readonly MysteryPoint Kind;
        public readonly string Id, Room;
        public readonly Vector3 Approach, TowardProp;

        public Socket(MysteryPoint kind, string id, string room, float x, float z, Vector3 towardProp, float floor = 0.05f)
        {
            Kind = kind;
            Id = id;
            Room = room;
            Approach = new Vector3(x, floor, z);
            TowardProp = towardProp;
        }
    }

    // Ship-local coordinates. Documents mount to the named room's bulkhead, approached from the same side.
    static readonly Socket[] DeckSockets =
    {
        new Socket(MysteryPoint.Archive, "records-safe-port", RecordsDeck.Room, 3.4f, 53.8f, Vector3.forward, RecordsDeck.Floor),
        new Socket(MysteryPoint.Archive, "records-safe-starboard", RecordsDeck.Room, 5.2f, 53.8f, Vector3.forward, RecordsDeck.Floor),
        new Socket(MysteryPoint.RouteRegister, "bridge-dispatch-aft", "Bridge", 3.45f, 65.25f, Vector3.back),
        new Socket(MysteryPoint.RouteRegister, "bridge-dispatch-starboard", "Bridge", 4.65f, 67.35f, Vector3.right),
        new Socket(MysteryPoint.CompanyCountersign, "wireless-counterfoil-port", "Wireless", -3.15f, 57.25f, Vector3.back),
        new Socket(MysteryPoint.CompanyCountersign, "wireless-counterfoil-starboard", "Wireless", 3.35f, 57.25f, Vector3.back),
        new Socket(MysteryPoint.DuplicateFiling, "quarters-copy-aft", "Quarters", 3.15f, 41.25f, Vector3.back),
        new Socket(MysteryPoint.DuplicateFiling, "quarters-copy-forward", "Quarters", -3.05f, 54.75f, Vector3.forward),
    };

    public readonly struct Site
    {
        public readonly MysteryPoint Kind;
        public readonly string Id, Room;
        public readonly Vector3 Position, Approach;
        public readonly Quaternion Rotation;
        readonly Transform deck;

        public Site(MysteryPoint kind, string id, string room, Vector3 position, Vector3 approach, Quaternion rotation, Transform deck)
        {
            Kind = kind;
            Id = id;
            Room = room;
            Position = position;
            Approach = approach;
            Rotation = rotation;
            this.deck = deck;
        }

        public bool CanReach(Vector3 feet)
        {
            if (Mathf.Abs(feet.y - Approach.y) > 0.65f || FlatDistance(feet, Approach) > 0.8f) return false;
            Vector3 readPoint = Kind == MysteryPoint.Archive
                ? Position + Rotation * new Vector3(0f, 0.53f, -0.37f)
                : Position;
            return !FirstShipHit(feet + Vector3.up * 1.35f, readPoint, deck, out _);
        }
    }

    public static List<Site> FindReachableSites(Transform deck)
    {
        var valid = new List<Site>();
        if (deck == null) return valid;
        var spawn = deck.Find("Markers/Spawn_1");
        var walls = deck.Find("Walls");
        if (spawn == null || walls == null || !NavMesh.SamplePosition(spawn.position, out var start, 1.5f, NavMesh.AllAreas))
            return valid;

        var path = new NavMeshPath();
        foreach (var socket in DeckSockets)
        {
            var expected = deck.TransformPoint(socket.Approach);
            if (!NavMesh.SamplePosition(expected, out var spot, 0.38f, NavMesh.AllAreas)
                || Mathf.Abs(spot.position.y - expected.y) > 0.28f
                || Rooms.At(spot.position) != socket.Room
                || !NavMesh.CalculatePath(start.position, spot.position, NavMesh.AllAreas, path)
                || path.status != NavMeshPathStatus.PathComplete)
                continue;

            // Leave space to stand clear of furniture and of any station's Interact radius.
            if (Blocked(spot.position + Vector3.up * 0.95f, new Vector3(0.29f, 0.80f, 0.29f), Quaternion.identity, deck)
                || NearStation(spot.position))
                continue;

            Vector3 toward = deck.TransformDirection(socket.TowardProp);
            Vector3 position;
            Quaternion rotation = Quaternion.LookRotation(toward);
            if (socket.Kind == MysteryPoint.Archive)
            {
                position = expected + toward * 1.15f;
                position.y = spot.position.y;
                if (Blocked(position + Vector3.up * (SafeSize.y * 0.5f + 0.04f),
                    SafeSize * 0.5f + new Vector3(0.04f, -0.02f, 0.04f), rotation, deck)) continue;
            }
            else
            {
                var eye = spot.position + Vector3.up * 1.35f;
                if (!FirstShipHit(eye, eye + toward * 1.65f, deck, out var wall)
                    || !wall.collider.transform.IsChildOf(walls)
                    || Vector3.Dot(wall.normal, -toward) < 0.95f)
                    continue;

                position = wall.point + wall.normal * 0.035f;
                if (Blocked(position, DocumentSize * 0.5f, rotation, deck)) continue;
            }

            var site = new Site(socket.Kind, socket.Id, socket.Room, position, spot.position, rotation, deck);
            if (site.CanReach(spot.position)) valid.Add(site);
        }
        return valid;
    }

    static bool NearStation(Vector3 feet)
    {
        foreach (var station in StationRegistry.All)
            if (Vector3.Distance(feet, station.Position) < 2.75f) return true;
        return false;
    }

    static bool Blocked(Vector3 centre, Vector3 halfSize, Quaternion rotation, Transform deck)
    {
        foreach (var collider in Physics.OverlapBox(centre, halfSize, rotation, ~0, QueryTriggerInteraction.Ignore))
            if (collider.transform.IsChildOf(deck)) return true;
        return false;
    }

    static bool FirstShipHit(Vector3 from, Vector3 to, Transform deck, out RaycastHit first)
    {
        first = default;
        Vector3 offset = to - from;
        float distance = offset.magnitude;
        float nearest = distance;
        foreach (var hit in Physics.RaycastAll(from, offset / distance, distance, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.distance >= nearest || !hit.collider.transform.IsChildOf(deck)) continue;
            first = hit;
            nearest = hit.distance;
        }
        return first.collider != null;
    }

    static float FlatDistance(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));
}
