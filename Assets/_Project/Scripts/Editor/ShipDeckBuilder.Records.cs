using System.Linq;
using UnityEditor;
using UnityEngine;

public static partial class ShipDeckBuilder
{
    [MenuItem("Port/Samprity/Upgrade Records Deck")]
    public static void UpgradeRecordsDeck()
    {
        var deck = PrefabUtility.LoadPrefabContents(PrefabPath);
        try
        {
            if (deck.GetComponentInChildren<RecordsDeck>(true) != null) return;
            BuildRecordsDeck(deck.transform);
            PrefabUtility.SaveAsPrefabAsset(deck, PrefabPath);
        }
        finally { PrefabUtility.UnloadPrefabContents(deck); }
    }

    static void BuildRecordsDeck(Transform deck)
    {
        var cabins = deck.Find("UpperDecks/Bay_48/Cabins");
        var aft = deck.Find("UpperDecks/Bay_40/Cabins");
        if (cabins == null || aft == null) throw new System.InvalidOperationException("Missing cabins over the crew quarters.");

        var wood = Loaded(darkWood, "Ship_DarkWood");
        var paint = Loaded(upperWall, "Ship_UpperWall");
        var plaster = Loaded(cream, "Ship_Cream");
        var metal = Loaded(brass, "Ship_Brass");
        var records = Group(deck, "RecordsDeck");
        records.gameObject.AddComponent<RecordsDeck>();
        var walls = Group(records, "Walls");
        var room = Group(records, "PurserOffice");
        float floor = RecordsDeck.Floor;
        float y = floor + 1.35f;
        float stern = RecordsDeck.Stern, bow = RecordsDeck.Bow;
        float wall = RecordsDeck.PortWall;

        // Retain the exterior shell and its windows. The starboard cabins become one office and landing.
        foreach (var prop in cabins.Cast<Transform>().ToArray())
        {
            if (prop.localPosition.x <= wall) continue;
            switch (prop.name)
            {
                case "Fascia": continue;
                case "OuterWall":
                    prop.gameObject.AddComponent<BoxCollider>();
                    prop.SetParent(walls, true);
                    break;
                case "Window":
                case "WindowFrame":
                    prop.SetParent(walls, true);
                    break;
                default: Object.DestroyImmediate(prop.gameObject); break;
            }
        }

        Object.DestroyImmediate(aft.Find("Floor").gameObject);
        Object.DestroyImmediate(cabins.Find("Floor").gameObject);
        // Leave the port cabins intact and open only the shaft cut by the stair flight.
        SliceFloor(aft, "PortCeiling", -CabinFloorHalfW, RecordsDeck.OpeningLeft, 40f, stern, wood, true);
        SliceFloor(aft, "StarboardCeiling", RecordsDeck.OpeningRight, CabinFloorHalfW, 40f, stern, wood, true);
        SliceFloor(aft, "AftCeiling", RecordsDeck.OpeningLeft, RecordsDeck.OpeningRight, 40f, RecordsDeck.OpeningStart, wood, true);
        SliceFloor(cabins, "PortCeiling", -CabinFloorHalfW, RecordsDeck.OpeningLeft, stern, bow, wood, true);
        SliceFloor(room, "LandingFloor", RecordsDeck.OpeningLeft, RecordsDeck.OpeningRight, RecordsDeck.StairEnd - 0.12f, bow, wood, true);
        SliceFloor(room, "OfficeFloor", RecordsDeck.OpeningRight, CabinFloorHalfW, stern, bow, wood, true);

        // Keep the two decorative cabin bays clear of the top of the stair aperture.
        foreach (var prop in aft.Cast<Transform>().ToArray())
        {
            var p = prop.localPosition;
            if (p.x >= 0.95f && p.x < 3.85f && p.z >= 44f && !prop.name.Contains("Ceiling"))
                Object.DestroyImmediate(prop.gameObject);
        }

        Box("PortBulkhead", walls, new Vector3(wall, y, (stern + bow) * 0.5f), new Vector3(0.14f, 2.7f, bow - stern), plaster);
        Box("ForwardBulkhead", walls, new Vector3(3.66f, y, bow - 0.09f), new Vector3(5.64f, 2.7f, 0.18f), plaster);
        Box("AftBulkhead", walls, new Vector3(4.66f, y, stern + 0.09f), new Vector3(3.69f, 2.7f, 0.18f), paint);
        Box("ShaftGuard", walls, new Vector3(RecordsDeck.OpeningRight + 0.04f, floor + 0.47f, (stern + RecordsDeck.StairEnd) * 0.5f),
            new Vector3(0.09f, 0.94f, RecordsDeck.StairEnd - stern), wood);

        Kit(room, "Dungeon", "table_medium", new Vector3(5.24f, floor, 51.1f), 90f);
        Kit(room, "Furniture", "lamp_table", new Vector3(5.42f, floor + 0.98f, 51.3f), 0f, Vector3.one * 0.6f, false);
        Kit(room, "Furniture", "rug_rectangle_A", new Vector3(3.55f, floor + 0.02f, 53.45f), 90f, Vector3.one * 0.64f, false);
        PointLight(room, "RecordsLamp", new Vector3(4.7f, floor + 2.35f, 52.4f), new Color(1f, 0.76f, 0.5f), 2.2f, 8f);
        Room(records, RecordsDeck.Room, new Vector3(3.7f, floor + 1.18f, 52f), new Vector3(5.64f, 2.65f, 7.84f));

        int layer = LayerMask.NameToLayer(RecordsDeck.ViewLayer);
        if (layer < 0) throw new System.InvalidOperationException("Missing RecordsDeck layer.");
        foreach (var child in records.GetComponentsInChildren<Transform>(true)) child.gameObject.layer = layer;
        BuildRecordsStairs(Group(records, "RecordsStair"), wood, metal);
    }

    static void SliceFloor(Transform parent, string name, float x0, float x1, float z0, float z1, Material mat, bool solid)
    {
        Prim(PrimitiveType.Cube, name, parent, new Vector3((x0 + x1) / 2f, CabinFloorY, (z0 + z1) / 2f),
            Vector3.zero, new Vector3(x1 - x0, 0.2f, z1 - z0), mat, solid);
    }

    static void BuildRecordsStairs(Transform stair, Material wood, Material metal)
    {
        const int steps = 24;
        var bottom = new Vector3(RecordsDeck.StairX, 0.05f, RecordsDeck.StairStart);
        var top = new Vector3(RecordsDeck.StairX, RecordsDeck.Floor, RecordsDeck.StairEnd);
        float run = top.z - bottom.z;
        float pitch = -Mathf.Atan2(top.y - bottom.y, run) * Mathf.Rad2Deg;
        var euler = new Vector3(pitch, 0f, 0f);
        var normal = Quaternion.Euler(euler) * Vector3.up;
        var centre = (bottom + top) * 0.5f;
        float length = Vector3.Distance(bottom, top);

        // Treads carry the shape. One continuous walkable surface gives feet and bots the same slope.
        var ramp = Prim(PrimitiveType.Cube, "Ramp", stair, centre - normal * 0.08f, euler,
            new Vector3(RecordsDeck.StairWidth, 0.16f, length + 0.015f), wood);
        ramp.GetComponent<Renderer>().enabled = false;
        for (int i = 0; i < steps; i++)
        {
            var step = Vector3.Lerp(bottom, top, (i + 0.5f) / steps);
            Prim(PrimitiveType.Cube, "Tread", stair, step - Vector3.up * 0.08f, Vector3.zero,
                new Vector3(RecordsDeck.StairWidth, 0.16f, run / steps + 0.01f), wood, false);
        }

        foreach (float side in new[] { -1f, 1f })
        {
            var edge = Vector3.right * side * (RecordsDeck.StairWidth * 0.5f + 0.045f);
            Prim(PrimitiveType.Cube, "Stringer", stair, centre + edge - normal * 0.10f, euler, new Vector3(0.10f, 0.30f, length), metal);
            Prim(PrimitiveType.Cube, "Handrail", stair, centre + edge + Vector3.up * 0.95f, euler, new Vector3(0.10f, 0.10f, length), wood, false);
            var barrier = Prim(PrimitiveType.Cube, "StairBarrier", stair, centre + edge + Vector3.up * 0.47f, euler,
                new Vector3(0.10f, 0.96f, length), wood);
            barrier.GetComponent<Renderer>().enabled = false;
            for (int rail = 0; rail <= 4; rail++)
            {
                var post = Vector3.Lerp(bottom, top, (rail + 0.1f) / 4.2f);
                Box("RailPost", stair, post + edge + Vector3.up * 0.44f, new Vector3(0.08f, 0.9f, 0.08f), metal, false);
            }
        }
    }

    static GameObject Box(string name, Transform parent, Vector3 centre, Vector3 size, Material mat, bool solid = true) =>
        Prim(PrimitiveType.Cube, name, parent, centre, Vector3.zero, size, mat, solid);
}
