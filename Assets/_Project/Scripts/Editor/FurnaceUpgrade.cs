using UnityEditor;
using UnityEngine;

/// <summary>
/// Puts the real 3D furnace (ShipDeckBuilder.BuildFurnace) into the saved ShipDeck prefab in place of the old flat
/// glowing panel, without rebuilding the whole deck (which would mean re-running Assemble Ship Scene and the opening).
/// Runs by itself once when Unity opens the project and finds the old furnace; also on the menu.
///   Port > Samprity > Upgrade Boiler Furnace
/// Ship.unity and MainMenu.unity use the prefab, so both pick it up. Owner: Samprity.
/// </summary>
public static class FurnaceUpgrade
{
    const string StationPath = "Stations/Station_Boiler";

    [InitializeOnLoadMethod]
    static void AutoRun()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ShipDeckBuilder.PrefabPath);
            var station = prefab != null ? prefab.transform.Find(StationPath) : null;
            // No furnace yet, or an older version: the current one has double doors and a mouth fitted to Rabib's
            // shovel throw (wider, front at z 0.7).
            if (station != null && station.Find("Furnace/FireDoor_L") == null) Upgrade();
        };
    }

    [MenuItem("Port/Samprity/Upgrade Boiler Furnace")]
    public static void Upgrade()
    {
        var root = PrefabUtility.LoadPrefabContents(ShipDeckBuilder.PrefabPath);
        try
        {
            var station = root.transform.Find(StationPath);
            if (station == null) { Debug.LogError($"[Furnace] No {StationPath} in {ShipDeckBuilder.PrefabPath}"); return; }

            // Take out the old panel furnace (and any furnace from an earlier upgrade), then build the new one.
            for (int i = station.childCount - 1; i >= 0; i--)
            {
                var c = station.GetChild(i);
                bool old = c.name == "Furnace" || c.name.StartsWith("GrateBar_");
                foreach (var n in ShipDeckBuilder.OldFurnaceParts) old |= c.name == n;
                if (old) Object.DestroyImmediate(c.gameObject);
            }
            ShipDeckBuilder.BuildFurnace(station);

            PrefabUtility.SaveAsPrefabAsset(root, ShipDeckBuilder.PrefabPath);
            AssetDatabase.SaveAssets();
            Debug.Log("[Furnace] The boiler now has a real 3D furnace (ShipDeck prefab updated; Ship and MainMenu use it).");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
