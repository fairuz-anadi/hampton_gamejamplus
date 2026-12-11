using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Builds the ShipDeck prefab (the whole playable deck, stern to bow) and drops it into Samprity_Art.unity
/// with a walkable player. Owner: Samprity. Anadi drops the prefab into Ship.unity; Riham bakes the NavMesh on it.
///   In the Editor:  Port > Samprity > Build Ship Deck
///   Headless:       Unity.exe -batchmode -projectPath . -executeMethod ShipDeckBuilder.BuildBatch -quit
///
/// Layout (metres, bow is +Z, KayKit's 4 m grid, 12 m wide, open tops so the follow camera can rise over walls):
///   Boiler   z  0-8    boiler + coal chute (2-person)
///   Corridor z  8-16   4 m passage, lifeboat store to port, lever bank + muster bell to starboard
///   Wireless z 16-24   wireless desk, message tray
///   Bridge   z 24-32   ship's wheel (2-person), telegraph, chart table
///   Bow      z 32-36   open deck with railings
/// Markers teammates use: Station_*, WorkSpot_A/B, StatusLight, Spawn_1-4, PickUp_IceWarning, DropPoint_Bridge, Speaker_*.
/// </summary>
public static partial class ShipDeckBuilder
{
    public const string PrefabPath = "Assets/_Project/Prefabs/Environment/ShipDeck.prefab";
    public const string ScenePath = "Assets/_Project/Scenes/Sandbox/Samprity_Art.unity";
    const string KayKit = "Assets/_Project/Art/ThirdParty/KayKit";
    const string MatFolder = "Assets/_Project/Art/Materials/Ship";
    public const string BridgeChartPath = "Assets/_Project/Art/Textures/BridgeChart.png";
    const float WallScaleY = 0.7f; // KayKit walls are 4 m; 2.8 m fits human-sized crew and stays readable from the follow camera
    const string ParticleSource = "Packages/com.unity.render-pipelines.universal/Runtime/Materials/ParticlesUnlit.mat";

    static Material navyWall, darkFloor, brass, coal, cream, darkWood, steel, hull, sea, fire, statusRed, white, lampGlass,
        redPaint, buff, portholeGlow, smokeMat, steamMat, emberMat, dustMat;

    [MenuItem("Port/Samprity/Build Ship Deck")]
    public static void Build()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        MovementPrototypeBuilder.SetUpCharacterImport();
        var locomotion = MovementPrototypeBuilder.BuildLocomotionController();
        RenderLookSetup.Apply();
        CreateMaterials();
        StylizedLook.Apply(); // ship, KayKit and crew materials onto the painterly toon shader

        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        foreach (var go in scene.GetRootGameObjects()) Object.DestroyImmediate(go);

        var deck = BuildDeck();
        MovementPrototypeBuilder.EnsureFolder(System.IO.Path.GetDirectoryName(PrefabPath).Replace('\\', '/'));
        PrefabUtility.SaveAsPrefabAssetAndConnect(deck, PrefabPath, InteractionMode.AutomatedAction);

        var player = MovementPrototypeBuilder.BuildPlayer(locomotion);
        var spawn = deck.transform.Find("Markers/Spawn_1");
        player.GetComponent<ThirdPersonMover>().Teleport(spawn.position, spawn.eulerAngles.y);
        MovementPrototypeBuilder.BuildCamera(player);
        deck.GetComponent<PartMood>().ApplyImmediate(1);

        EditorSceneManager.SaveScene(scene, ScenePath);
        HudBuilder.AddToSandbox(); // the rebuild wiped the scene; put the HUD back
        IcebergBuilder.Build();    // the finale's iceberg, from the same materials
        AssetDatabase.SaveAssets();
        Debug.Log($"[ShipDeck] Built {PrefabPath} and {ScenePath}");
    }

    public static void BuildBatch() => Build();

    // ---------- Deck ----------

    static GameObject BuildDeck()
    {
        var root = new GameObject("ShipDeck");
        var t = root.transform;
        var hullT = Group(t, "Hull");
        var floorT = Group(t, "Floors");
        var wallT = Group(t, "Walls");
        var roomT = Group(t, "Rooms");
        var stationT = Group(t, "Stations");
        var propT = Group(t, "Props");
        var lightT = Group(t, "Lights");
        var markerT = Group(t, "Markers");

        BuildHullAndSea(hullT);
        BuildFloors(floorT);
        BuildWalls(wallT);
        BuildRooms(roomT);

        BuildBoiler(stationT, propT);
        BuildCorridor(stationT, propT);
        BuildPromenade(propT);
        // The rooms forward of the promenade keep their own layout, just ShipLayout.Extra further toward the bow.
        Forward(stationT, propT, (s, pr) => { BuildWireless(s, pr); BuildBridge(s, pr); BuildBow(pr); });
        BuildDetails(propT);
        ShiftForward(propT.Find("Details"));
        BuildCraft(propT);
        BuildExterior(hullT);
        BuildUpperDecks(Group(t, "UpperDecks"));
        BuildRecordsDeck(t);
        var fxT = Group(t, "Atmosphere");
        BuildAtmosphere(fxT);

        var mood = root.AddComponent<PartMood>();
        mood.cycle = root.AddComponent<DayNightCycle>();
        mood.sun = BuildSun(lightT);
        mood.moon = BuildMoon(lightT);
        mood.lamps = BuildLamps(lightT);
        root.AddComponent<LampShadowBudget>(); // real-time lamp shadows near the camera only
        mood.calmVolume = PostVolume(fxT, "PostFX_Calm", "Calm", 1f);
        mood.offVolume = PostVolume(fxT, "PostFX_Off", "Off", 0f);
        mood.truthVolume = PostVolume(fxT, "PostFX_Truth", "Truth", 0f);
        mood.sky = AssetDatabase.LoadAssetAtPath<Material>(RenderLookSetup.SkyMaterialPath);
        mood.probes = fxT.GetComponentsInChildren<ReflectionProbe>();

        // The crew line up in the stokehold facing the furnace (the first order is the boiler). Seat 1 stands in line
        // with the corridor doorway, so the follow camera behind them looks through it. The opening ends on this shot.
        Marker(markerT, "Spawn_1", new Vector3(-0.7f, 0.05f, 6.2f), 180f);
        Marker(markerT, "Spawn_2", new Vector3(-2.4f, 0.05f, 6.3f), 180f);
        Marker(markerT, "Spawn_3", new Vector3(0.95f, 0.05f, 6.0f), 180f);
        Marker(markerT, "Spawn_4", new Vector3(2.6f, 0.05f, 6.3f), 180f);
        BuildChoreSpots(markerT);
        return root;
    }

    // ---------- Length (ShipLayout): a promenade between the Corridor and the Wireless room ----------

    /// <summary>Bulkheads with a doorway: Boiler|Corridor, Corridor|Promenade, Promenade|Wireless, Wireless|Bridge, and the bridge front.</summary>
    static readonly float[] Bulkheads =
        { 8f, 16f, ShipLayout.InsertAt + 12f, ShipLayout.InsertAt + 24f, ShipLayout.Z(16f), ShipLayout.Z(24f), ShipLayout.Z(32f) };
    static readonly float BridgeFront = ShipLayout.Z(32f);

    /// <summary>Builds rooms laid out in the old coordinates under a group pushed forward, then hands their pieces back to
    /// the usual parents, so names and paths (Station_*, Markers, DropPoint_Bridge) stay exactly as before.</summary>
    static void Forward(Transform stations, Transform props, System.Action<Transform, Transform> build)
    {
        var s = Group(stations, "_Forward");
        var p = Group(props, "_Forward");
        s.localPosition = p.localPosition = new Vector3(0f, 0f, ShipLayout.Extra);
        build(s, p);
        foreach (var (temp, parent) in new[] { (s, stations), (p, props) })
        {
            while (temp.childCount > 0) temp.GetChild(0).SetParent(parent, true);
            Object.DestroyImmediate(temp.gameObject);
        }
    }

    /// <summary>Moves a group's pieces that sit forward of the promenade by ShipLayout.Extra.</summary>
    static void ShiftForward(Transform group)
    {
        if (group == null) return;
        foreach (Transform c in group)
            if (c.localPosition.z >= ShipLayout.InsertAt) c.localPosition += new Vector3(0f, 0f, ShipLayout.Extra);
    }

    // The promenade is three rooms, bow-ward from the corridor: a passenger saloon, the galley and mess, and the crew's
    // quarters. Bulkheads with a doorway part them (Bulkheads); furniture keeps to the walls (|x| >= 2.6) so the
    // middle 4 m stays clear for players and the bots' NavMesh.
    static readonly float SaloonEnd = ShipLayout.InsertAt + 12f, GalleyEnd = ShipLayout.InsertAt + 24f;
    /// <summary>The galley's cooking line along the port wall: the first piece's centre past SaloonEnd, and the spacing.</summary>
    const float GalleyLine0 = 1.6f, GalleyLineStep = 2.25f;

    /// <summary>The saloon, galley and quarters. Floors, walls, trim, lamps and portholes come from the length-aware loops.</summary>
    static void BuildPromenade(Transform props)
    {
        float z0 = ShipLayout.InsertAt, z1 = ShipLayout.Z(ShipLayout.InsertAt);
        const float port = -1f, stbd = 1f;
        float Face(float side) => side < 0f ? 90f : -90f; // furniture against a side wall faces into the room

        // Saloon: a couch corner to port, two small dining tables to starboard, pictures and a long rug.
        var s = Group(props, "Saloon");
        Kit(s, "Furniture", "rug_rectangle_stripes_B", new Vector3(0f, 0.06f, z0 + 6f), 90f, null, false, Runner("Ship_RunnerRed", new Color(0.44f, 0.13f, 0.1f)));
        Kit(s, "Furniture", "couch_pillows", new Vector3(4.75f * port, 0f, z0 + 3.4f), Face(port));
        // Turned to lie along the sofa and a size smaller: square on at 2.4 m wide, it sat 70 cm inside the sofa's seat
        // (mentor: "the sofa has gone inside the table"). Its edge now clears the sofa's front (x -3.9) by 25 cm.
        Kit(s, "Furniture", "table_low", new Vector3(3.15f * port, 0f, z0 + 3.4f), 90f, Vector3.one * 0.75f);
        Kit(s, "Furniture", "armchair_pillows", new Vector3(4.6f * port, 0f, z0 + 7.2f), Face(port));
        Kit(s, "Furniture", "armchair", new Vector3(4.6f * port, 0f, z0 + 9.2f), Face(port));
        Kit(s, "Furniture", "table_small", new Vector3(3.2f * port, 0f, z0 + 8.2f), 0f); // clear of the armchairs' fronts
        Kit(s, "Furniture", "lamp_standing", new Vector3(5.0f * port, 0f, z0 + 1.0f), 0f);
        foreach (float z in new[] { z0 + 3.2f, z0 + 8.2f })
        {
            Kit(s, "Restaurant", "table_round_A", new Vector3(3.9f * stbd, 0f, z), 0f);
            // The round table is 3 m across: at 1.05 m the chairs stood inside it, their backs through the top. At
            // 1.75 m only the front of the seat tucks under the edge.
            Kit(s, "Restaurant", "chair_A", new Vector3(3.9f * stbd, 0f, z - 1.75f), 0f);
            Kit(s, "Restaurant", "chair_A", new Vector3(3.9f * stbd, 0f, z + 1.75f), 180f);
        }
        Kit(s, "Furniture", "pictureframe_large_B", new Vector3(5.42f * stbd, 1.45f, z0 + 5.7f), -90f, null, false);
        Kit(s, "Furniture", "pictureframe_medium", new Vector3(5.42f * port, 1.5f, z0 + 5.4f), 90f, null, false);
        Kit(s, "Furniture", "shelf_B_large_decorated", new Vector3(4.8f * stbd, 0f, SaloonEnd - 0.9f), 180f);

        // Galley and mess: the cooking line along the port wall, a long mess table and stores to starboard.
        var g = Group(props, "Galley");
        string[] line = { "kitchencounter_straight_A_backsplash", "stove_multi_decorated", "kitchencounter_straight_A_decorated", "kitchencounter_sink_backsplash" };
        // 2.25 m apart (the stove is 2.2 m wide, the counters 2 m): at 2 m the stove sat inside both its neighbours.
        // The fridge closes the line 10 cm short of the bulkhead.
        for (int i = 0; i < line.Length; i++)
            Kit(g, "Restaurant", line[i], new Vector3(4.95f * port, 0f, SaloonEnd + GalleyLine0 + i * GalleyLineStep), Face(port));
        Kit(g, "Restaurant", "fridge_A_decorated", new Vector3(4.95f * port, 0f, SaloonEnd + 10.4f), Face(port));
        Kit(g, "Restaurant", "kitchentable_A_large_decorated", new Vector3(4.0f * stbd, 0f, SaloonEnd + 5f), 90f);
        for (int i = 0; i < 3; i++)
            Kit(g, "Restaurant", "chair_stool", new Vector3(2.85f * stbd, 0f, SaloonEnd + 3.8f + i * 1.2f), 0f);
        Kit(g, "Dungeon", "barrel_large", new Vector3(4.9f * stbd, 0f, SaloonEnd + 9.0f), 0f);
        // Produce crates at a believable size (the model is 2 m square) and side by side, clear of the barrel and the
        // bulkhead: they used to sit almost a metre inside each other.
        Kit(g, "Restaurant", "crate_potatoes", new Vector3(4.9f * stbd, 0f, SaloonEnd + 10.75f), 15f, Vector3.one * 0.6f);
        Kit(g, "Restaurant", "crate_carrots", new Vector3(3.4f * stbd, 0f, SaloonEnd + 10.75f), -10f, Vector3.one * 0.6f);

        // Crew quarters: bunks along both walls, a sea chest against the wall beside each, lockers and a rug down the middle.
        var q = Group(props, "Quarters");
        Kit(q, "Furniture", "rug_rectangle_A", new Vector3(0f, 0.06f, GalleyEnd + 8f), 90f, null, false);
        for (int i = 0; i < 3; i++)
        {
            float z = GalleyEnd + 2.4f + i * 4.6f;
            Kit(q, "Furniture", i % 2 == 0 ? "bed_single_A" : "bed_single_B", new Vector3(4.4f * port, 0f, z), Face(port));
            if (i < 2) Kit(q, "Dungeon", "chest", new Vector3(4.85f * port, 0f, z + 2.3f), Face(port));
        }
        for (int i = 0; i < 2; i++)
        {
            float z = GalleyEnd + 3.6f + i * 4.6f;
            Kit(q, "Furniture", "bed_single_B", new Vector3(4.4f * stbd, 0f, z), Face(stbd));
            Kit(q, "Furniture", "cabinet_small_decorated", new Vector3(4.95f * stbd, 0f, z + 2.1f), Face(stbd));
        }
        Kit(q, "Furniture", "cabinet_medium_decorated", new Vector3(4.95f * stbd, 0f, z1 - 2.8f), Face(stbd));
        Kit(q, "Dungeon", "barrel_small_stack", new Vector3(4.6f * port, 0f, z1 - 1.4f), 0f);
        Lifebuoy(q, new Vector3(5.46f * stbd, 1.5f, z1 - 1.2f), -90f);

        Speaker(props, "Speaker_Promenade", new Vector3(5.4f, 2.5f, z0 + 1.5f), -90f);
    }

    /// <summary>
    /// 200 x 200 vertices over 900 m, spaced about 1.6 m round the ship and about 10 m at the edge, so the swell is
    /// smooth where the camera looks and the far sea costs little. Saved as an asset so the prefab can keep it.
    /// </summary>
    static Mesh SeaMesh()
    {
        const int n = 200;
        const float half = 450f, uvPerMetre = 1f / 600f;
        float Coord(int i) { float t = i / (float)(n - 1) * 2f - 1f; return half * (0.35f * t + 0.65f * t * t * t); }
        var verts = new Vector3[n * n];
        var uvs = new Vector2[n * n];
        for (int z = 0; z < n; z++)
        for (int x = 0; x < n; x++)
        {
            var v = new Vector3(Coord(x), 0f, Coord(z));
            verts[z * n + x] = v;
            uvs[z * n + x] = new Vector2(v.x * uvPerMetre + 0.5f, v.z * uvPerMetre + 0.5f);
        }
        var tris = new int[(n - 1) * (n - 1) * 6];
        int k = 0;
        for (int z = 0; z < n - 1; z++)
        for (int x = 0; x < n - 1; x++)
        {
            int i = z * n + x;
            tris[k++] = i; tris[k++] = i + n; tris[k++] = i + 1;
            tris[k++] = i + 1; tris[k++] = i + n; tris[k++] = i + n + 1;
        }
        var mesh = new Mesh { name = "Sea" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        // Big bounds: the shader lifts the vertices, and the sea must never be culled while it fills the view.
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(half * 2f, 6f, half * 2f));
        MovementPrototypeBuilder.EnsureFolder(GeneratedMeshFolder);
        AssetDatabase.DeleteAsset($"{GeneratedMeshFolder}/Sea.asset");
        AssetDatabase.CreateAsset(mesh, $"{GeneratedMeshFolder}/Sea.asset");
        return mesh;
    }

    /// <summary>
    /// Where idle bots do the ship's other work (BotChores): each marker stands in front of a piece of furniture,
    /// facing it, clear of the walkway's middle and of the stations players use.
    /// </summary>
    static void BuildChoreSpots(Transform markers)
    {
        var spots = new (string name, Vector3 pos, float yaw)[]
        {
            ("Chore_Boiler_Coal", new Vector3(2.6f, 0.05f, 5.1f), 90f),
            ("Chore_Corridor_Buckets", new Vector3(4.5f, 0.05f, 14.8f), 90f),
            ("Chore_Saloon_Table", new Vector3(2.85f, 0.05f, ShipLayout.InsertAt + 3.2f), 90f),
            ("Chore_Saloon_Shelf", new Vector3(4.3f, 0.05f, SaloonEnd - 2.0f), 0f),
            ("Chore_Galley_Stove", new Vector3(-3.7f, 0.05f, SaloonEnd + GalleyLine0 + GalleyLineStep), -90f),
            ("Chore_Galley_Sink", new Vector3(-3.7f, 0.05f, SaloonEnd + GalleyLine0 + 3f * GalleyLineStep), -90f),
            ("Chore_Galley_Stores", new Vector3(3.8f, 0.05f, SaloonEnd + 9.6f), 90f),
            ("Chore_Quarters_Bunk", new Vector3(-3.0f, 0.05f, GalleyEnd + 4.7f), -90f),
            ("Chore_Quarters_Locker", new Vector3(3.9f, 0.05f, GalleyEnd + 5.7f), 90f),
            ("Chore_Bow_Rope", new Vector3(-2.5f, 0.05f, ShipLayout.Z(34.6f)), -90f),
        };
        foreach (var (name, pos, yaw) in spots) Marker(markers, name, pos, yaw);
    }

    static void BuildHullAndSea(Transform p)
    {
        // Ship's side below the deck, and the sea. The camera sees these over the low walls.
        float len = ShipLayout.DeckLength, mid = (len - 1f) * 0.5f;
        // Its top stops 4 cm under the cream band's: both used to end at y 0, and the two faces z-fought (flickered)
        // along the deck edge and under the stokehold grates (mentor: "the floor still has something overlapped").
        Prim(PrimitiveType.Cube, "HullBody", p, new Vector3(0f, -1.32f, mid), Vector3.zero, new Vector3(13.2f, 2.56f, len + 1.5f), hull);
        // Its bow end stops 2 cm short of where the bow's planking starts (z 76): the bow's own band carries on from there.
        Prim(PrimitiveType.Cube, "HullBand", p, new Vector3(0f, -0.15f, HullBandZ.centre), Vector3.zero, new Vector3(13.4f, 0.3f, HullBandZ.length), cream, false);
        // The sea: a grid fine near the ship (the Port/Sea shader moves its vertices into swells) and coarse toward the
        // horizon, the same 600 m-per-uv as the old plane so SeaScroll's ripples keep their size.
        var seaGo = new GameObject("Sea", typeof(MeshFilter), typeof(MeshRenderer));
        seaGo.transform.SetParent(p, false);
        seaGo.transform.localPosition = new Vector3(0f, -2.2f, len * 0.5f);
        seaGo.GetComponent<MeshFilter>().sharedMesh = SeaMesh();
        var seaRenderer = seaGo.GetComponent<MeshRenderer>();
        seaRenderer.sharedMaterial = sea;
        seaRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        seaGo.AddComponent<SeaScroll>();

        // One flat collider for the whole walkable deck, so the NavMesh and players don't snag on tile seams.
        var floor = new GameObject("DeckCollider");
        floor.transform.SetParent(p, false);
        var bc = floor.AddComponent<BoxCollider>();
        bc.center = new Vector3(0f, -0.25f, ShipLayout.DeckLength * 0.5f);
        bc.size = new Vector3(12f, 0.6f, ShipLayout.DeckLength);
        floor.isStatic = true;
    }

    static void BuildFloors(Transform p)
    {
        for (float z = 2f; z < ShipLayout.DeckLength; z += 4f)
        for (int xi = -1; xi <= 1; xi++)
        {
            float x = xi * 4f;
            // Pick the floor by where this tile was on the 36 m deck; the promenade is planked like the wireless room.
            bool promenade = z >= ShipLayout.InsertAt && z < ShipLayout.Z(ShipLayout.InsertAt);
            float oz = promenade ? ShipLayout.InsertAt : z >= ShipLayout.InsertAt ? z - ShipLayout.Extra : z;
            string piece; Material mat = null;
            if (promenade && z >= SaloonEnd && z < GalleyEnd) { piece = "floor_tile_large"; mat = StylizedLook.Get("KK_StoneFloor"); } // galley tiles
            else if (promenade && z >= GalleyEnd) { piece = "floor_wood_large_dark"; mat = StylizedLook.Get("KK_WoodFloor"); }     // quarters
            else if (oz < 4f && x != 0f) piece = "floor_tile_big_grate";             // stokehold grating either side of the boiler
            else if (oz < 8f) { piece = "floor_tile_large"; mat = darkFloor; }  // boiler: sooty stone
            else if (oz < 16f) { piece = "floor_tile_large"; mat = StylizedLook.Get("KK_StoneFloor"); }   // corridor
            else if (oz < 32f) { piece = "floor_wood_large"; mat = StylizedLook.Get("KK_WoodFloor"); }    // promenade, wireless, bridge
            else { piece = "floor_wood_large_dark"; mat = StylizedLook.Get("KK_WoodFloor"); }            // bow deck
            Kit(p, "Dungeon", piece, new Vector3(x, 0f, z), 0f, null, false, mat);
            // The grate's pit goes 1 m down, but the hull's top (y 0) and the stern deck (y 0.03) cut across it, so
            // the holes showed cream band and planking right under the bars. A dark bed 1 cm under the bars hides them.
            if (piece == "floor_tile_big_grate")
            {
                var pit = Prim(PrimitiveType.Cube, "GratePit", p, new Vector3(x, -0.08f, z), Vector3.zero, new Vector3(3.9f, 0.24f, 3.9f), coal, false);
                pit.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }
    }

    static void BuildWalls(Transform p)
    {
        var s = new Vector3(1f, WallScaleY, 1f);
        // Ship's sides: every other module has a window (porthole).
        for (int i = 0; 2f + i * 4f < BridgeFront; i++)
        {
            float z = 2f + i * 4f;
            string piece = i % 2 == 1 ? "wall_window_open" : "wall";
            Kit(p, "Dungeon", piece, new Vector3(-6f, 0f, z), 90f, s, true, navyWall);
            Kit(p, "Dungeon", piece, new Vector3(6f, 0f, z), 90f, s, true, navyWall);
        }
        // Stern.
        for (int xi = -1; xi <= 1; xi++) Kit(p, "Dungeon", "wall", new Vector3(xi * 4f, 0f, 0f), 0f, s, true, navyWall);
        // Bulkheads between rooms with a 4 m doorway in the middle; the bridge's front has windows.
        foreach (float z in Bulkheads)
        {
            string piece = z == BridgeFront ? "wall_window_open" : "wall";
            Kit(p, "Dungeon", piece, new Vector3(-4f, 0f, z), 0f, s, true, navyWall);
            Kit(p, "Dungeon", piece, new Vector3(4f, 0f, z), 0f, s, true, navyWall);
        }
        // Lifeboat store: closed room to port of the corridor.
        Kit(p, "Dungeon", "wall", new Vector3(-2f, 0f, 10f), 90f, s, true, navyWall);
        Kit(p, "Dungeon", "wall", new Vector3(-2f, 0f, 14f), 90f, s, true, navyWall);
    }

    static void BuildRooms(Transform p)
    {
        Room(p, "Boiler", new Vector3(0f, 1.5f, 4f), new Vector3(12f, 3f, 8f));
        Room(p, "Corridor", new Vector3(0f, 1.5f, 12f), new Vector3(12f, 3f, 8f));
        Room(p, "Saloon", new Vector3(0f, 1.5f, ShipLayout.InsertAt + 6f), new Vector3(12f, 3f, 12f));
        Room(p, "Galley", new Vector3(0f, 1.5f, ShipLayout.InsertAt + 18f), new Vector3(12f, 3f, 12f));
        Room(p, "Quarters", new Vector3(0f, 1.5f, ShipLayout.InsertAt + 32f), new Vector3(12f, 3f, 16f));
        Room(p, "Wireless", ShipLayout.P(new Vector3(0f, 1.5f, 20f)), new Vector3(12f, 3f, 8f));
        Room(p, "Bridge", ShipLayout.P(new Vector3(0f, 1.5f, 28f)), new Vector3(12f, 3f, 8f));
        Room(p, "Bow", ShipLayout.P(new Vector3(0f, 1.5f, 34f)), new Vector3(12f, 3f, 4f));
    }

    // ---------- Rooms and stations ----------

    static void BuildBoiler(Transform stations, Transform props)
    {
        var st = Station(stations, "Station_Boiler", new Vector3(0f, 0f, 3.2f));
        var s = st.transform;
        Prim(PrimitiveType.Cylinder, "BoilerBody", s, new Vector3(0f, 1.4f, -0.9f), Vector3.zero, new Vector3(3f, 1.4f, 3f), steel);
        Prim(PrimitiveType.Cylinder, "BoilerBand", s, new Vector3(0f, 2.1f, -0.9f), Vector3.zero, new Vector3(3.1f, 0.08f, 3.1f), brass, false);
        Prim(PrimitiveType.Cylinder, "Flue", s, new Vector3(0f, 3.6f, -1.2f), Vector3.zero, new Vector3(0.8f, 1.2f, 0.8f), coal);
        BuildFurnace(s);
        // Coal chute: two people shovel from the pile into the chute.
        Prim(PrimitiveType.Cube, "CoalChute", s, new Vector3(2.4f, 0.95f, 0.1f), new Vector3(-28f, 0f, 0f), new Vector3(1.1f, 0.12f, 2.2f), steel);
        for (int i = 0; i < 4; i++)
            Prim(PrimitiveType.Sphere, "Coal_" + i, s, new Vector3(3.3f + (i % 2) * 0.7f, 0.15f, 1.6f + (i / 2) * 0.6f), Vector3.zero, new Vector3(1.1f, 0.45f, 1.0f), coal);
        // The heap the stokers shovel from, on the plates in front of the furnace: the work loop's blade dips about
        // 0.45 m in front of the feet and 0.4 m up (WorkAnimationsBuilder.Shovel), right here for both work spots.
        // Visual only, so nobody trips on it.
        for (int i = 0; i < 5; i++)
            Prim(PrimitiveType.Sphere, "CoalHeap_" + i, s, new Vector3(-1.2f + i * 0.6f, 0f, 1.1f + (i % 2) * 0.08f),
                new Vector3(0f, i * 37f, 0f), new Vector3(0.8f - (i % 2) * 0.1f, 0.84f - (i % 3) * 0.08f, 0.62f), coal, false);
        StatusLight(s, new Vector3(0f, 2.55f, 0.55f));
        WorkSpot(s, "WorkSpot_A", new Vector3(-0.8f, 0.05f, 1.6f), 180f);
        WorkSpot(s, "WorkSpot_B", new Vector3(0.8f, 0.05f, 1.6f), 180f);
        var fireLight = PointLight(s, "FireGlow", new Vector3(0f, 0.9f, 1.3f), new Color(1f, 0.45f, 0.15f), 6f, 9f);
        fireLight.shadows = LightShadows.Soft;
        fireLight.gameObject.AddComponent<FireFlicker>();
        Speaker(props, "Speaker_Boiler", new Vector3(-5.4f, 2.5f, 5f), 90f);

        // Clear of the riser pipes in the stern corners (x ±5.15, z 0.75) and of the bulkhead at z 8.
        Kit(props, "Dungeon", "barrel_large", new Vector3(-4.6f, 0f, 1.8f), 0f);
        Kit(props, "Dungeon", "barrel_small_stack", new Vector3(-4.7f, 0f, 3.75f), 30f);
        Kit(props, "Dungeon", "crates_stacked", new Vector3(4.2f, 0f, 2.1f), 0f);
        Kit(props, "Dungeon", "keg", new Vector3(-4.8f, 0f, 6.55f), 90f);
        Kit(props, "Restaurant", "pot_large", new Vector3(4.8f, 0f, 6.9f), 0f);
    }

    /// <summary>The old furnace parts (a flat glowing panel and bars), removed when the real furnace goes in.</summary>
    internal static readonly string[] OldFurnaceParts = { "Firebox", "FireboxFrame", "EmberBed", "GrateRail" };

    static Material Loaded(Material field, string name) => field != null ? field : AssetDatabase.LoadAssetAtPath<Material>($"{MatFolder}/{name}.mat");

    /// <summary>
    /// The boiler's furnace as real geometry (mentor, incubation: the old one was a flat glowing panel on the boiler,
    /// and swinging the camera left or right gave it away). An iron housing built into the front of the boiler with a
    /// recessed firebox mouth: firebrick walls lit from inside, a bed of coal and embers, flame tongues that sway
    /// (FurnaceFlames), a riveted frame, double fire doors swung open flat and an ash-pit door below. Seen from the side,
    /// the mouth's walls hide the fire as a real opening would. Station-local, like the rest of BuildBoiler: the boiler
    /// drum is centred at z -0.9 with a 1.5 m radius, so the housing's back (z -0.2) sits inside it.
    /// Fitted to Rabib's shovel loop (WorkAnimationsBuilder.Shovel): from WorkSpot_A/B (x -0.8 / 0.8, z 1.6, facing
    /// the boiler) the blade's throw ends about 1 m in front of the feet at 0.3-1.2 m up, i.e. at z 0.6, so the mouth's
    /// front stands at z 0.7 and the opening spans x -0.9..0.9, y 0.3..1.2: both stokers' blades go in, not into iron.
    /// The doors and the housing stay clear of his CoalHeap (z 0.79 and up) and the coal chute (x 1.85 and up).
    /// Also used by FurnaceUpgrade to swap the furnace into the saved ShipDeck prefab without rebuilding the deck.
    /// </summary>
    internal static void BuildFurnace(Transform s)
    {
        var ironM = Loaded(steel, "Ship_Steel");
        var blackM = Loaded(coal, "Ship_Coal");
        var brassM = Loaded(brass, "Ship_Brass");
        var fireM = Loaded(fire, "Ship_FireGlow");
        var embers = ShipMat("Ship_EmberBed", new Color(0.5f, 0.1f, 0.03f), null, 0f, 0.2f, new Color(1f, 0.16f, 0.03f) * 1.3f);
        var brick = ShipMat("Ship_Firebrick", new Color(0.42f, 0.13f, 0.06f), null, 0f, 0.1f, new Color(1f, 0.28f, 0.06f) * 0.55f);
        var core = ShipMat("Ship_FlameCore", new Color(1f, 0.8f, 0.35f), null, 0f, 0.2f, new Color(1f, 0.72f, 0.3f) * 3.2f);

        var f = Group(s, "Furnace");
        const float front = 0.7f, back = -0.2f, depth = front - back, zc = (front + back) * 0.5f;
        const float hw = 0.9f, y0 = 0.3f, y1 = 1.2f, top = 1.7f, jamb = 0.3f, fireBack = 0.2f;
        const float ym = (y0 + y1) * 0.5f, outer = hw + jamb;

        // Iron housing round the mouth (it has colliders, like the boiler drum, so nobody walks into it).
        foreach (float side in new[] { -1f, 1f })
            Prim(PrimitiveType.Cube, side < 0f ? "Jamb_L" : "Jamb_R", f, new Vector3(side * (hw + jamb * 0.5f), top * 0.5f, zc), Vector3.zero, new Vector3(jamb, top, depth), ironM);
        Prim(PrimitiveType.Cube, "Lintel", f, new Vector3(0f, (y1 + top) * 0.5f, zc), Vector3.zero, new Vector3(hw * 2f, top - y1, depth), ironM);
        Prim(PrimitiveType.Cube, "Sill", f, new Vector3(0f, y0 * 0.5f, zc), Vector3.zero, new Vector3(hw * 2f, y0, depth), ironM);
        // A brass band capping the housing (no rounded crown: it buried the boiler's two pressure gauges at y 1.8-2.2).
        Prim(PrimitiveType.Cube, "HousingCap", f, new Vector3(0f, top + 0.02f, zc), Vector3.zero, new Vector3(outer * 2f + 0.04f, 0.05f, depth + 0.02f), brassM, false);

        // Firebrick lining inside the mouth: walls, roof, floor and back, all glowing faintly from the heat.
        float lz = (front - 0.01f + fireBack) * 0.5f, ll = front - 0.01f - fireBack;
        foreach (float side in new[] { -1f, 1f })
            Lining(f, "Lining_Side", new Vector3(side * (hw - 0.02f), ym, lz), new Vector3(0.04f, y1 - y0, ll), brick);
        Lining(f, "Lining_Roof", new Vector3(0f, y1 - 0.02f, lz), new Vector3(hw * 2f, 0.04f, ll), brick);
        Lining(f, "Lining_Floor", new Vector3(0f, y0 + 0.02f, lz), new Vector3(hw * 2f - 0.08f, 0.04f, ll), brick);
        Lining(f, "Lining_Back", new Vector3(0f, ym, fireBack - 0.02f), new Vector3(hw * 2f, y1 - y0, 0.06f), brick);

        // The coal bed: glowing embers with a few black lumps on top, heaped higher at the back.
        var bed = Group(f, "CoalBed");
        var rng = new System.Random(7);
        float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
        float bedNear = front - 0.08f, bedFar = fireBack + 0.06f;
        for (int i = 0; i < 20; i++)
        {
            float z = R(bedFar, bedNear), heap = Mathf.InverseLerp(bedNear, bedFar, z) * 0.06f;
            bool lump = i % 3 == 2;
            var piece = Prim(PrimitiveType.Sphere, lump ? "Coal" : "Ember", bed, new Vector3(R(-hw + 0.12f, hw - 0.12f), y0 + 0.07f + heap, z),
                new Vector3(R(0f, 40f), R(0f, 360f), R(0f, 40f)), lump ? new Vector3(0.15f, 0.09f, 0.13f) : new Vector3(R(0.16f, 0.24f), 0.1f, R(0.14f, 0.2f)),
                lump ? blackM : embers, false);
            piece.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        // Flame tongues over the bed: orange outer flames, yellow cores. FurnaceFlames makes them lick and sway.
        var flames = Group(f, "Flames");
        flames.localPosition = new Vector3(0f, y0 + 0.08f, (bedNear + bedFar) * 0.5f);
        float[] fx = { -0.66f, -0.44f, -0.22f, 0f, 0.22f, 0.44f, 0.66f };
        for (int i = 0; i < fx.Length; i++)
        {
            float h = 0.34f + (i % 2) * 0.1f;
            Flame(flames, "Flame_" + i, new Vector3(fx[i], h * 0.5f, R(-0.12f, 0.14f)), new Vector3(0.16f, h, 0.16f), fireM);
            if (i % 2 == 0) Flame(flames, "FlameCore_" + i, new Vector3(fx[i] + 0.02f, h * 0.32f, R(-0.08f, 0.1f)), new Vector3(0.08f, h * 0.55f, 0.08f), core);
        }
        flames.gameObject.AddComponent<FurnaceFlames>();

        // A small light inside the firebox, so the lining and the coal are lit from within as the camera moves.
        var inner = PointLight(f, "FireCore", new Vector3(0f, ym, (front + fireBack) * 0.5f), new Color(1f, 0.5f, 0.18f), 2.8f, 2.2f);
        inner.shadows = LightShadows.None;
        inner.gameObject.AddComponent<FireFlicker>().amount = 0.45f;

        // Black iron frame round the mouth, standing proud of the housing, with brass rivets.
        float fz = front + 0.02f;
        Prim(PrimitiveType.Cube, "Frame_Top", f, new Vector3(0f, y1 + 0.04f, fz), Vector3.zero, new Vector3(hw * 2f + 0.16f, 0.08f, 0.06f), blackM, false);
        Prim(PrimitiveType.Cube, "Frame_Bottom", f, new Vector3(0f, y0 - 0.04f, fz), Vector3.zero, new Vector3(hw * 2f + 0.16f, 0.08f, 0.06f), blackM, false);
        foreach (float side in new[] { -1f, 1f })
            Prim(PrimitiveType.Cube, "Frame_Side", f, new Vector3(side * (hw + 0.04f), ym, fz), Vector3.zero, new Vector3(0.08f, y1 - y0 + 0.16f, 0.06f), blackM, false);
        for (float x = -hw; x <= hw + 0.01f; x += hw / 4f)
            foreach (float y in new[] { y1 + 0.04f, y0 - 0.04f })
                Prim(PrimitiveType.Sphere, "Rivet", f, new Vector3(x, y, fz + 0.03f), Vector3.zero, Vector3.one * 0.04f, brassM, false);
        foreach (float side in new[] { -1f, 1f })
            for (float y = y0 + 0.1f; y < y1 - 0.05f; y += 0.2f)
                Prim(PrimitiveType.Sphere, "Rivet", f, new Vector3(side * (hw + 0.04f), y, fz + 0.03f), Vector3.zero, Vector3.one * 0.04f, brassM, false);

        // Double fire doors, one hung on each side and swung round nearly flat against the housing, so the mouth is
        // wide open for both shovels. Outer faces banded, with a handle at the meeting edge.
        float dw = hw - 0.02f, dh = y1 - y0 - 0.06f;
        foreach (float side in new[] { -1f, 1f })
        {
            var hinge = Group(f, side < 0f ? "FireDoor_L" : "FireDoor_R");
            hinge.localPosition = new Vector3(side * (hw + 0.06f), ym, fz + 0.02f);
            hinge.localRotation = Quaternion.Euler(0f, side * 170f, 0f);
            float cx = -side * dw * 0.5f; // closed, each door reaches in toward the middle
            Prim(PrimitiveType.Cube, "Door", hinge, new Vector3(cx, 0f, 0.025f), Vector3.zero, new Vector3(dw, dh, 0.05f), blackM, false);
            foreach (float y in new[] { -dh * 0.3f, dh * 0.3f })
            {
                Prim(PrimitiveType.Cube, "DoorBand", hinge, new Vector3(cx, y, 0.06f), Vector3.zero, new Vector3(dw, 0.07f, 0.025f), ironM, false);
                Prim(PrimitiveType.Cylinder, "HingeKnuckle", hinge, new Vector3(0f, y, 0.025f), Vector3.zero, new Vector3(0.06f, 0.07f, 0.06f), brassM, false);
            }
            Prim(PrimitiveType.Cube, "DoorHandle", hinge, new Vector3(-side * (dw - 0.1f), 0f, 0.09f), Vector3.zero, new Vector3(0.04f, 0.2f, 0.04f), brassM, false);
        }

        // Ash-pit door in the sill under the mouth.
        Prim(PrimitiveType.Cube, "AshDoor", f, new Vector3(0f, y0 * 0.5f, front + 0.015f), Vector3.zero, new Vector3(0.7f, y0 * 0.6f, 0.03f), blackM, false);
        Prim(PrimitiveType.Cube, "AshDoorHandle", f, new Vector3(0f, y0 * 0.5f, front + 0.045f), Vector3.zero, new Vector3(0.18f, 0.03f, 0.03f), brassM, false);
    }

    static void Lining(Transform p, string name, Vector3 pos, Vector3 size, Material m)
    {
        var go = Prim(PrimitiveType.Cube, name, p, pos, Vector3.zero, size, m, false);
        go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    static void Flame(Transform p, string name, Vector3 pos, Vector3 size, Material m)
    {
        var go = Prim(PrimitiveType.Sphere, name, p, pos, Vector3.zero, size, m, false);
        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        go.isStatic = false; // FurnaceFlames moves them
    }

    static void BuildCorridor(Transform stations, Transform props)
    {
        // Lever bank against the starboard side: two levers 2 m apart, so it takes two crew.
        var st = Station(stations, "Station_Doors", new Vector3(5.0f, 0f, 12f));
        var s = st.transform;
        Prim(PrimitiveType.Cube, "LeverBase", s, new Vector3(0.1f, 0.5f, 0f), Vector3.zero, new Vector3(0.6f, 1.0f, 3.0f), steel);
        Prim(PrimitiveType.Cube, "LeverPlate", s, new Vector3(-0.21f, 0.75f, 0f), Vector3.zero, new Vector3(0.04f, 0.5f, 2.6f), brass, false);
        foreach (float z in new[] { -1f, 1f })
        {
            var lever = Prim(PrimitiveType.Cube, z < 0 ? "Lever_A" : "Lever_B", s, new Vector3(-0.35f, 1.25f, z), new Vector3(0f, 0f, 20f), new Vector3(0.1f, 0.9f, 0.1f), steel, false);
            Prim(PrimitiveType.Sphere, "Knob", lever.transform, new Vector3(0f, 0.55f, 0f), Vector3.zero, new Vector3(1.8f, 0.2f, 1.8f), statusRed, false);
        }
        StatusLight(s, new Vector3(0f, 1.75f, 0f));
        WorkSpot(s, "WorkSpot_A", new Vector3(-1.1f, 0.05f, -1f), 90f);
        WorkSpot(s, "WorkSpot_B", new Vector3(-1.1f, 0.05f, 1f), 90f);

        // Lifeboat store door, facing into the corridor. Rabib's Doors logic opens and locks it.
        var door = Kit(props, "Restaurant", "door_A", new Vector3(-1.45f, 0f, 10.8f), -90f, Vector3.one * 0.8f, false);
        door.name = "LifeboatStore_Door";
        Prim(PrimitiveType.Cube, "LifeboatStore_Sign", props, new Vector3(-1.46f, 2.05f, 10.15f), new Vector3(0f, -90f, 0f), new Vector3(1.4f, 0.3f, 0.05f), cream, false);
        // The lifeboats inside are visible from above, a cheap reminder of what's at stake.
        for (int i = 0; i < 2; i++)
            Prim(PrimitiveType.Capsule, "Lifeboat_" + i, props, new Vector3(-4.8f + i * 1.6f, 0.4f, 12f), new Vector3(90f, 0f, 0f), new Vector3(1.3f, 1.6f, 0.7f), white);

        // Muster bell on a post in the starboard alcove.
        var bell = Group(props, "MusterBell");
        bell.localPosition = new Vector3(3.2f, 0f, 9.4f);
        Prim(PrimitiveType.Cylinder, "Post", bell, new Vector3(0f, 1.1f, 0f), Vector3.zero, new Vector3(0.15f, 1.1f, 0.15f), darkWood);
        Prim(PrimitiveType.Cube, "Arm", bell, new Vector3(0f, 2.15f, 0.3f), Vector3.zero, new Vector3(0.1f, 0.1f, 0.7f), darkWood, false);
        Prim(PrimitiveType.Sphere, "Bell", bell, new Vector3(0f, 1.85f, 0.55f), Vector3.zero, new Vector3(0.45f, 0.5f, 0.45f), brass); // solid: it hangs at head height

        Speaker(props, "Speaker_Corridor", new Vector3(5.4f, 2.5f, 15f), -90f);
        // Half size: at full size (3.5 m square, 3.3 m tall) the stack went into the bulkhead and over the lifeboats.
        Kit(props, "Dungeon", "box_stacked", new Vector3(-4.6f, 0f, 9.4f), 0f, Vector3.one * 0.5f);
        Kit(props, "Dungeon", "trunk_large_A", new Vector3(-4.6f, 0f, 14.6f), 90f);
    }

    static void BuildWireless(Transform stations, Transform props)
    {
        var st = Station(stations, "Station_Wireless", new Vector3(-4.6f, 0f, 20f));
        var s = st.transform;
        Prim(PrimitiveType.Cube, "Desk", s, new Vector3(0f, 0.45f, 0f), Vector3.zero, new Vector3(1.2f, 0.9f, 2.6f), darkWood);
        Prim(PrimitiveType.Cube, "WirelessSet", s, new Vector3(-0.2f, 1.2f, 0.4f), Vector3.zero, new Vector3(0.6f, 0.6f, 1.1f), coal);
        Prim(PrimitiveType.Cylinder, "Dial_A", s, new Vector3(0.11f, 1.3f, 0.15f), new Vector3(0f, 0f, 90f), new Vector3(0.22f, 0.02f, 0.22f), brass, false);
        Prim(PrimitiveType.Cylinder, "Dial_B", s, new Vector3(0.11f, 1.3f, 0.65f), new Vector3(0f, 0f, 90f), new Vector3(0.22f, 0.02f, 0.22f), brass, false);
        Prim(PrimitiveType.Cube, "MorseKey", s, new Vector3(0.25f, 0.95f, -0.3f), Vector3.zero, new Vector3(0.2f, 0.06f, 0.3f), brass, false);
        Prim(PrimitiveType.Cube, "MessageTray", s, new Vector3(0.2f, 0.95f, -0.95f), Vector3.zero, new Vector3(0.45f, 0.05f, 0.35f), cream, false);
        Marker(s, "PickUp_IceWarning", new Vector3(0.2f, 1.0f, -0.95f), 0f);
        StatusLight(s, new Vector3(-0.2f, 1.75f, 0.4f));
        WorkSpot(s, "WorkSpot_A", new Vector3(1.1f, 0.05f, 0f), -90f);
        // Pulled out at the desk's far end: on the work spot itself the player stood inside it (playtest).
        Kit(s, "Furniture", "chair_A", new Vector3(1.0f, 0f, 1.75f), -60f, null, false);
        PointLight(s, "DeskLamp", new Vector3(0.3f, 1.6f, -0.4f), new Color(1f, 0.75f, 0.45f), 1.4f, 3f);

        Speaker(props, "Speaker_Wireless", new Vector3(5.4f, 2.5f, 21f), -90f);
        Kit(props, "Furniture", "shelf_B_large_decorated", new Vector3(-4f, 0f, 22.9f), 180f);
        Kit(props, "Furniture", "cabinet_medium_decorated", new Vector3(4.9f, 0f, 19f), -90f);
        Kit(props, "Furniture", "rug_rectangle_stripes_A", new Vector3(1f, 0.06f, 20f), 90f, null, false, Runner("Ship_RunnerGreen", new Color(0.2f, 0.3f, 0.25f)));
    }

    static void BuildBridge(Transform stations, Transform props)
    {
        var st = Station(stations, "Station_Wheel", new Vector3(0f, 0f, 29f));
        var s = st.transform;
        Prim(PrimitiveType.Cylinder, "Pedestal", s, new Vector3(0f, 0.6f, 0f), Vector3.zero, new Vector3(0.45f, 0.6f, 0.45f), darkWood);
        var wheel = Group(s, "Wheel");
        wheel.localPosition = new Vector3(0f, 1.35f, -0.3f);
        // The rim and spokes are visual only, so one box round the whole wheel keeps players from walking into it.
        var wheelBody = wheel.gameObject.AddComponent<BoxCollider>();
        wheelBody.size = new Vector3(1.4f, 1.4f, 0.3f);
        Prim(PrimitiveType.Cylinder, "Rim", wheel, Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(1.3f, 0.03f, 1.3f), darkWood, false);
        Prim(PrimitiveType.Cylinder, "Hub", wheel, new Vector3(0f, 0f, -0.05f), new Vector3(90f, 0f, 0f), new Vector3(0.3f, 0.08f, 0.3f), brass, false);
        for (int i = 0; i < 4; i++)
            Prim(PrimitiveType.Cube, "Spoke_" + i, wheel, new Vector3(0f, 0f, -0.06f), new Vector3(0f, 0f, i * 45f), new Vector3(0.07f, 1.8f, 0.07f), brass, false);
        StatusLight(s, new Vector3(0f, 2.35f, 0.1f));
        WorkSpot(s, "WorkSpot_A", new Vector3(-0.7f, 0.05f, -1.1f), 0f);
        WorkSpot(s, "WorkSpot_B", new Vector3(0.7f, 0.05f, -1.1f), 0f);

        // Engine telegraph ("full ahead") and the binnacle with the compass that will start to lie.
        var tele = Group(props, "Telegraph");
        tele.localPosition = new Vector3(2.2f, 0f, 29.6f);
        Prim(PrimitiveType.Cylinder, "Post", tele, new Vector3(0f, 0.55f, 0f), Vector3.zero, new Vector3(0.25f, 0.55f, 0.25f), brass);
        Prim(PrimitiveType.Cylinder, "Face", tele, new Vector3(0f, 1.3f, -0.05f), new Vector3(90f, 0f, 0f), new Vector3(0.6f, 0.08f, 0.6f), cream);
        var bin = Group(props, "Binnacle");
        bin.localPosition = new Vector3(-2.2f, 0f, 29.6f);
        Prim(PrimitiveType.Cylinder, "Post", bin, new Vector3(0f, 0.5f, 0f), Vector3.zero, new Vector3(0.35f, 0.5f, 0.35f), darkWood);
        Prim(PrimitiveType.Sphere, "Compass", bin, new Vector3(0f, 1.15f, 0f), Vector3.zero, new Vector3(0.45f, 0.35f, 0.45f), brass);

        // Chart table: where ice warnings are delivered.
        var chart = Kit(props, "Dungeon", "table_medium", new Vector3(-4.2f, 0f, 26f), 90f);
        chart.name = "ChartTable";
        Marker(props, "DropPoint_Bridge", new Vector3(-4.2f, 1.0f, 26f), 0f);
        Kit(props, "Furniture", "lamp_table", new Vector3(-4.4f, 0.98f, 26.8f), 0f, Vector3.one * 0.6f, false);
        Speaker(props, "Speaker_Bridge", new Vector3(5.4f, 2.5f, 27f), -90f);
        Kit(props, "Furniture", "cabinet_medium", new Vector3(4.9f, 0f, 25.5f), -90f);
    }

    static void BuildBow(Transform props)
    {
        // Railings round the open bow deck.
        for (int xi = -1; xi <= 1; xi++) Kit(props, "Dungeon", "barrier", new Vector3(xi * 4f, 0f, 35.8f), 0f, null, true, darkWood);
        Kit(props, "Dungeon", "barrier", new Vector3(-5.8f, 0f, 34f), 90f, null, true, darkWood);
        Kit(props, "Dungeon", "barrier", new Vector3(5.8f, 0f, 34f), 90f, null, true, darkWood);
        Kit(props, "Dungeon", "barrel_small_stack", new Vector3(-4.6f, 0f, 33.2f), 0f); // clear of the bow railing
    }

    /// <summary>Night light. PartMood fades it in as the sun sets and makes it the shadow-casting light at night.</summary>
    static Light BuildMoon(Transform p)
    {
        var go = new GameObject("Moon");
        go.transform.SetParent(p, false);
        go.transform.rotation = Quaternion.Euler(48f, 215f, 0f);
        var l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.shadows = LightShadows.Soft;
        l.shadowStrength = 0.7f;
        l.color = new Color(0.72f, 0.8f, 1f);
        l.intensity = 0f;
        l.enabled = false;
        return l;
    }

    /// <summary>The sun. DayNightCycle moves it across the sky; PartMood dims and tints it per story part.</summary>
    static Light BuildSun(Transform p)
    {
        var go = new GameObject("Sun");
        go.transform.SetParent(p, false);
        go.transform.rotation = Quaternion.Euler(52f, 35f, 0f);
        var l = go.AddComponent<Light>();
        l.type = LightType.Directional;
        l.shadows = LightShadows.Soft;
        l.shadowStrength = 0.85f;
        l.color = new Color(1f, 0.96f, 0.88f);
        l.intensity = 1.7f;
        return l;
    }

    static Light[] BuildLamps(Transform p)
    {
        var lamps = new List<Light>();
        // Wall sconces, so no bulbs hang in the middle of the camera's view. side = which way the wall faces.
        float prom = ShipLayout.InsertAt;
        var spots = new (string name, Vector3 pos, float side)[]
        {
            ("Lamp_Boiler", new Vector3(-5.25f, 2.3f, 5.5f), 1f),
            ("Lamp_Corridor", new Vector3(-1.25f, 2.3f, 13.5f), 1f),
            // Two lamps in each of the new rooms, on opposite walls: saloon, galley, quarters.
            ("Lamp_Saloon_A", new Vector3(-5.25f, 2.3f, prom + 8f), 1f),
            ("Lamp_Saloon_B", new Vector3(5.25f, 2.3f, prom + 3f), -1f),
            ("Lamp_Galley_A", new Vector3(5.25f, 2.3f, prom + 20f), -1f),
            ("Lamp_Galley_B", new Vector3(-5.25f, 2.3f, prom + 15f), 1f),
            ("Lamp_Quarters_A", new Vector3(-5.25f, 2.3f, prom + 32f), 1f),
            ("Lamp_Quarters_B", new Vector3(5.25f, 2.3f, prom + 37f), -1f),
            ("Lamp_Wireless", ShipLayout.P(new Vector3(5.25f, 2.3f, 18.5f)), -1f),
            ("Lamp_Bridge", ShipLayout.P(new Vector3(-5.25f, 2.3f, 28.5f)), 1f),
        };
        foreach (var (name, pos, side) in spots)
        {
            var l = PointLight(p, name, pos, new Color(1f, 0.76f, 0.48f), 2.2f, 11f);
            // Every lamp can cast soft real-time shadows; LampShadowBudget keeps only the ones near the camera doing so.
            l.shadows = LightShadows.Soft;
            l.shadowStrength = 0.85f;
            l.shadowNearPlane = 0.3f;
            Prim(PrimitiveType.Cube, "Bracket", l.transform, new Vector3(-0.12f * side, 0f, 0f), Vector3.zero, new Vector3(0.25f, 0.08f, 0.08f), brass, false);
            Prim(PrimitiveType.Sphere, "Bulb", l.transform, Vector3.zero, Vector3.zero, Vector3.one * 0.22f, lampGlass, false);
            lamps.Add(l);
        }
        return lamps.ToArray();
    }

    // ---------- Detail pass: the small things that make it read as a working ship ----------

    static void BuildDetails(Transform p)
    {
        var d = Group(p, "Details");

        // Stokehold pipework along the stern bulkhead, a valve, gauges on the boiler, shovels by the coal.
        Pipe(d, "SternPipe_Main", new Vector3(0f, 2.35f, 0.75f), new Vector3(0f, 0f, 90f), 10.4f, 0.22f, steel);
        Pipe(d, "SternPipe_Brass", new Vector3(0f, 1.95f, 0.72f), new Vector3(0f, 0f, 90f), 10.4f, 0.12f, brass);
        foreach (float x in new[] { -5.15f, 5.15f })
        {
            Pipe(d, "RiserPipe", new Vector3(x, 1.17f, 0.75f), Vector3.zero, 2.35f, 0.22f, steel);
            Prim(PrimitiveType.Sphere, "Elbow", d, new Vector3(x, 2.35f, 0.75f), Vector3.zero, Vector3.one * 0.3f, steel, false);
        }
        Pipe(d, "BoilerFeed", new Vector3(0f, 2.55f, 1.15f), new Vector3(90f, 0f, 0f), 0.9f, 0.25f, steel);
        Valve(d, new Vector3(-2.5f, 2.35f, 0.95f));
        Valve(d, new Vector3(3.2f, 2.35f, 0.95f));
        Gauge(d, new Vector3(-0.7f, 2.0f, 3.68f), 0f, 35f);
        Gauge(d, new Vector3(0.7f, 2.0f, 3.68f), 0f, -50f);
        Shovel(d, new Vector3(4.6f, 0f, 5.9f), -14f);
        Shovel(d, new Vector3(4.95f, 0f, 5.5f), -8f);

        // Corridor: fire buckets, a lifebuoy, the notice board, pipes overhead, a runner.
        Prim(PrimitiveType.Cube, "BucketRail", d, new Vector3(5.42f, 1.3f, 14.9f), Vector3.zero, new Vector3(0.06f, 0.06f, 1.3f), brass, false);
        for (int i = 0; i < 3; i++)
            Prim(PrimitiveType.Cylinder, "FireBucket_" + i, d, new Vector3(5.25f, 1.08f, 14.45f + i * 0.45f), Vector3.zero, new Vector3(0.28f, 0.17f, 0.28f), redPaint, false);
        Lifebuoy(d, new Vector3(-1.46f, 1.5f, 14.2f), 90f);
        var board = Group(d, "NoticeBoard");
        board.localPosition = new Vector3(4.0f, 1.6f, 15.47f);
        Prim(PrimitiveType.Cube, "Board", board, Vector3.zero, Vector3.zero, new Vector3(1.2f, 0.8f, 0.05f), darkWood, false);
        Prim(PrimitiveType.Cube, "Notice_A", board, new Vector3(-0.3f, 0.08f, -0.03f), new Vector3(0f, 0f, 4f), new Vector3(0.35f, 0.45f, 0.01f), cream, false);
        Prim(PrimitiveType.Cube, "Notice_B", board, new Vector3(0.25f, -0.05f, -0.03f), new Vector3(0f, 0f, -6f), new Vector3(0.4f, 0.3f, 0.01f), cream, false);
        Pipe(d, "CorridorPipe", new Vector3(-1.42f, 2.6f, 12f), new Vector3(90f, 0f, 0f), 8f, 0.12f, steel);
        Kit(d, "Furniture", "rug_rectangle_stripes_B", new Vector3(0f, 0.06f, 12f), 90f, null, false, Runner("Ship_RunnerRed", new Color(0.44f, 0.13f, 0.1f)));

        // Wireless: the wall clock (Riham can turn its hands for "the clock skips back"), papers, cables, a chart.
        var clock = Group(d, "WirelessClock");
        clock.localPosition = new Vector3(-5.44f, 2.15f, 21.7f);
        clock.localRotation = Quaternion.Euler(0f, 90f, 0f);
        Prim(PrimitiveType.Cylinder, "Rim", clock, new Vector3(0f, 0f, -0.01f), new Vector3(90f, 0f, 0f), new Vector3(0.58f, 0.02f, 0.58f), brass, false);
        Prim(PrimitiveType.Cylinder, "Face", clock, new Vector3(0f, 0f, 0.01f), new Vector3(90f, 0f, 0f), new Vector3(0.5f, 0.02f, 0.5f), cream, false);
        ClockHand(clock, "HourHand", 0.13f, 0.035f, -60f);
        ClockHand(clock, "MinuteHand", 0.2f, 0.022f, 70f);
        Prim(PrimitiveType.Cube, "Papers_A", d, new Vector3(-4.35f, 0.915f, 19.4f), new Vector3(0f, 12f, 0f), new Vector3(0.3f, 0.01f, 0.42f), cream, false);
        Prim(PrimitiveType.Cube, "Papers_B", d, new Vector3(-4.5f, 0.925f, 19.05f), new Vector3(0f, -8f, 0f), new Vector3(0.3f, 0.01f, 0.42f), cream, false);
        Pipe(d, "AerialCable_A", new Vector3(-5.4f, 2.05f, 20.25f), Vector3.zero, 1.1f, 0.03f, coal);
        Pipe(d, "AerialCable_B", new Vector3(-5.4f, 2.05f, 20.55f), Vector3.zero, 1.1f, 0.03f, coal);
        Kit(d, "Furniture", "pictureframe_large_A", new Vector3(5.42f, 1.4f, 22.4f), -90f, null, false);
        // (No book set on the bridge cabinet: the decorated cabinet's own clutter fills its top, and the books sat in it.)

        // Bridge: voice pipe, the chart on the chart table, a lifebuoy.
        Pipe(d, "VoicePipe", new Vector3(1.25f, 0.7f, 30.6f), Vector3.zero, 1.4f, 0.12f, brass);
        Prim(PrimitiveType.Sphere, "VoicePipe_Mouth", d, new Vector3(1.25f, 1.45f, 30.55f), new Vector3(-20f, 0f, 0f), new Vector3(0.28f, 0.18f, 0.28f), brass, false);
        // The chart is a real map (Art/Textures/BridgeChart.png): the inked course to the Promised Port and the Captain's
        // pencil line north to an X marked "G.C.". Top of the map faces the far wall, so it reads from the walkway; ChartView
        // lets the player study it with E.
        var chartMat = ShipMat("Ship_BridgeChart", Color.white, AssetDatabase.LoadAssetAtPath<Texture2D>(BridgeChartPath), 0f, 0.1f);
        Prim(PrimitiveType.Quad, "Chart", d, new Vector3(-4.2f, 1.01f, 26f), new Vector3(90f, -87f, 0f), new Vector3(1.3f, 0.85f, 1f), chartMat, false);
        Lifebuoy(d, new Vector3(5.46f, 1.5f, 30.2f), -90f);

        // Bow: mooring bollards.
        foreach (float x in new[] { -4.4f, 4.4f })
            Prim(PrimitiveType.Cylinder, "Bollard", d, new Vector3(x, 0.3f, 34.4f), Vector3.zero, new Vector3(0.45f, 0.3f, 0.45f), coal);
    }

    // ---------- Upper decks (Anadi): a cabin deck and an open top deck over the working deck ----------

    // The cabin floor sits a little above the deck's 2.8 m walls, higher than the follow camera rides, so looking
    // down the ship you see a ceiling ahead, not a strip of cabin floor with beds on it.
    const float CabinFloorY = 3.6f, CabinStep = 2.9f, UpperHalfW = 6.6f, DeckWallTop = 2.8f;
    // Small offsets so no two faces lie on the same plane (they flicker: see OverlapScan and OverlapFix).
    public const float CabinFloorHalfW = UpperHalfW - 0.01f;  // cabin floor edge 1 cm inside the fascia and outer wall
    public const float WindowFrameX = UpperHalfW - 0.005f;    // frame face at 6.615: wall 6.60, glass 6.63
    public const float GableRimOut = 0.075f;                  // rim face at 0.105: gable face 0.09, glass 0.13
    /// <summary>Two cabin floors, then the open top deck: four floors with the one you play on.</summary>
    const int CabinFloors = 2;
    const float TopDeckY = CabinFloorY + CabinFloors * CabinStep;
    static Material upperWall;
    /// <summary>The superstructure runs from the corridor bulkhead to the bridge; the boiler room and bridge stay open.</summary>
    static readonly float[] UpperBays = { 8f, 16f, 24f, 32f, 40f, 48f, 56f, 64f };

    /// <summary>
    /// Two floors stacked on the deck you play on, like a real liner. Floor 2: passenger cabins down both sides of a
    /// corridor, each with a bed, cabinet, rug and a lit window. Floor 3, the open top deck: railings, lifeboats on
    /// davits, a second funnel, ventilator cowls, deck chairs, a skylight over the saloon and a deckhouse with the
    /// pitched shingle roof. The Purser's office conversion adds colliders to a single cabin bay. Built in 8 m bays, each
    /// with a RoofFade, so the floors over you cut away: the cabins over you go shadow-only (your deck stays shaded),
    /// and the top deck opens a bay further, so you look down into the cabins next to you.
    /// </summary>
    static void BuildUpperDecks(Transform root)
    {
        var shingle = ShipMat("Ship_RoofShingle", new Color(0.46f, 0.18f, 0.13f));
        StylizedLook.Style(shingle, StylizedLook.Role.Paint);
        // Plain painted plates: the deck's wall material maps the whole KayKit atlas onto a stretched cube.
        upperWall = ShipMat("Ship_UpperWall", new Color(0.30f, 0.34f, 0.42f));
        StylizedLook.Style(upperWall, StylizedLook.Role.PaintedIron);
        for (int i = 0; i + 1 < UpperBays.Length; i++)
        {
            float z0 = UpperBays[i], z1 = UpperBays[i + 1];
            var bay = Group(root, $"Bay_{z0:0}");
            for (int f = 0; f < CabinFloors; f++)
            {
                // The floor just over you keeps its shadow; the ones above open a bay further each, so you look
                // down into the cabins next to you.
                var cabins = Group(bay, f == 0 ? "Cabins" : $"Cabins_{f + 1}");
                float y = CabinFloorY + f * CabinStep;
                BuildCabinBay(cabins, z0, z1, i == 0, i + 2 == UpperBays.Length, y, f == 0 ? DeckWallTop : y);
                Fade(cabins, z0, z1, f == 0 ? 0.6f : 4.6f, f == 0);
            }
            var top = Group(bay, "TopDeck");
            BuildTopDeckBay(top, z0, z1, i, shingle);
            Fade(top, z0, z1, 1.5f, false);
        }
    }

    static void Fade(Transform t, float z0, float z1, float margin, bool keepShadow)
    {
        var f = t.gameObject.AddComponent<RoofFade>();
        f.roomMin = new Vector2(-UpperHalfW, z0);
        f.roomMax = new Vector2(UpperHalfW, z1);
        f.margin = margin;
        f.keepShadow = keepShadow;
    }

    /// <summary>A cabin floor, one 8 m bay: two cabins a side off a central corridor. belowTop: where the walls
    /// underneath stop, so a fascia closes any gap up to this floor.</summary>
    static void BuildCabinBay(Transform c, float z0, float z1, bool sternEnd, bool bowEnd, float floorY, float belowTop)
    {
        const float port = -1f, stbd = 1f, h = 2.7f;
        float len = z1 - z0, zm = (z0 + z1) * 0.5f, wallY = floorY + 0.1f + h * 0.5f;
        // 1 cm in from each side: its edge sits just inside the fascia and outer wall instead of on their outside face,
        // which flickered as a dashed line along the hull (OverlapScan).
        Prim(PrimitiveType.Cube, "Floor", c, new Vector3(0f, floorY, zm), Vector3.zero, new Vector3(CabinFloorHalfW * 2f, 0.2f, len), darkWood, false);
        float fasciaH = floorY - belowTop, fasciaY = belowTop + fasciaH * 0.5f;
        foreach (float side in new[] { port, stbd })
        {
            // Closes the gap between the deck's walls and the cabin floor, outside.
            if (fasciaH > 0.05f) Prim(PrimitiveType.Cube, "Fascia", c, new Vector3(side * (UpperHalfW - 0.12f), fasciaY, zm), Vector3.zero, new Vector3(0.24f, fasciaH, len), upperWall, false);
            // Outer wall, painted plates like the deck below, a lit window per cabin.
            Prim(PrimitiveType.Cube, "OuterWall", c, new Vector3(side * (UpperHalfW - 0.12f), wallY, zm), Vector3.zero, new Vector3(0.24f, h, len), upperWall, false);
            for (int k = 0; k < 2; k++)
            {
                float cz = z0 + k * 4f;
                // Corridor wall with a door gap per cabin, and the wall between cabins.
                Prim(PrimitiveType.Cube, "CorridorWall", c, new Vector3(side * 1.05f, wallY, cz + 1.6f), Vector3.zero, new Vector3(0.12f, h, 3.2f), cream, false);
                Prim(PrimitiveType.Cube, "Partition", c, new Vector3(side * 3.8f, wallY, cz + 0.05f), Vector3.zero, new Vector3(5.3f, h, 0.12f), cream, false);
                Prim(PrimitiveType.Cube, "Window", c, new Vector3(side * (UpperHalfW + 0.01f), wallY + 0.2f, cz + 2f), Vector3.zero, new Vector3(0.04f, 0.7f, 0.9f), portholeGlow, false);
                // Stands 1.5 cm proud of the wall, behind the glass: flush with the wall it flickered in and out.
                Prim(PrimitiveType.Cube, "WindowFrame", c, new Vector3(side * WindowFrameX, wallY + 0.2f, cz + 2f), Vector3.zero, new Vector3(0.04f, 0.86f, 1.06f), cream, false);
                float face = side < 0f ? 90f : -90f;
                Kit(c, "Furniture", (k + (side > 0f ? 1 : 0)) % 2 == 0 ? "bed_single_A" : "bed_single_B", new Vector3(side * 4.6f, floorY + 0.1f, cz + 1.2f), face, null, false);
                Kit(c, "Furniture", "cabinet_small_decorated", new Vector3(side * 5.2f, floorY + 0.1f, cz + 3.3f), face, null, false);
                Kit(c, "Furniture", "rug_rectangle_A", new Vector3(side * 2.9f, floorY + 0.12f, cz + 2.2f), 0f, Vector3.one * 0.6f, false);
            }
        }
        Kit(c, "Furniture", "rug_rectangle_A", new Vector3(0f, floorY + 0.12f, zm), 90f, new Vector3(0.7f, 1f, 1f), false);
        // The superstructure's end walls, with a row of windows.
        if (sternEnd) EndWall(c, z0, wallY, h, -0.13f, fasciaY, fasciaH);
        if (bowEnd) EndWall(c, z1, wallY, h, 0.13f, fasciaY, fasciaH);
    }

    static void EndWall(Transform c, float z, float wallY, float h, float outward, float fasciaY, float fasciaH)
    {
        if (fasciaH > 0.05f) Prim(PrimitiveType.Cube, "Fascia", c, new Vector3(0f, fasciaY, z), Vector3.zero, new Vector3(UpperHalfW * 2f, fasciaH, 0.24f), upperWall, false);
        Prim(PrimitiveType.Cube, "EndWall", c, new Vector3(0f, wallY, z), Vector3.zero, new Vector3(UpperHalfW * 2f, h, 0.24f), upperWall, false);
        for (float x = -4.5f; x <= 4.6f; x += 3f)
            Prim(PrimitiveType.Cube, "Window", c, new Vector3(x, wallY + 0.2f, z + outward), Vector3.zero, new Vector3(0.9f, 0.7f, 0.04f), portholeGlow, false);
    }

    /// <summary>Floor 3, one 8 m bay of open deck: railings and lifeboats everywhere, plus this bay's centrepiece.</summary>
    static void BuildTopDeckBay(Transform t, float z0, float z1, int index, Material shingle)
    {
        float len = z1 - z0, zm = (z0 + z1) * 0.5f, y = TopDeckY + 0.1f;
        Prim(PrimitiveType.Cube, "Deck", t, new Vector3(0f, TopDeckY, zm), Vector3.zero, new Vector3(UpperHalfW * 2f + 0.3f, 0.2f, len), darkWood, false);
        foreach (float side in new[] { -1f, 1f })
        {
            float x = side * (UpperHalfW + 0.05f);
            Prim(PrimitiveType.Cube, "Rail", t, new Vector3(x, y + 0.95f, zm), Vector3.zero, new Vector3(0.09f, 0.09f, len), brass, false);
            Prim(PrimitiveType.Cube, "RailMid", t, new Vector3(x, y + 0.5f, zm), Vector3.zero, new Vector3(0.04f, 0.04f, len), brass, false);
            for (float z = z0 + 0.5f; z < z1; z += 1f)
                Prim(PrimitiveType.Cylinder, "Post", t, new Vector3(x, y + 0.48f, z), Vector3.zero, new Vector3(0.06f, 0.48f, 0.06f), brass, false);
            if (z0 >= 16f && z1 <= 56f) Lifeboat(t, side, zm, y);
        }
        switch (index)
        {
            case 0: // stern end: deck chairs facing the sea and a pair of vents
            case 4:
                for (float z = z0 + 1.5f; z < z1 - 1f; z += 2.2f)
                    foreach (float x in new[] { -2.6f, 2.6f }) DeckChair(t, x, y, z, x < 0f ? 90f : -90f);
                Vent(t, new Vector3(0f, y, z0 + 2f), 0f);
                Vent(t, new Vector3(0f, y, z1 - 2f), 180f);
                break;
            case 1: // the saloon skylight
            case 2:
                Prim(PrimitiveType.Cube, "SkylightBase", t, new Vector3(0f, y + 0.3f, zm), Vector3.zero, new Vector3(3.2f, 0.6f, 5f), darkWood, false);
                Prim(PrimitiveType.Cube, "SkylightGlass", t, new Vector3(0f, y + 0.62f, zm), Vector3.zero, new Vector3(3f, 0.06f, 4.8f), portholeGlow, false);
                for (float z = zm - 2f; z <= zm + 2.1f; z += 1f)
                    Prim(PrimitiveType.Cube, "SkylightBar", t, new Vector3(0f, y + 0.68f, z), Vector3.zero, new Vector3(3.1f, 0.06f, 0.08f), brass, false);
                if (index == 2) Vent(t, new Vector3(-2.6f, y, z0 + 1.5f), 45f);
                break;
            case 3: // the second funnel
                var f = Group(t, "Funnel2");
                f.localPosition = new Vector3(0f, y, zm);
                Prim(PrimitiveType.Cylinder, "Stack", f, new Vector3(0f, 3.1f, 0f), Vector3.zero, new Vector3(2.4f, 3.1f, 2.4f), buff, false);
                Prim(PrimitiveType.Cylinder, "Top", f, new Vector3(0f, 6.0f, 0f), Vector3.zero, new Vector3(2.46f, 0.38f, 2.46f), coal, false);
                Prim(PrimitiveType.Cylinder, "Base", f, new Vector3(0f, 0.2f, 0f), Vector3.zero, new Vector3(3f, 0.2f, 3f), coal, false);
                Vent(t, new Vector3(2.6f, y, z1 - 1.2f), -90f);
                Vent(t, new Vector3(-2.6f, y, z1 - 1.2f), 90f);
                break;
            case 5: // deck chairs under the boats
                for (float z = z0 + 2f; z < z1 - 1f; z += 4f)
                    foreach (float x in new[] { -2.2f, 2.2f }) DeckChair(t, x, y, z, x < 0f ? 90f : -90f);
                Vent(t, new Vector3(0f, y, zm), 0f);
                break;
            case 6: // the officers' deckhouse, roofed in shingles
                float hz0 = z0 + 1.2f, hz1 = z1 - 0.8f;
                Prim(PrimitiveType.Cube, "Deckhouse", t, new Vector3(0f, y + 1.2f, (hz0 + hz1) * 0.5f), Vector3.zero, new Vector3(6.4f, 2.4f, hz1 - hz0), cream, false);
                foreach (float side in new[] { -1f, 1f })
                    for (float z = hz0 + 1.2f; z < hz1 - 0.5f; z += 1.6f)
                        Prim(PrimitiveType.Cube, "Window", t, new Vector3(side * 3.21f, y + 1.4f, z), Vector3.zero, new Vector3(0.04f, 0.7f, 0.8f), portholeGlow, false);
                Prim(PrimitiveType.Cube, "Door", t, new Vector3(0f, y + 0.95f, hz0 - 0.02f), Vector3.zero, new Vector3(1f, 1.9f, 0.05f), darkWood, false);
                PitchedRoof(t, hz0 - 0.3f, hz1 + 0.3f, 3.6f, y + 2.4f, 1.7f, shingle);
                break;
        }
    }

    static void Lifeboat(Transform t, float side, float z, float y)
    {
        var b = Group(t, "Lifeboat");
        b.localPosition = new Vector3(side * (UpperHalfW - 1.1f), y + 1.25f, z);
        Prim(PrimitiveType.Capsule, "Hull", b, Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(1.35f, 2.6f, 0.85f), white, false);
        Prim(PrimitiveType.Cube, "Cover", b, new Vector3(0f, 0.36f, 0f), Vector3.zero, new Vector3(1.1f, 0.12f, 4.2f), cream, false);
        Prim(PrimitiveType.Cube, "Stripe", b, new Vector3(0f, -0.05f, 0f), Vector3.zero, new Vector3(1.37f, 0.08f, 4.6f), redPaint, false);
        foreach (float dz in new[] { -2f, 2f })
        {
            // A davit: a post up from the deck, an arm out over the boat, and the rope down to it.
            Prim(PrimitiveType.Cylinder, "Davit", b, new Vector3(side * 0.9f, 0.1f, dz), Vector3.zero, new Vector3(0.14f, 1.35f, 0.14f), steel, false);
            Prim(PrimitiveType.Cylinder, "DavitArm", b, new Vector3(side * 0.45f, 1.42f, dz), new Vector3(0f, 0f, 90f), new Vector3(0.12f, 0.5f, 0.12f), steel, false);
            Prim(PrimitiveType.Cylinder, "Fall", b, new Vector3(0f, 0.95f, dz), Vector3.zero, new Vector3(0.03f, 0.5f, 0.03f), coal, false);
        }
    }

    static void Vent(Transform t, Vector3 at, float yaw)
    {
        var v = Group(t, "Ventilator");
        v.localPosition = at;
        v.localRotation = Quaternion.Euler(0f, yaw, 0f);
        Prim(PrimitiveType.Cylinder, "Pipe", v, new Vector3(0f, 0.75f, 0f), Vector3.zero, new Vector3(0.38f, 0.75f, 0.38f), buff, false);
        Prim(PrimitiveType.Sphere, "Cowl", v, new Vector3(0f, 1.6f, 0.12f), Vector3.zero, new Vector3(0.75f, 0.7f, 0.8f), buff, false);
        Prim(PrimitiveType.Cylinder, "Mouth", v, new Vector3(0f, 1.62f, 0.42f), new Vector3(90f, 0f, 0f), new Vector3(0.5f, 0.05f, 0.5f), redPaint, false);
    }

    static void DeckChair(Transform t, float x, float y, float z, float yaw)
    {
        var ch = Group(t, "DeckChair");
        ch.localPosition = new Vector3(x, y, z);
        ch.localRotation = Quaternion.Euler(0f, yaw, 0f);
        Prim(PrimitiveType.Cube, "Seat", ch, new Vector3(0f, 0.32f, 0.1f), new Vector3(-8f, 0f, 0f), new Vector3(0.62f, 0.07f, 1.3f), darkWood, false);
        Prim(PrimitiveType.Cube, "Back", ch, new Vector3(0f, 0.65f, -0.62f), new Vector3(-35f, 0f, 0f), new Vector3(0.62f, 0.07f, 0.75f), darkWood, false);
        Prim(PrimitiveType.Cube, "Cushion", ch, new Vector3(0f, 0.37f, 0.15f), new Vector3(-8f, 0f, 0f), new Vector3(0.5f, 0.05f, 1.1f), cream, false);
        foreach (float lx in new[] { -0.26f, 0.26f })
            Prim(PrimitiveType.Cube, "Leg", ch, new Vector3(lx, 0.16f, 0.1f), Vector3.zero, new Vector3(0.05f, 0.32f, 1.1f), darkWood, false);
    }

    /// <summary>
    /// A pitched shingle roof: two thick slopes laid with overlapping shingle rows that throw little shadow lines, a
    /// ridge beam, cream eave trim, and gable ends with a lit round window. Casts shadows.
    /// </summary>
    static Transform PitchedRoof(Transform parent, float z0, float z1, float span, float eave, float rise, Material shingle)
    {
        const float thick = 0.16f;
        var roof = Group(parent, "PitchedRoof");
        float len = z1 - z0, zm = (z0 + z1) * 0.5f, depth = len + 0.5f;
        float slope = Mathf.Sqrt(span * span + rise * rise), angle = Mathf.Atan2(rise, span) * Mathf.Rad2Deg;
        foreach (float side in new[] { -1f, 1f })
        {
            var face = Group(roof, side < 0f ? "Slope_Port" : "Slope_Starboard");
            face.localPosition = new Vector3(side * span * 0.5f, eave + rise * 0.5f, zm);
            face.localRotation = Quaternion.Euler(0f, 0f, -side * angle); // high edge at the ridge
            Prim(PrimitiveType.Cube, "Slab", face, new Vector3(0f, -thick * 0.5f, 0f), Vector3.zero, new Vector3(slope, thick, depth), darkWood, false);
            const int rows = 7;
            float rowW = slope / rows;
            for (int i = 0; i < rows; i++)
            {
                float u = side * (slope * 0.5f - rowW * (i + 0.5f)); // eave (outer edge) first
                Prim(PrimitiveType.Cube, "Shingles", face, new Vector3(u, 0.05f + (i % 2) * 0.012f, 0f), new Vector3(0f, 0f, -side * 4f),
                     new Vector3(rowW * 1.15f, 0.07f, depth), shingle, false);
            }
            Prim(PrimitiveType.Cube, "EaveTrim", roof, new Vector3(side * (span + 0.05f), eave - 0.08f, zm), Vector3.zero, new Vector3(0.22f, 0.2f, depth + 0.1f), cream, false);
        }
        Prim(PrimitiveType.Cube, "Ridge", roof, new Vector3(0f, eave + rise + 0.08f, zm), new Vector3(0f, 0f, 45f), new Vector3(0.28f, 0.28f, depth + 0.2f), darkWood, false);
        var gable = GableMesh(span - 0.05f, rise - 0.05f, 0.18f);
        foreach (float z in new[] { z0, z1 })
        {
            var g = new GameObject("Gable", typeof(MeshFilter), typeof(MeshRenderer));
            g.transform.SetParent(roof, false);
            g.transform.localPosition = new Vector3(0f, eave, z);
            g.GetComponent<MeshFilter>().sharedMesh = gable;
            g.GetComponent<MeshRenderer>().sharedMaterial = upperWall;
            g.isStatic = true;
            float o = z == z0 ? -0.1f : 0.1f;
            Prim(PrimitiveType.Cylinder, "GableWindow", roof, new Vector3(0f, eave + rise * 0.4f, z + o), new Vector3(90f, 0f, 0f), new Vector3(0.5f, 0.03f, 0.5f), portholeGlow, false);
            // 1.5 cm proud of the gable's face (flush, it flickered), still behind the glass.
            Prim(PrimitiveType.Cylinder, "GableWindowRim", roof, new Vector3(0f, eave + rise * 0.4f, z + Mathf.Sign(o) * GableRimOut), new Vector3(90f, 0f, 0f), new Vector3(0.62f, 0.03f, 0.62f), brass, false);
        }
        return roof;
    }

    /// <summary>A triangular slab (gable end) centred on x, base on y = 0, extruded along z; saved with the other generated meshes.</summary>
    static Mesh GableMesh(float halfBase, float height, float thickness)
    {
        float h = thickness * 0.5f;
        Vector3 a = new Vector3(-halfBase, 0f, 0f), b = new Vector3(halfBase, 0f, 0f), c = new Vector3(0f, height, 0f);
        var verts = new System.Collections.Generic.List<Vector3>();
        var tris = new System.Collections.Generic.List<int>();
        void Quad(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3)
        {
            int k = verts.Count;
            verts.AddRange(new[] { p0, p1, p2, p3 });
            tris.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3, k, k + 2, k + 1, k, k + 3, k + 2 }); // both sides
        }
        Vector3 F(Vector3 v) => v + new Vector3(0f, 0f, -h);
        Vector3 B(Vector3 v) => v + new Vector3(0f, 0f, h);
        int f0 = verts.Count; verts.AddRange(new[] { F(a), F(c), F(b) }); tris.AddRange(new[] { f0, f0 + 1, f0 + 2 });
        int b0 = verts.Count; verts.AddRange(new[] { B(a), B(b), B(c) }); tris.AddRange(new[] { b0, b0 + 1, b0 + 2 });
        Quad(F(a), B(a), B(c), F(c));
        Quad(F(c), B(c), B(b), F(b));
        Quad(F(b), B(b), B(a), F(a));
        var m = new Mesh { name = "RoofGable" };
        m.SetVertices(verts); m.SetTriangles(tris, 0);
        m.RecalculateNormals(); m.RecalculateBounds();
        MovementPrototypeBuilder.EnsureFolder(GeneratedMeshFolder);
        AssetDatabase.DeleteAsset($"{GeneratedMeshFolder}/RoofGable.asset");
        AssetDatabase.CreateAsset(m, $"{GeneratedMeshFolder}/RoofGable.asset");
        return m;
    }

    /// <summary>Things outside the walls the camera sees: lit portholes down the hull, the funnel, the foremast.</summary>
    static void BuildExterior(Transform p)
    {
        var e = Group(p, "Exterior");
        for (float z = 1.5f; z <= ShipLayout.Z(34.6f); z += 1.5f)
            foreach (float side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cylinder, "Porthole", e, new Vector3(6.61f * side, -0.95f, z), new Vector3(0f, 0f, 90f), new Vector3(0.24f, 0.02f, 0.24f), portholeGlow, false);

        var funnel = Group(e, "Funnel");
        funnel.localPosition = new Vector3(0f, 0f, 1.6f);
        // Tall enough to stand clear of the upper decks (Anadi): 4.3 m up to 14.3 m.
        Prim(PrimitiveType.Cylinder, "Stack", funnel, new Vector3(0f, 9.3f, 0f), Vector3.zero, new Vector3(2.6f, 5f, 2.6f), buff, false);
        Prim(PrimitiveType.Cylinder, "Top", funnel, new Vector3(0f, 13.95f, 0f), Vector3.zero, new Vector3(2.66f, 0.4f, 2.66f), coal, false);

        var mast = Group(e, "Foremast");
        mast.localPosition = new Vector3(0f, 0f, ShipLayout.Z(34.6f));
        Prim(PrimitiveType.Cylinder, "Mast", mast, new Vector3(0f, 6f, 0f), Vector3.zero, new Vector3(0.25f, 6f, 0.25f), darkWood, false);
        Prim(PrimitiveType.Cylinder, "CrowsNest", mast, new Vector3(0f, 8.6f, 0f), Vector3.zero, new Vector3(1.1f, 0.45f, 1.1f), darkWood, false);
        Rigging(mast, new Vector3(0f, 11.5f, 0f), new Vector3(-5.8f, 0.9f, -1.6f));
        Rigging(mast, new Vector3(0f, 11.5f, 0f), new Vector3(5.8f, 0.9f, -1.6f));
        Rigging(mast, new Vector3(0f, 11.5f, 0f), new Vector3(0f, 0.9f, 1.2f));

        BuildProwAndStern(e);
        BuildWake(e);
    }

    // ---------- Hull ends and the ship under way (visual only, no colliders) ----------

    /// <summary>A raked prow ahead of the bow railing and a rounded stern, so the hull isn't a box.</summary>
    static void BuildProwAndStern(Transform e)
    {
        BuildBowHull(e);

        // Rounded stern: half an ellipse of hull, cream band round its top.
        // Top 4 cm under the SternBand's (both ended at y 0 and z-fought round the stern, like HullBody/HullBand).
        Prim(PrimitiveType.Cylinder, "Stern", e, new Vector3(0f, -1.37f, -0.3f), Vector3.zero, new Vector3(13.2f, 1.33f, 6f), hull, false);
        Prim(PrimitiveType.Cylinder, "SternBand", e, new Vector3(0f, -0.15f, -0.3f), Vector3.zero, new Vector3(13.4f, 0.15f, 6.15f), cream, false);
        Prim(PrimitiveType.Cylinder, "SternDeck", e, new Vector3(0f, 0.01f, -0.3f), Vector3.zero, new Vector3(13.0f, 0.02f, 5.8f), darkWood, false);
    }

    /// <summary>
    /// Foam that sells the ship moving while the deck stays still: the churned wake behind the stern, the two arms of
    /// the V spreading from it, bow waves peeling back along the hull, and spray off the stem. The sea itself streams
    /// aft (SeaScroll.forwardSpeed); the foam streams at the same speed (FoamScroll).
    /// </summary>
    static void BuildWake(Transform e)
    {
        var foam = FoamMaterial();
        var w = Group(e, "Wake");
        const float y = -2.15f, speed = 4f, repeat = 18f;

        // Churned water straight behind the stern, widening and fading over 150 m.
        Strip(w, "Wake_Centre", foam, 150f, 60, repeat, s =>
        {
            float half = 4.5f + s * 0.1f;
            return (new Vector3(-half, y, -2.5f - s), new Vector3(half, y, -2.5f - s), Mathf.Pow(1f - s / 150f, 1.4f) * 0.85f);
        }, speed);
        // The V: two thin arms at about 19 degrees off the stern.
        foreach (float side in new[] { -1f, 1f })
            Strip(w, side < 0 ? "Wake_ArmPort" : "Wake_ArmStarboard", foam, 120f, 40, repeat, s =>
            {
                float x = side * (6.2f + s * 0.34f);
                return (new Vector3(x - side * 1.2f, y + 0.005f, -1.5f - s), new Vector3(x + side * 1.4f, y + 0.005f, -1.5f - s), Mathf.Pow(1f - s / 120f, 1.2f) * 0.7f);
            }, speed);
        BuildBowWaves(w);

        var sprayMat = ParticleMat("Ship_Spray", new Color(0.95f, 0.97f, 1f, 0.55f));
        foreach (float side in new[] { -1f, 1f })
        {
            var spray = Particles(e, "BowSpray", new Vector3(side * 0.6f, -1.9f, ShipLayout.Z(41.4f)), sprayMat, 26f, 1.1f, new Vector2(0.25f, 0.7f), new Vector2(1.5f, 3.2f), 20f, new Vector3(side * 0.8f, 0f, -3.5f), 80);
            spray.transform.localRotation = Quaternion.Euler(-55f, side * 40f, 0f);
            var main = spray.main;
            main.gravityModifier = 0.6f;
        }
    }

    /// <summary>Bow waves: from the stem back along each side, flaring out as they go aft (also used by OverlapFix).</summary>
    internal static void BuildBowWaves(Transform w)
    {
        var foam = FoamMaterial();
        const float y = -2.15f, speed = 4f, repeat = 18f;
        foreach (float side in new[] { -1f, 1f })
            Strip(w, side < 0 ? "BowWave_Port" : "BowWave_Starboard", foam, 52f, 52, repeat * 0.5f, s =>
            {
                // Along the prow's real waterline (it used to follow the deck's edge, up to half a metre outside
                // the hull, so the foam floated free ahead of and beside the bow).
                float z = ProwAtHeight(side, StemZ, y).z - 0.05f - s;
                float hullX = z > BowZ ? Mathf.Abs(ProwAtHeight(side, z, y).x) : 6.62f;
                float spread = 0.5f + s * 0.05f;
                float a = Mathf.Min(s, 1f) * Mathf.Pow(1f - s / 52f, 0.8f) * 0.9f;
                return (new Vector3(side * (hullX + 0.02f), y + 0.01f, z), new Vector3(side * (hullX + spread + 0.6f), y + 0.01f, z), a);
            }, speed);

    }

    /// <summary>
    /// A foam strip along its length s (metres): edge(s) gives its two edges and opacity there. V runs along s in
    /// texture repeats, so FoamScroll moving V forward streams the foam towards larger s (aft).
    /// </summary>
    static void Strip(Transform parent, string name, Material mat, float length, int segments, float metresPerRepeat,
        System.Func<float, (Vector3 a, Vector3 b, float alpha)> edge, float speed)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var cols = new List<Color>();
        var tris = new List<int>();
        for (int i = 0; i <= segments; i++)
        {
            float s = length * i / segments;
            var (a, b, alpha) = edge(s);
            verts.Add(a); verts.Add(b);
            uvs.Add(new Vector2(0f, s / metresPerRepeat)); uvs.Add(new Vector2(1f, s / metresPerRepeat));
            var c = new Color(1f, 1f, 1f, Mathf.Clamp01(alpha));
            cols.Add(c); cols.Add(c);
            if (i == 0) continue;
            int k = i * 2;
            tris.AddRange(new[] { k - 2, k, k - 1, k - 1, k, k + 1 });
        }
        var m = new Mesh { name = name };
        m.SetVertices(verts); m.SetUVs(0, uvs); m.SetColors(cols); m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        // Make the strip face up whichever way its edges run.
        var n = m.normals;
        if (n.Length > 0 && n[0].y < 0f) { tris.Reverse(); m.SetTriangles(tris, 0); m.RecalculateNormals(); }
        m.RecalculateBounds();
        AssetDatabase.DeleteAsset($"{GeneratedMeshFolder}/{name}.asset");
        AssetDatabase.CreateAsset(m, $"{GeneratedMeshFolder}/{name}.asset");
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = m;
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        var scroll = go.AddComponent<FoamScroll>();
        scroll.speed = speed;
        scroll.metresPerRepeat = metresPerRepeat;
    }

    const string FoamTexturePath = "Assets/_Project/Art/Textures/Foam.png";

    /// <summary>Streaky white foam with soft holes, tileable, generated once.</summary>
    static Material FoamMaterial()
    {
        if (!System.IO.File.Exists(FoamTexturePath))
        {
            const int N = 256;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            var rng = new System.Random(11);
            var blobs = new List<(float x, float y, float rx, float ry, float a)>();
            for (int i = 0; i < 420; i++)
                blobs.Add(((float)rng.NextDouble(), (float)rng.NextDouble(), 0.006f + (float)rng.NextDouble() * 0.03f, 0.02f + (float)rng.NextDouble() * 0.09f, 0.3f + (float)rng.NextDouble() * 0.7f));
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float u = x / (float)N, v = y / (float)N, a = 0f;
                foreach (var b in blobs)
                {
                    float dx = Mathf.Abs(u - b.x); dx = Mathf.Min(dx, 1f - dx);
                    float dy = Mathf.Abs(v - b.y); dy = Mathf.Min(dy, 1f - dy);
                    float d = dx * dx / (b.rx * b.rx) + dy * dy / (b.ry * b.ry);
                    if (d < 1f) a = Mathf.Max(a, (1f - d) * b.a);
                }
                float lacy = Mathf.PerlinNoise(u * 18f, v * 6f);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(a * 1.4f * (0.55f + 0.6f * lacy))));
            }
            tex.Apply();
            System.IO.File.WriteAllBytes(FoamTexturePath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(FoamTexturePath);
            var ti = (TextureImporter)AssetImporter.GetAtPath(FoamTexturePath);
            ti.alphaIsTransparency = true;
            ti.wrapMode = TextureWrapMode.Repeat;
            ti.mipmapEnabled = true;
            ti.SaveAndReimport();
        }
        var mat = ParticleMat("Ship_Foam", new Color(0.92f, 0.96f, 1f, 0.9f));
        mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(FoamTexturePath));
        EditorUtility.SetDirty(mat);
        return mat;
    }

    /// <summary>Smoke, steam, embers, dust in the lamplight, a reflection probe for the brass.</summary>
    static void BuildAtmosphere(Transform p)
    {
        Particles(p, "FunnelSmoke", new Vector3(0f, 14.5f, 1.6f), smokeMat, 6f, 7f, new Vector2(1.6f, 2.8f), new Vector2(0.8f, 1.4f), 10f, new Vector3(0f, 0.3f, -1.6f), 200);
        Particles(p, "BoilerSteam", new Vector3(0.9f, 2.9f, 2.4f), steamMat, 4f, 3.5f, new Vector2(0.3f, 0.7f), new Vector2(0.3f, 0.6f), 15f, Vector3.zero, 60);
        Particles(p, "ValveLeak", new Vector3(-2.5f, 2.45f, 1.05f), steamMat, 6f, 1.6f, new Vector2(0.15f, 0.35f), new Vector2(0.6f, 1.0f), 8f, Vector3.zero, 40);
        Particles(p, "FireboxEmbers", new Vector3(0f, 1.0f, 3.95f), emberMat, 5f, 1.4f, new Vector2(0.03f, 0.06f), new Vector2(0.4f, 1.1f), 25f, Vector3.zero, 40);
        foreach (var (name, z) in new[] { ("Dust_Boiler", 4f), ("Dust_Corridor", 12f), ("Dust_Wireless", 20f), ("Dust_Bridge", 28f) })
            Dust(p, name, new Vector3(0f, 1.4f, ShipLayout.Z(z)));
        for (int i = 0; i < 3; i++)
            Dust(p, "Dust_Promenade_" + i, new Vector3(0f, 1.4f, ShipLayout.InsertAt + 6f + i * 14f));

        // Deck probe for brass and iron, and a high, wide one so the open sea reflects the sky rather than the
        // deck's insides. PartMood re-renders both as the sky changes (they'd keep the run-start sky otherwise).
        Probe(p, "ReflectionProbe", new Vector3(0f, 1.6f, ShipLayout.DeckLength * 0.5f), new Vector3(16f, 8f, ShipLayout.DeckLength + 4f), 128, 2);
        Probe(p, "ReflectionProbe_Sea", new Vector3(0f, 14f, ShipLayout.DeckLength * 0.5f), new Vector3(4000f, 60f, 4000f), 64, 0); // out to the horizon
    }

    static ReflectionProbe Probe(Transform p, string name, Vector3 pos, Vector3 size, int resolution, int importance)
    {
        var probe = new GameObject(name).AddComponent<ReflectionProbe>();
        probe.transform.SetParent(p, false);
        probe.transform.localPosition = pos;
        probe.mode = UnityEngine.Rendering.ReflectionProbeMode.Realtime;
        probe.refreshMode = UnityEngine.Rendering.ReflectionProbeRefreshMode.ViaScripting;
        probe.timeSlicingMode = UnityEngine.Rendering.ReflectionProbeTimeSlicingMode.IndividualFaces;
        probe.size = size;
        probe.resolution = resolution;
        probe.importance = importance;
        return probe;
    }

    static UnityEngine.Rendering.Volume PostVolume(Transform p, string name, string part, float weight)
    {
        var go = new GameObject(name);
        go.transform.SetParent(p, false);
        var v = go.AddComponent<UnityEngine.Rendering.Volume>();
        v.isGlobal = true;
        v.priority = 1f;
        v.weight = weight;
        v.sharedProfile = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.VolumeProfile>(RenderLookSetup.ProfilePath(part));
        return v;
    }

    static void Pipe(Transform parent, string name, Vector3 pos, Vector3 euler, float length, float diameter, Material mat) =>
        Prim(PrimitiveType.Cylinder, name, parent, pos, euler, new Vector3(diameter, length / 2f, diameter), mat, false);

    static void Valve(Transform parent, Vector3 pos)
    {
        var v = Group(parent, "Valve");
        v.localPosition = pos;
        Prim(PrimitiveType.Cylinder, "Stem", v, new Vector3(0f, 0f, -0.08f), new Vector3(90f, 0f, 0f), new Vector3(0.06f, 0.1f, 0.06f), steel, false);
        Prim(PrimitiveType.Cylinder, "Wheel", v, new Vector3(0f, 0f, 0.02f), new Vector3(90f, 0f, 0f), new Vector3(0.42f, 0.025f, 0.42f), redPaint, false);
    }

    static void Gauge(Transform parent, Vector3 pos, float yaw, float needle)
    {
        var g = Group(parent, "PressureGauge");
        g.localPosition = pos;
        g.localRotation = Quaternion.Euler(0f, yaw, 0f);
        Prim(PrimitiveType.Cylinder, "Rim", g, Vector3.zero, new Vector3(90f, 0f, 0f), new Vector3(0.36f, 0.03f, 0.36f), brass, false);
        Prim(PrimitiveType.Cylinder, "Face", g, new Vector3(0f, 0f, 0.02f), new Vector3(90f, 0f, 0f), new Vector3(0.3f, 0.02f, 0.3f), cream, false);
        Prim(PrimitiveType.Cube, "Needle", g, new Vector3(0f, 0.04f, 0.045f), new Vector3(0f, 0f, needle), new Vector3(0.015f, 0.11f, 0.01f), redPaint, false);
    }

    static void Shovel(Transform parent, Vector3 pos, float lean)
    {
        var s = Group(parent, "Shovel");
        s.localPosition = pos;
        s.localRotation = Quaternion.Euler(0f, 0f, lean);
        Prim(PrimitiveType.Cylinder, "Handle", s, new Vector3(0f, 0.75f, 0f), Vector3.zero, new Vector3(0.045f, 0.55f, 0.045f), darkWood, false);
        Prim(PrimitiveType.Cube, "Blade", s, new Vector3(0f, 0.12f, 0f), new Vector3(15f, 0f, 0f), new Vector3(0.28f, 0.24f, 0.03f), steel, false);
    }

    /// <summary>A red-and-white ring made of 12 segments, hung flat on a wall facing yaw.</summary>
    static void Lifebuoy(Transform parent, Vector3 pos, float yaw)
    {
        var ring = Group(parent, "Lifebuoy");
        ring.localPosition = pos;
        ring.localRotation = Quaternion.Euler(0f, yaw, 0f);
        for (int i = 0; i < 12; i++)
        {
            float a = i * 30f;
            var at = new Vector3(Mathf.Sin(a * Mathf.Deg2Rad), Mathf.Cos(a * Mathf.Deg2Rad), 0f) * 0.3f;
            Prim(PrimitiveType.Cube, "Segment", ring, at, new Vector3(0f, 0f, -a), new Vector3(0.17f, 0.1f, 0.1f), (i / 3) % 2 == 0 ? redPaint : white, false);
        }
    }

    static void ClockHand(Transform clock, string name, float length, float width, float angle)
    {
        var pivot = Group(clock, name);
        pivot.localPosition = new Vector3(0f, 0f, 0.03f);
        pivot.localRotation = Quaternion.Euler(0f, 0f, angle);
        Prim(PrimitiveType.Cube, "Hand", pivot, new Vector3(0f, length / 2f, 0f), Vector3.zero, new Vector3(width, length, 0.01f), coal, false);
    }

    static void Rigging(Transform parent, Vector3 from, Vector3 to)
    {
        var go = new GameObject("Rigging");
        go.transform.SetParent(parent, false);
        var line = go.AddComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.positionCount = 2;
        line.SetPosition(0, from);
        line.SetPosition(1, to);
        line.startWidth = line.endWidth = 0.035f;
        line.sharedMaterial = coal;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    static ParticleSystem Particles(Transform parent, string name, Vector3 pos, Material mat, float rate, float lifetime,
        Vector2 size, Vector2 speed, float coneAngle, Vector3 drift, int max)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f); // the cone emits along local +Z, so point it up
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.prewarm = true;
        main.startLifetime = lifetime;
        main.startSpeed = new ParticleSystem.MinMaxCurve(speed.x, speed.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = max;
        var emission = ps.emission;
        emission.rateOverTime = rate;
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = coneAngle;
        shape.radius = 0.15f;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.5f));
        if (drift != Vector3.zero)
        {
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = drift.x; vel.y = drift.y; vel.z = drift.z;
        }
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return ps;
    }

    static void Dust(Transform parent, string name, Vector3 pos)
    {
        var ps = Particles(parent, name, pos, dustMat, 4f, 9f, new Vector2(0.02f, 0.045f), new Vector2(0.02f, 0.08f), 0f, Vector3.zero, 40);
        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(10f, 7f, 2.2f); // rotated -90 on X, so this is 10 wide, 7 deep, 2.2 high
        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.08f;
        noise.frequency = 0.3f;
    }

    // ---------- Craft pass: trims, joints, rivets, rail, rope (visual only, no colliders) ----------

    const string GeneratedMeshFolder = "Assets/_Project/Art/Models/Generated";

    // ---------- The bow ----------
    // The prow is one surface per side between four corners: the bow end of the hull (x ±6.6 at BowZ) from the keel
    // up to deck height, and the stem, raked forward from the keel to the top of the stem. The bow's planking, the
    // cream band and the bow waves are all placed on that same surface, so they meet it exactly.
    const float ProwKeel = -2.7f, ProwSheer = 0.7f, ProwHalf = 6.6f, DeckTop = 0.05f; // DeckTop: the KayKit plank tops
    static float BowZ => ShipLayout.Z(36.2f);
    /// <summary>The cream band down the ship's sides: from just aft of the stern to where the bow's band takes over.</summary>
    internal static (float centre, float length) HullBandZ
    {
        get
        {
            float from = (ShipLayout.DeckLength - 1f) * 0.5f - (ShipLayout.DeckLength + 1.7f) * 0.5f;
            return ((from + BandJoinZ) * 0.5f, BandJoinZ - from);
        }
    }
    static float StemZ => ShipLayout.Z(42.5f);
    const float BowDeckFrom = 76f; // the main deck's last tile row ends here; the bow's planking carries on from it
    // Where the side band hands over to the bow's band: 2 cm short of the tiles' end, so the band's end face and the
    // tiles' end face are not one plane (they fought there when both sat at z 76).
    const float BandJoinZ = BowDeckFrom - 0.02f;

    /// <summary>How far the bow's deck has risen at z (0 back at the hull's bow end, the sheer at the stem).</summary>
    static float SheerAt(float z) => z <= BowZ ? 0f : ProwSheer * Mathf.Min(1f, (z - BowZ) / (StemZ - BowZ));

    /// <summary>A point on the prow's side: u from the bow end (0) to the stem (1), v from the keel (0) to the deck (1).</summary>
    static Vector3 ProwPoint(float side, float u, float v)
    {
        var b0 = new Vector3(side * ProwHalf, ProwKeel, BowZ);
        var t0 = new Vector3(side * ProwHalf, DeckTop, BowZ);
        var b1 = new Vector3(0f, ProwKeel, StemZ - 1.2f);
        var t1 = new Vector3(0f, ProwSheer + DeckTop, StemZ);
        return Vector3.Lerp(Vector3.Lerp(b0, t0, v), Vector3.Lerp(b1, t1, v), u);
    }

    /// <summary>Which way the prow's side faces at (u, v), outward.</summary>
    static Vector3 ProwNormal(float side, float u, float v)
    {
        const float d = 0.01f;
        var du = ProwPoint(side, Mathf.Min(u + d, 1f), v) - ProwPoint(side, Mathf.Max(u - d, 0f), v);
        var dv = ProwPoint(side, u, Mathf.Min(v + d, 1f)) - ProwPoint(side, u, Mathf.Max(v - d, 0f));
        var n = Vector3.Cross(du, dv).normalized;
        return n.x * side < 0f ? -n : n;
    }

    /// <summary>The v at which the prow's side reaches height y, at u.</summary>
    static float ProwVAt(float u, float y) => Mathf.Clamp01((y - ProwKeel) / (Mathf.Lerp(DeckTop, ProwSheer + DeckTop, u) - ProwKeel));

    /// <summary>Where the prow's side crosses height y at z (u found by a few steps, since z depends on v too).</summary>
    static Vector3 ProwAtHeight(float side, float z, float y)
    {
        float u = Mathf.Clamp01((z - BowZ) / (StemZ - BowZ));
        for (int i = 0; i < 8; i++)
        {
            var p = ProwPoint(side, u, ProwVAt(u, y));
            float dz = ProwPoint(side, Mathf.Min(u + 0.01f, 1f), ProwVAt(u, y)).z - p.z;
            if (Mathf.Abs(dz) < 1e-6f) break;
            u = Mathf.Clamp01(u + (z - p.z) * 0.01f / dz);
        }
        return ProwPoint(side, u, ProwVAt(u, y));
    }

    /// <summary>
    /// The bow: the prow's hull sides, the planking, the cream band and the bulwarks. The old prow was wound inside
    /// out (sides invisible from outside: you saw through to the hull's flat front; its deck invisible from above),
    /// its planking was a copy of the whole prow lying on its sides (they flickered), and the band and bulwarks sat
    /// flat while the deck rose, leaving dark gaps.
    /// </summary>
    internal static void BuildBowHull(Transform e)
    {
        var hullM = Loaded(hull, "Ship_Hull");
        var creamM = Loaded(cream, "Ship_Cream");
        var plankM = StylizedLook.Get("KK_WoodFloor");

        Piece(e, "Prow", SaveMesh(ProwMesh(), "Prow"), hullM);
        Piece(e, "Foredeck", SaveMesh(ForedeckMesh(), "Foredeck"), plankM);
        Piece(e, "HullBand_Prow", SaveMesh(ProwBandMesh(), "ProwBand"), creamM);

        // Cream bulwarks along the V, their feet 4-5 cm into the planking (they used to float up to 6 cm above it).
        foreach (float side in new[] { -1f, 1f })
        {
            var from = new Vector3(side * (ProwHalf - 0.15f), 0.5f, BowZ);
            var to = new Vector3(side * 0.12f, ProwSheer + 0.5f, StemZ - 0.1f);
            var dir = to - from;
            Prim(PrimitiveType.Cube, "Bulwark", e, (from + to) * 0.5f, Quaternion.LookRotation(dir).eulerAngles, new Vector3(0.18f, 1f, dir.magnitude), creamM, false);
        }
    }

    /// <summary>Rebuilds the bow's three meshes into their existing assets (the objects keep pointing at them).</summary>
    internal static void RefreshBowMeshes()
    {
        SaveMesh(ProwMesh(), "Prow");
        SaveMesh(ForedeckMesh(), "Foredeck");
        SaveMesh(ProwBandMesh(), "ProwBand");
        AssetDatabase.SaveAssets();
    }

    static GameObject Piece(Transform parent, string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        go.isStatic = true;
        return go;
    }

    /// <summary>Saves a built mesh as Generated/name.asset; an existing asset is filled in place, so references keep.</summary>
    static Mesh SaveMesh(Mesh built, string name)
    {
        built.name = name;
        MovementPrototypeBuilder.EnsureFolder(GeneratedMeshFolder);
        string path = $"{GeneratedMeshFolder}/{name}.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null) { AssetDatabase.CreateAsset(built, path); return built; }
        existing.Clear();
        EditorUtility.CopySerialized(built, existing);
        existing.name = name;
        Object.DestroyImmediate(built);
        EditorUtility.SetDirty(existing);
        return existing;
    }

    /// <summary>The prow's two sides, 6 x 4 quads each, smooth-shaded, facing out; the stem is a sharp edge.</summary>
    static Mesh ProwMesh()
    {
        const int nu = 6, nv = 4;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        foreach (float side in new[] { -1f, 1f })
        {
            int start = verts.Count;
            for (int i = 0; i <= nu; i++)
            for (int j = 0; j <= nv; j++)
                verts.Add(ProwPoint(side, i / (float)nu, j / (float)nv));
            for (int i = 0; i < nu; i++)
            for (int j = 0; j < nv; j++)
            {
                int a = start + i * (nv + 1) + j, b = a + nv + 1, c = b + 1, d = a + 1;
                AddQuadFacing(verts, tris, a, b, c, d, ProwNormal(side, (i + 0.5f) / nu, (j + 0.5f) / nv));
            }
        }
        var m = new Mesh();
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    /// <summary>Two triangles a-b-c, a-c-d, wound so they face 'facing'.</summary>
    static void AddQuadFacing(List<Vector3> v, List<int> tris, int a, int b, int c, int d, Vector3 facing)
    {
        if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), facing) > 0f) tris.AddRange(new[] { a, b, c, a, c, d });
        else tris.AddRange(new[] { a, c, b, a, d, c });
    }

    /// <summary>
    /// The cream band round the bow, 35 cm deep along the top of the prow and 10 cm proud of it like the band down
    /// the ship's sides, rising with the deck to the stem, where the two sides join across its front.
    /// </summary>
    static Mesh ProwBandMesh()
    {
        const int nu = 12;
        const float depth = 0.35f, proud = 0.1f;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 facing)
        {
            int i = verts.Count;
            verts.AddRange(new[] { a, b, c, d }); // own corners per face: flat-shaded, like the box band it meets
            AddQuadFacing(verts, tris, i, i + 1, i + 2, i + 3, facing);
        }
        var edges = new Dictionary<float, (Vector3 inTop, Vector3 outTop, Vector3 outBot, Vector3 inBot, Vector3 n)[]>();
        foreach (float side in new[] { -1f, 1f })
        {
            // First a straight run along the hull's side from where the side band now ends (z 76) to the bow's
            // corner, the same depth and the same 10 cm out, so the two bands meet end to end with nothing between.
            var ring = new (Vector3, Vector3, Vector3, Vector3, Vector3)[nu + 2];
            var straight = new Vector3(side, 0f, 0f);
            {
                var inTop = new Vector3(side * ProwHalf, DeckTop, BandJoinZ);
                var inBot = new Vector3(side * ProwHalf, DeckTop - depth, BandJoinZ);
                ring[0] = (inTop, inTop + straight * proud, inBot + straight * proud, inBot, straight);
            }
            for (int i = 0; i <= nu; i++)
            {
                float u = i / (float)nu;
                var inTop = ProwPoint(side, u, 1f);
                var inBot = ProwPoint(side, u, ProwVAt(u, inTop.y - depth));
                var n = ProwNormal(side, u, 1f); n.y = 0f; n.Normalize();
                // Outer face plumb, 10 cm out from the hull's top edge; mitred at the corner where the straight run turns.
                var off = n * proud;
                if (i == 0) { var m2 = (n + straight).normalized; off = m2 * (proud / Vector3.Dot(m2, n)); }
                var outTop = inTop + off;
                var outBot = new Vector3(outTop.x, inBot.y, outTop.z);
                ring[i + 1] = (inTop, outTop, outBot, inBot, n);
            }
            edges[side] = ring;
            for (int i = 0; i < ring.Length - 1; i++)
            {
                var (aIn, aOut, aOutB, aInB, an) = ring[i];
                var (bIn, bOut, bOutB, bInB, bn) = ring[i + 1];
                Quad(aOut, bOut, bOutB, aOutB, an + bn);                // outer face
                Quad(aIn, bIn, bOut, aOut, Vector3.up);                 // top
                Quad(aInB, aOutB, bOutB, bInB, Vector3.down);           // underside
            }
            // Its aft end sits against the side band's front end. Only the top 5 cm stands above that band (whose top
            // is y 0, level with the hull; this band's top is the planking's, y 0.05), so only that strip is closed.
            {
                var (r0In, r0Out, _, _, _) = ring[0];
                Quad(new Vector3(r0In.x, 0f, BandJoinZ), new Vector3(r0Out.x, 0f, BandJoinZ), r0Out, r0In, Vector3.back);
            }
        }
        // Across the front of the stem, where the two sides' bands meet.
        var p = edges[-1f][nu + 1]; var q = edges[1f][nu + 1];
        Quad(p.outTop, q.outTop, q.outBot, p.outBot, Vector3.forward);
        { int i = verts.Count; verts.AddRange(new[] { p.inTop, q.outTop, p.outTop }); AddTriFacing(verts, tris, i, Vector3.up); }
        { int i = verts.Count; verts.AddRange(new[] { p.inBot, p.outBot, q.outBot }); AddTriFacing(verts, tris, i, Vector3.down); }
        var m = new Mesh();
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static void AddTriFacing(List<Vector3> v, List<int> tris, int i, Vector3 facing)
    {
        if (Vector3.Dot(Vector3.Cross(v[i + 1] - v[i], v[i + 2] - v[i]), facing) > 0f) tris.AddRange(new[] { i, i + 1, i + 2 });
        else tris.AddRange(new[] { i, i + 2, i + 1 });
    }

    /// <summary>
    /// The bow's planking: the main deck's own KayKit plank tile (floor_wood_large_dark, KK_WoodFloor), laid on the
    /// same 4 m grid the deck uses, cut to the V of the bow and tilted up with the sheer. Same planks, size, direction
    /// and atlas colours as the deck behind it, carried on from its last row (z 76) with no seam. Each cut tile
    /// face is clipped exactly to the hull's top edge; the prow's side and band close it from outside.
    /// </summary>
    static Mesh ForedeckMesh()
    {
        var tile = AssetDatabase.LoadAllAssetsAtPath($"{KayKit}/Dungeon/floor_wood_large_dark.fbx").OfType<Mesh>().FirstOrDefault();
        if (tile == null) throw new System.InvalidOperationException("ForedeckMesh: no floor_wood_large_dark mesh");
        var tv = tile.vertices; var tuv = tile.uv; var tt = tile.triangles;
        // The bow, seen from above: the strip that carries on from the deck, then the V to the stem.
        var region = new[]
        {
            new Vector2(-ProwHalf, BowDeckFrom), new Vector2(ProwHalf, BowDeckFrom), new Vector2(ProwHalf, BowZ),
            new Vector2(0f, StemZ), new Vector2(-ProwHalf, BowZ),
        };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (float cz = BowDeckFrom + 2f; cz - 2f < StemZ; cz += 4f)
        for (float cx = -8f; cx <= 8f; cx += 4f)
            for (int t = 0; t + 2 < tt.Length; t += 3)
            {
                var poly = new List<(Vector3 p, Vector2 uv)>();
                for (int k = 0; k < 3; k++) poly.Add((tv[tt[t + k]] + new Vector3(cx, 0f, cz), tuv[tt[t + k]]));
                for (int r = 0; r < region.Length && poly.Count >= 3; r++) poly = ClipXZ(poly, region[r], region[(r + 1) % region.Length]);
                if (poly.Count < 3) continue;
                int start = verts.Count;
                foreach (var (pt, uv) in poly) { verts.Add(new Vector3(pt.x, pt.y + SheerAt(pt.z), pt.z)); uvs.Add(uv); }
                var cross = Vector3.Cross(tv[tt[t + 1]] - tv[tt[t]], tv[tt[t + 2]] - tv[tt[t]]);
                for (int k = 1; k + 1 < poly.Count; k++)
                {
                    // Keep the tile face's own winding (a cut can't flip it; the tilt is only 6 degrees).
                    var c2 = Vector3.Cross(poly[k].p - poly[0].p, poly[k + 1].p - poly[0].p);
                    if (c2.sqrMagnitude < 1e-12f) continue;
                    if (Vector3.Dot(c2, cross) >= 0f) tris.AddRange(new[] { start, start + k, start + k + 1 });
                    else tris.AddRange(new[] { start, start + k + 1, start + k });
                }
            }
        // The short ends of the strip (x ±6.6, z 76-76.2) stand above the side band's top: close them.
        foreach (float side in new[] { -1f, 1f })
        {
            int i = verts.Count;
            var plank = new Vector2(0.913f, 0.839f);
            verts.AddRange(new[] { new Vector3(side * ProwHalf, -0.01f, BowDeckFrom), new Vector3(side * ProwHalf, DeckTop, BowDeckFrom),
                                   new Vector3(side * ProwHalf, DeckTop, BowZ), new Vector3(side * ProwHalf, -0.01f, BowZ) });
            uvs.AddRange(new[] { plank, plank, plank, plank });
            AddQuadFacing(verts, tris, i, i + 1, i + 2, i + 3, new Vector3(side, 0f, 0f));
        }
        var m = new Mesh();
        m.SetVertices(verts);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    /// <summary>One step of Sutherland-Hodgman: keeps the part of a polygon left of a to b (seen from above).</summary>
    static List<(Vector3 p, Vector2 uv)> ClipXZ(List<(Vector3 p, Vector2 uv)> poly, Vector2 a, Vector2 b)
    {
        float Side((Vector3 p, Vector2 uv) q) => (b.x - a.x) * (q.p.z - a.y) - (b.y - a.y) * (q.p.x - a.x);
        var outPoly = new List<(Vector3, Vector2)>();
        for (int i = 0; i < poly.Count; i++)
        {
            var cur = poly[i]; var nxt = poly[(i + 1) % poly.Count];
            float sc = Side(cur), sn = Side(nxt);
            if (sc >= 0f) outPoly.Add(cur);
            if ((sc >= 0f) != (sn >= 0f))
            {
                float t = sc / (sc - sn);
                outPoly.Add((Vector3.Lerp(cur.p, nxt.p, t), Vector2.Lerp(cur.uv, nxt.uv, t)));
            }
        }
        return outPoly;
    }

    static void BuildCraft(Transform p)
    {
        var c = Group(p, "Craft");
        const float hullFace = 5.47f;       // inner face of the hull walls
        const float wallTop = 4f * WallScaleY;

        // Wooden skirting where every wall meets the deck: grounds the walls and hides the seam.
        foreach (float side in new[] { -1f, 1f })
            Prim(PrimitiveType.Cube, "Skirting_Hull", c, new Vector3(hullFace * side - 0.02f * side, 0.09f, BridgeFront * 0.5f), Vector3.zero, new Vector3(0.07f, 0.16f, BridgeFront - 1f), darkWood, false);
        Prim(PrimitiveType.Cube, "Skirting_Stern", c, new Vector3(0f, 0.09f, 0.52f), Vector3.zero, new Vector3(11f, 0.16f, 0.07f), darkWood, false);
        foreach (float z in Bulkheads)
            foreach (float face in new[] { -0.52f, 0.52f })
            {
                if (z == BridgeFront && face > 0f) continue; // the bow side of the bridge front is open deck
                foreach (float side in new[] { -1f, 1f })
                    Prim(PrimitiveType.Cube, "Skirting_Bulkhead", c, new Vector3(4f * side, 0.09f, z + face), Vector3.zero, new Vector3(3.9f, 0.16f, 0.07f), darkWood, false);
            }
        foreach (float z in new[] { 10f, 14f })
            Prim(PrimitiveType.Cube, "Skirting_Store", c, new Vector3(-1.48f, 0.09f, z), Vector3.zero, new Vector3(0.07f, 0.16f, 3.9f), darkWood, false);

        // Iron joint strips where the hull plates meet, every 4 m.
        for (float z = 4f; z < BridgeFront; z += 4f)
            foreach (float side in new[] { -1f, 1f })
                Prim(PrimitiveType.Cube, "PlateJoint", c, new Vector3(hullFace * side - 0.03f * side, wallTop * 0.5f, z), Vector3.zero, new Vector3(0.08f, wallTop, 0.16f), steel, false);

        BuildWainscot(c, hullFace);

        // Rivets in rows along the bulkheads and hull, above the panelling and near the top, as one mesh.
        var rivets = new List<CombineInstance>();
        var sphere = PrimitiveMesh(PrimitiveType.Sphere);
        void Row(Vector3 from, Vector3 to, float spacing, Vector3 outward)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt(Vector3.Distance(from, to) / spacing));
            for (int i = 0; i <= n; i++)
            {
                var pos = Vector3.Lerp(from, to, i / (float)n) + outward * 0.01f;
                rivets.Add(new CombineInstance { mesh = sphere, transform = Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(0.055f, 0.055f, 0.055f)) });
            }
        }
        foreach (float y in new[] { WainscotTop + 0.18f, wallTop - 0.25f })
        {
            foreach (float side in new[] { -1f, 1f })
                Row(new Vector3(hullFace * side, y, 0.8f), new Vector3(hullFace * side, y, BridgeFront - 0.6f), 0.45f, new Vector3(-side, 0f, 0f));
            foreach (float z in Bulkheads)
            {
                if (z == BridgeFront) continue; // the bridge front has windows, no rivet rows
                foreach (float face in new[] { -0.5f, 0.5f })
                    foreach (float side in new[] { -1f, 1f })
                        Row(new Vector3(2.15f * side, y, z + face), new Vector3(5.4f * side, y, z + face), 0.45f, new Vector3(0f, 0f, Mathf.Sign(face)));
            }
        }
        CombinedMesh(c, "Rivets", rivets, brass, "Rivets");

        // Brass handrail on brackets along the wireless room and the bridge.
        foreach (float side in new[] { -1f, 1f })
        {
            Pipe(c, "Handrail", new Vector3((hullFace - 0.12f) * side, 1.0f, ShipLayout.Z(24f)), new Vector3(90f, 0f, 0f), 15f, 0.06f, brass);
            for (float z = 17f; z <= 31f; z += 2f)
                Prim(PrimitiveType.Cube, "RailBracket", c, new Vector3((hullFace - 0.06f) * side, 1.0f, ShipLayout.Z(z)), Vector3.zero, new Vector3(0.12f, 0.05f, 0.04f), brass, false);
        }

        // Coiled rope: on the bow, by the muster bell.
        var rope = ShipMat("Ship_Rope", new Color(0.66f, 0.55f, 0.38f));
        StylizedLook.Style(rope, StylizedLook.Role.Prop);
        rope.SetFloat("_Grain", 0.35f);
        rope.SetFloat("_NoiseScale", 2.5f);
        RopeCoil(c, ShipLayout.P(new Vector3(-3.6f, 0.05f, 34.6f)), 0.55f, rope);
        RopeCoil(c, ShipLayout.P(new Vector3(3.4f, 0.05f, 33.4f)), 0.45f, rope);
        RopeCoil(c, new Vector3(4.6f, 0.05f, 9.0f), 0.4f, rope);

        // A few tools left where the work happens.
        var wrench = Group(c, "Wrench");
        wrench.localPosition = new Vector3(-2.4f, 0.07f, 5.4f);
        wrench.localRotation = Quaternion.Euler(0f, 35f, 0f);
        Prim(PrimitiveType.Cube, "Handle", wrench, Vector3.zero, Vector3.zero, new Vector3(0.05f, 0.03f, 0.45f), steel, false);
        Prim(PrimitiveType.Cylinder, "Jaw", wrench, new Vector3(0f, 0f, 0.25f), Vector3.zero, new Vector3(0.12f, 0.02f, 0.12f), steel, false);
        var can = Group(c, "OilCan");
        can.localPosition = new Vector3(-4.9f, 0f, 5.1f);
        Prim(PrimitiveType.Cylinder, "Body", can, new Vector3(0f, 0.14f, 0f), Vector3.zero, new Vector3(0.22f, 0.14f, 0.22f), redPaint, false);
        Prim(PrimitiveType.Cylinder, "Spout", can, new Vector3(0.12f, 0.3f, 0f), new Vector3(0f, 0f, -50f), new Vector3(0.03f, 0.12f, 0.03f), brass, false);
    }

    const float WainscotTop = 1.0f;

    /// <summary>
    /// Dark wood panelling along the lower walls under a wooden cap rail, so KayKit's dungeon bricks read as a ship's
    /// panelled bulkheads. Boards are separate pieces with thin gaps and their own tint (vertex colour), combined into
    /// one mesh per material. Visual only: no colliders, nothing moves.
    /// </summary>
    static void BuildWainscot(Transform c, float hullFace)
    {
        var cube = PrimitiveMesh(PrimitiveType.Cube);
        var boards = new List<CombineInstance>();
        var tints = new List<Color>();
        var rails = new List<CombineInstance>();
        var rng = new System.Random(7);
        const float bottom = 0.17f, depth = 0.05f, boardWidth = 0.95f, gap = 0.03f;

        // A run of boards on an axis-aligned wall face. alongZ: the face is at x = face, else at z = face.
        // inward is +1/-1 towards the room. Boards overlapping [skipFrom, skipTo] are left out (doors).
        void Run(bool alongZ, float face, float inward, float from, float to, float skipFrom = 0f, float skipTo = 0f)
        {
            int n = Mathf.Max(1, Mathf.RoundToInt((to - from) / boardWidth));
            float w = (to - from) / n, mid = face + inward * depth * 0.5f, h = WainscotTop - bottom;
            Vector3 At(float along, float y, float off) => alongZ ? new Vector3(off, y, along) : new Vector3(along, y, off);
            Vector3 Size(float len, float height, float d) => alongZ ? new Vector3(d, height, len) : new Vector3(len, height, d);
            bool skipped(float a, float b) => skipTo > skipFrom && b > skipFrom && a < skipTo;
            for (int i = 0; i < n; i++)
            {
                float a = from + i * w + gap * 0.5f, b = from + (i + 1) * w - gap * 0.5f;
                if (skipped(a, b)) continue;
                boards.Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(At((a + b) * 0.5f, bottom + h * 0.5f, mid), Quaternion.identity, Size(b - a, h, depth)) });
                float t = 0.86f + (float)rng.NextDouble() * 0.24f;               // board to board: lighter and darker
                float warm = ((float)rng.NextDouble() - 0.5f) * 0.06f;          // and a little warmer or cooler
                tints.Add(new Color(t + warm, t, t - warm));
            }
            // Cap rail along the top, broken at the skipped stretch.
            void Rail(float a, float b)
            {
                if (b - a < 0.05f) return;
                rails.Add(new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(At((a + b) * 0.5f, WainscotTop + 0.03f, face + inward * 0.045f), Quaternion.identity, Size(b - a, 0.07f, 0.09f)) });
            }
            if (skipTo > skipFrom) { Rail(from, skipFrom); Rail(skipTo, to); }
            else Rail(from, to);
        }

        // Hull sides, both rooms' worth, stern to the bridge front.
        foreach (float side in new[] { -1f, 1f })
            Run(true, hullFace * side, -side, 0.55f, BridgeFront - 0.55f);
        // Stern, behind the boiler.
        Run(false, 0.5f, 1f, -hullFace, hullFace);
        // Bulkheads either side of each doorway, on both faces; the bridge front only on its inside.
        foreach (float z in Bulkheads)
            foreach (float face in new[] { -0.5f, 0.5f })
            {
                if (z == BridgeFront && face > 0f) continue;
                foreach (float side in new[] { -1f, 1f })
                    Run(false, z + face, Mathf.Sign(face), side < 0f ? -hullFace : 2.05f, side < 0f ? -2.05f : hullFace);
            }
        // Lifeboat store wall: corridor side has the door (z 9.5-10.8 once scaled and turned), store side is plain.
        Run(true, -1.5f, 1f, 8.5f, 15.5f, 9.35f, 10.95f);
        Run(true, -2.5f, -1f, 8.5f, 15.5f);

        var wood = ShipMat("Ship_Wainscot", new Color(0.4f, 0.25f, 0.16f));
        StylizedLook.Style(wood, StylizedLook.Role.Wood);
        wood.SetFloat("_VertexTint", 1f);
        wood.SetFloat("_WoodGrain", 0.2f);
        wood.SetVector("_GrainStretch", new Vector4(0.3f, 2.2f, 0f, 0f)); // grain runs up the boards
        wood.SetFloat("_DirtAmount", 0.45f);
        wood.SetFloat("_DirtHeight", 0.45f);
        CombinedMesh(c, "Wainscot", boards, wood, "Wainscot", tints);
        CombinedMesh(c, "WainscotRail", rails, darkWood, "WainscotRail");
    }

    /// <summary>Three stacked, slightly shrinking rings of rope, combined into one mesh.</summary>
    static void RopeCoil(Transform parent, Vector3 pos, float radius, Material mat)
    {
        var torus = TorusMesh(1f, 0.11f, 28, 8);
        var parts = new List<CombineInstance>();
        for (int i = 0; i < 3; i++)
        {
            float r = radius * (1f - i * 0.12f);
            parts.Add(new CombineInstance { mesh = torus, transform = Matrix4x4.TRS(new Vector3(0f, 0.06f + i * 0.1f, 0f), Quaternion.Euler(0f, i * 40f, 0f), new Vector3(r, r * 0.9f, r)) });
        }
        var go = CombinedMesh(parent, "RopeCoil", parts, mat, $"RopeCoil_{radius:0.00}");
        go.transform.localPosition = pos;
        var body = go.AddComponent<CapsuleCollider>(); // a low coil you step round, not through
        body.center = new Vector3(0f, 0.2f, 0f);
        body.radius = radius;
        body.height = 0.4f;
    }

    /// <param name="tints">Optional colour per part, written to the vertex colours (Port/Stylized's _VertexTint).</param>
    static GameObject CombinedMesh(Transform parent, string name, List<CombineInstance> parts, Material mat, string assetName, List<Color> tints = null)
    {
        var mesh = new Mesh { name = assetName, indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.CombineMeshes(parts.ToArray(), true, true);
        if (tints != null)
        {
            var colors = new Color[mesh.vertexCount];
            int v = 0;
            for (int i = 0; i < parts.Count; i++)
                for (int k = 0; k < parts[i].mesh.vertexCount; k++) colors[v++] = tints[i];
            mesh.colors = colors;
        }
        mesh.RecalculateBounds();
        MovementPrototypeBuilder.EnsureFolder(GeneratedMeshFolder);
        string path = $"{GeneratedMeshFolder}/{assetName}.asset";
        AssetDatabase.DeleteAsset(path);
        AssetDatabase.CreateAsset(mesh, path);
        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        go.isStatic = true;
        return go;
    }

    static Mesh PrimitiveMesh(PrimitiveType type)
    {
        var tmp = GameObject.CreatePrimitive(type);
        var mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.DestroyImmediate(tmp);
        return mesh;
    }

    static Mesh TorusMesh(float radius, float tube, int seg, int sides)
    {
        var verts = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int i = 0; i <= seg; i++)
        {
            float u = i / (float)seg * Mathf.PI * 2f;
            var ring = new Vector3(Mathf.Cos(u), 0f, Mathf.Sin(u));
            for (int j = 0; j <= sides; j++)
            {
                float v = j / (float)sides * Mathf.PI * 2f;
                var n = ring * Mathf.Cos(v) + Vector3.up * Mathf.Sin(v);
                verts.Add(ring * radius + n * tube);
                normals.Add(n);
                uvs.Add(new Vector2(i / (float)seg, j / (float)sides));
            }
        }
        int stride = sides + 1;
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < sides; j++)
            {
                int a = i * stride + j, b = a + stride;
                tris.AddRange(new[] { a, a + 1, b, b, a + 1, b + 1 });
            }
        var m = new Mesh { name = "Torus" };
        m.SetVertices(verts);
        m.SetNormals(normals);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateBounds();
        return m;
    }

    // ---------- Building blocks ----------

    static Transform Group(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    static GameObject Station(Transform parent, string name, Vector3 pos)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        // Soft gold outline while a player is in reach.
        go.AddComponent<InteractHighlight>().outlineTemplate = AssetDatabase.LoadAssetAtPath<Material>(StylizedLook.InteractOutlinePath);
        return go;
    }

    /// <summary>Big red/green light Rabib's station script switches. Starts red ("not done").</summary>
    static void StatusLight(Transform station, Vector3 localPos)
    {
        var bulb = Prim(PrimitiveType.Sphere, "StatusLight", station, localPos, Vector3.zero, Vector3.one * 0.32f, statusRed, false);
        var l = bulb.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = new Color(1f, 0.2f, 0.15f);
        l.intensity = 1.5f;
        l.range = 2.5f;
        l.shadows = LightShadows.None;
    }

    static void WorkSpot(Transform station, string name, Vector3 localPos, float yaw) => Marker(station, name, localPos, yaw);

    static void Marker(Transform parent, string name, Vector3 localPos, float yaw)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
    }

    static void Speaker(Transform parent, string name, Vector3 pos, float yaw)
    {
        var g = Group(parent, name);
        g.localPosition = pos;
        g.localRotation = Quaternion.Euler(0f, yaw, 0f);
        Prim(PrimitiveType.Cylinder, "Horn", g, new Vector3(0f, 0f, 0.15f), new Vector3(90f, 0f, 0f), new Vector3(0.35f, 0.15f, 0.35f), brass, false);
    }

    static void Room(Transform parent, string id, Vector3 center, Vector3 size)
    {
        var go = new GameObject("Room_" + id);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = center;
        var bc = go.AddComponent<BoxCollider>();
        bc.size = size;
        bc.isTrigger = true;
        go.AddComponent<RoomVolume>().roomId = id;
    }

    static Light PointLight(Transform parent, string name, Vector3 localPos, Color color, float intensity, float range)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = color;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
        return l;
    }

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 euler, Vector3 scale, Material mat, bool collider = true)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(euler);
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = mat;
        if (!collider) Object.DestroyImmediate(go.GetComponent<Collider>());
        go.isStatic = true;
        return go;
    }

    /// <summary>Places a KayKit model with a box collider fitted to its meshes.</summary>
    static GameObject Kit(Transform parent, string pack, string piece, Vector3 localPos, float yaw,
        Vector3? scale = null, bool collider = true, Material overrideMat = null)
    {
        string path = $"{KayKit}/{pack}/{piece}.fbx";
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (model == null) { Debug.LogWarning($"[ShipDeck] Missing {path}"); return new GameObject("MISSING_" + piece); }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
        go.transform.localPosition = localPos;
        go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        go.transform.localScale = scale ?? Vector3.one;
        // Every KayKit piece gets a stylized material: the override if given, else the stylized copy of its atlas.
        foreach (var r in go.GetComponentsInChildren<Renderer>())
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                mats[i] = overrideMat != null ? overrideMat : (StylizedLook.ForKayKit(mats[i]) ?? mats[i]);
            r.sharedMaterials = mats;
        }
        if (collider)
        {
            var b = LocalMeshBounds(go.transform);
            var bc = go.AddComponent<BoxCollider>();
            bc.center = b.center;
            bc.size = b.size;
        }
        foreach (var tr in go.GetComponentsInChildren<Transform>()) tr.gameObject.isStatic = true;
        return go;
    }

    static Bounds LocalMeshBounds(Transform root)
    {
        bool any = false;
        var b = new Bounds();
        foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
        {
            if (mf.sharedMesh == null) continue;
            var mb = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                var local = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                if (!any) { b = new Bounds(local, Vector3.zero); any = true; }
                else b.Encapsulate(local);
            }
        }
        return b;
    }

    // ---------- Materials ----------

    static void CreateMaterials()
    {
        var dungeonTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{KayKit}/Dungeon/dungeon_texture.png");
        // Palette: muted slate-navy plates, warm dark wood, aged brass and cream. Kept low in saturation so the lamps,
        // the fire and the status lights are what pops.
        navyWall = ShipMat("Ship_WallNavy", new Color(0.47f, 0.51f, 0.6f), dungeonTex);
        darkFloor = ShipMat("Ship_FloorSoot", new Color(0.45f, 0.43f, 0.45f), dungeonTex);
        brass = ShipMat("Ship_Brass", new Color(0.80f, 0.60f, 0.26f), null, 0.7f, 0.55f);
        coal = ShipMat("Ship_Coal", new Color(0.08f, 0.08f, 0.09f), null, 0f, 0.2f);
        cream = ShipMat("Ship_Cream", new Color(0.92f, 0.87f, 0.75f));
        darkWood = ShipMat("Ship_DarkWood", new Color(0.33f, 0.21f, 0.13f));
        steel = ShipMat("Ship_Steel", new Color(0.34f, 0.36f, 0.40f), null, 0.6f, 0.35f);
        hull = ShipMat("Ship_Hull", new Color(0.07f, 0.08f, 0.12f));
        sea = ShipMat("Ship_Sea", new Color(0.06f, 0.24f, 0.38f), null, 0f, 0.85f);
        white = ShipMat("Ship_LifeboatWhite", new Color(0.93f, 0.92f, 0.88f));
        // Emissives sit above the bloom threshold so they glow softly; the fire is kept deep orange, not white-hot.
        fire = ShipMat("Ship_FireGlow", new Color(1f, 0.35f, 0.08f), null, 0f, 0.2f, new Color(1f, 0.3f, 0.05f) * 2.4f);
        statusRed = ShipMat("Ship_StatusRed", new Color(1f, 0.15f, 0.1f), null, 0f, 0.5f, new Color(1f, 0.12f, 0.08f) * 3.5f);
        ShipMat("Ship_StatusGreen", new Color(0.2f, 1f, 0.35f), null, 0f, 0.5f, new Color(0.15f, 1f, 0.3f) * 3.5f);
        lampGlass = ShipMat("Ship_LampGlass", new Color(1f, 0.85f, 0.6f), null, 0f, 0.5f, new Color(1f, 0.72f, 0.42f) * 4.5f);
        redPaint = ShipMat("Ship_RedPaint", new Color(0.62f, 0.09f, 0.07f), null, 0f, 0.35f);
        buff = ShipMat("Ship_FunnelBuff", new Color(0.82f, 0.62f, 0.34f), null, 0f, 0.25f);
        portholeGlow = ShipMat("Ship_PortholeGlow", new Color(1f, 0.82f, 0.5f), null, 0f, 0.6f, new Color(1f, 0.7f, 0.35f) * 2.2f);

        // The sea: ripples from a generated normal map, tiled small so the sun glints break up.
        var ripples = AssetDatabase.LoadAssetAtPath<Texture2D>(RenderLookSetup.SeaNormalPath);
        sea.SetTexture("_BumpMap", ripples);
        sea.EnableKeyword("_NORMALMAP");
        sea.SetFloat("_BumpScale", 0.6f);
        sea.SetTextureScale("_BaseMap", new Vector2(70f, 70f));
        sea.SetFloat("_Smoothness", 0.92f);
        // Live water (Port/Sea): swells that stay calm round the hull and along the wake, so the foam strips sit on flat
        // water, and stream aft at the same speed as SeaScroll's ripples.
        var seaShader = Shader.Find("Port/Sea");
        if (seaShader != null)
        {
            sea.shader = seaShader;
            sea.SetVector("_HullRect", new Vector4(-6.9f, -40f, 6.9f, ShipLayout.Z(42.5f) + 2f));
            sea.SetFloat("_Flow", 4f);
            // Swells from four directions at unrelated wavelengths, so no single set of stripes reads; foam kept to
            // thin caps on the highest crests.
            sea.SetVector("_WaveA", new Vector4(1f, 0.55f, 0.15f, 31f));
            sea.SetVector("_WaveB", new Vector4(-0.65f, 1f, 0.13f, 19f));
            sea.SetVector("_WaveC", new Vector4(0.25f, -1f, 0.11f, 11.5f));
            sea.SetVector("_WaveD", new Vector4(-1f, -0.3f, 0.09f, 6.7f));
            sea.SetFloat("_Height", 0.75f);
            sea.SetFloat("_FoamAmount", 0.5f);
            sea.SetFloat("_FoamHeight", 0.82f);
        }
        else Debug.LogWarning("[ShipDeck] Port/Sea shader missing; the sea stays flat");

        smokeMat = ParticleMat("Ship_Smoke", new Color(0.12f, 0.12f, 0.13f, 0.55f));
        steamMat = ParticleMat("Ship_Steam", new Color(0.85f, 0.85f, 0.9f, 0.3f));
        emberMat = ParticleMat("Ship_Embers", new Color(1f, 0.55f, 0.2f, 1f) * 2.5f);
        dustMat = ParticleMat("Ship_Dust", new Color(1f, 0.9f, 0.75f, 0.35f));
    }

    /// <summary>A woven runner: KayKit's rug atlas swatches are flat pastel blocks that read as debug pads.</summary>
    static Material Runner(string name, Color color)
    {
        var m = ShipMat(name, color);
        StylizedLook.Style(m, StylizedLook.Role.Cloth);
        m.SetFloat("_WoodGrain", 0.22f);                         // weave streaks along the runner
        m.SetVector("_GrainStretch", new Vector4(0.6f, 9f, 0f, 0f));
        m.SetFloat("_EdgeWear", 0.1f);
        m.SetFloat("_PathWear", 0.5f);
        m.SetFloat("_PathHalfWidth", 0.9f);
        return m;
    }

    static Material ParticleMat(string name, Color tint)
    {
        string path = $"{MatFolder}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var src = AssetDatabase.LoadAssetAtPath<Material>(ParticleSource);
            mat = src != null ? new Material(src) : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", tint);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Material ShipMat(string name, Color color, Texture2D baseMap = null, float metallic = 0f, float smoothness = 0.15f, Color? emission = null)
    {
        MovementPrototypeBuilder.EnsureFolder(MatFolder);
        string path = $"{MatFolder}/{name}.mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(mat, path);
        }
        mat.SetColor("_BaseColor", color);
        if (baseMap != null) mat.SetTexture("_BaseMap", baseMap);
        mat.SetFloat("_Metallic", metallic);
        mat.SetFloat("_Smoothness", smoothness);
        if (emission.HasValue)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", emission.Value);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        }
        EditorUtility.SetDirty(mat);
        return mat;
    }

    // ---------- Checks and screenshots ----------

    /// <summary>Walks stern to bow through every doorway and renders one shot per room into Logs/ShipShot_*.png.</summary>
    public static void CheckBatch()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        ThirdPersonMover mover = null;
        AutoFollowCamera follow = null;
        PartMood mood = null;
        foreach (var r in scene.GetRootGameObjects())
        {
            if (mover == null) mover = r.GetComponentInChildren<ThirdPersonMover>();
            if (follow == null) follow = r.GetComponentInChildren<AutoFollowCamera>();
            if (mood == null) mood = r.GetComponentInChildren<PartMood>();
        }
        mover.readOwnInput = false;
        var sb = new StringBuilder("[ShipDeck checks]\n");
        bool ok = true;

        // Spawns and work spots are clear of everything except crew.
        foreach (var root in scene.GetRootGameObjects())
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            if (!t.name.StartsWith("Spawn_") && !t.name.StartsWith("WorkSpot_")) continue;
            string blockedBy = null;
            foreach (var c in Physics.OverlapCapsule(t.position + Vector3.up * 0.45f, t.position + Vector3.up * 1.4f, 0.33f, ~0, QueryTriggerInteraction.Ignore))
                if (!(c is CharacterController)) { blockedBy = c.name; break; }
            ok &= blockedBy == null;
            sb.Append($"  {(blockedBy == null ? "PASS" : "FAIL")}  {t.parent.name}/{t.name} is clear{(blockedBy == null ? "" : " (hits " + blockedBy + ")")}\n");
        }

        // Stern to bow straight through the doorways (the wheel stops you at the bridge).
        var f = MovementChecks.Sim(mover, follow, new Vector3(0f, 0.05f, 6.2f), 0f, (8f, new Vector2(0f, 1f)));
        float reached = f[f.Count - 1].pos.z;
        int inWall = 0, hiddenRun = 0, run = 0;
        foreach (var x in f)
        {
            if (x.camInWall) inWall++;
            run = x.playerHidden ? run + 1 : 0;
            hiddenRun = Mathf.Max(hiddenRun, run);
        }
        bool walkOk = reached > 27f && inWall == 0 && hiddenRun <= 5;
        ok &= walkOk;
        sb.Append($"  {(walkOk ? "PASS" : "FAIL")}  Walk stern to bridge: reached z={reached:0.0}, camera-in-wall frames {inWall}, longest hidden run {hiddenRun}\n");

        // Into the lifeboat-store side and the lever alcove, then out, to exercise the camera near walls.
        var g = MovementChecks.Sim(mover, follow, new Vector3(0f, 0.05f, 12f), 0f, (1.5f, new Vector2(1f, 0f)), (2f, new Vector2(-1f, 0f)), (1f, new Vector2(0f, 1f)));
        int gWall = 0; foreach (var x in g) if (x.camInWall) gWall++;
        ok &= gWall == 0;
        sb.Append($"  {(gWall == 0 ? "PASS" : "FAIL")}  Corridor side to side: camera-in-wall frames {gWall}\n");

        Shots(mover, follow, mood);
        sb.Append(ok ? "ALL PASSED" : "SOME CHECKS FAILED");
        System.IO.File.WriteAllText("Logs/ShipDeckChecks.txt", sb.ToString());
        Debug.Log(sb.ToString());
        EditorApplication.Exit(ok ? 0 : 1);
    }

    static void Shots(ThirdPersonMover mover, AutoFollowCamera follow, PartMood mood)
    {
        var cam = follow.GetComponent<Camera>();
        var rt = new RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        cam.aspect = 1280f / 720f;
        var idle = new Vector2(0f, 0f);
        cam.Render(); // the first headless render is garbage

        // Animators don't run in edit mode, so the crew shows its T-pose in these pictures. (Rebind/Update and
        // AnimationMode sampling both knock the hair off its head bone, so don't.)
        void Save(string name)
        {
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = null;
            System.IO.File.WriteAllBytes($"Logs/ShipShot_{name}.png", tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
        }
        void Shot(string name, Vector3 pos, float yaw, int part, string timeOfDay, params (float, Vector2)[] steps)
        {
            mood.Preview(part, mood.cycle != null ? mood.cycle.PhaseOf(timeOfDay) : 0.3f);
            MovementChecks.Sim(mover, follow, pos, yaw, steps);
            Save(name);
        }

        // One view forward over the bow through the day, then two at night.
        var bridge = new Vector3(0f, 0.05f, 25.5f);
        Shot("1_dawn", bridge, 0f, 1, "Dawn", (1.5f, idle));
        Shot("2_noon", bridge, 0f, 1, "Noon", (1.5f, idle));
        Shot("3_afternoon_partOff", bridge, 0f, 2, "Afternoon", (1.5f, idle));
        Shot("4_dusk", bridge, 0f, 1, "Dusk", (1.5f, idle));
        Shot("5_night_corridor", new Vector3(3.9f, 0.05f, 11f), 90f, 1, "Night", (1.5f, idle));
        Shot("6_night_truth", new Vector3(0f, 0.05f, 22f), 180f, 3, "Night", (1.2f, new Vector2(0f, 1f)));
        // Night in every room, to check it stays playable.
        Shot("7_night_bridge", bridge, 0f, 1, "Night", (1.5f, idle));
        Shot("8_night_boiler", new Vector3(-0.8f, 0.05f, 4.8f), 180f, 1, "Night", (1.5f, idle));
        Shot("9_night_wireless", new Vector3(-1f, 0.05f, 20f), 270f, 1, "Night", (1.5f, idle));
        Shot("10_night_lifeboats", new Vector3(1.5f, 0.05f, 11f), 270f, 1, "Night", (1.5f, idle));
        Shot("11_night_partOff", bridge, 0f, 2, "Night", (1.5f, idle));
        Shot("12_night_walk_aft", new Vector3(0f, 0.05f, 30f), 180f, 1, "Night", (1.2f, new Vector2(0f, 1f)));

        // The whole deck from Ship.unity's fixed gameplay camera (ShipSceneAssembler: 55° down, 50 m, 45° FOV).
        MovementChecks.Sim(mover, follow, new Vector3(0f, 0.05f, 12f), 0f, (0.5f, idle));
        float fov = cam.fieldOfView;
        cam.fieldOfView = 45f;
        var look = Quaternion.Euler(55f, 0f, 0f);
        cam.transform.SetPositionAndRotation(new Vector3(0f, 0f, 18f) - look * Vector3.forward * 50f, look);
        foreach (var (name, part, time) in new[] { ("13_overview_noon", 1, "Noon"), ("14_overview_night", 1, "Night"), ("15_overview_truth", 3, "Night") })
        {
            mood.Preview(part, mood.cycle != null ? mood.cycle.PhaseOf(time) : 0.3f);
            Save(name);
        }
        cam.fieldOfView = fov;
        mood.ApplyImmediate(1);

        cam.targetTexture = null;
        Object.DestroyImmediate(rt);
    }
}
