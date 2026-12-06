using UnityEditor;
using UnityEngine;

/// <summary>
/// Moves the three kinds of part that lay flush on another part's face, and so flickered, in the saved ShipDeck prefab,
/// without rebuilding the deck (ShipDeckBuilder now builds them this way too). Found by OverlapScan.
///   Cabin floors: 1 cm narrower each side, edge inside the fascia and outer wall (was a dashed line along the hull).
///   Cabin window frames: 1.5 cm out from the wall, behind the glass (popped in and out).
///   Gable window rims: 1.5 cm out from the gable, behind the glass.
///   The bow: rebuilt by ShipDeckBuilder.BuildBowHull (sides facing out, planking from the deck's own plank tile, band
///   and bulwarks following the deck's rise) and its bow waves along the real waterline.
/// Sets the positions outright, so running it twice changes nothing. Ship.unity and MainMenu.unity use the prefab.
///   Port > Samprity > Fix Flickering Overlaps
///   Unity.exe -batchmode -projectPath . -executeMethod OverlapFix.RunBatch   (exits by itself)
/// </summary>
public static class OverlapFix
{
    public static void RunBatch()
    {
        bool ok = true;
        try { Run(); }
        catch (System.Exception ex) { Debug.LogError("[OverlapFix] " + ex); ok = false; }
        if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
    }

    [MenuItem("Port/Samprity/Fix Flickering Overlaps")]
    public static void Run()
    {
        var root = PrefabUtility.LoadPrefabContents(ShipDeckBuilder.PrefabPath);
        try
        {
            int floors = 0, frames = 0, rims = 0, moved = 0;
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var parent = t.parent;
                if (parent == null) continue;
                if (t.name == "Floor" && parent.name.StartsWith("Cabins"))
                {
                    floors++;
                    moved += Set(t, t.localPosition, new Vector3(ShipDeckBuilder.CabinFloorHalfW * 2f, t.localScale.y, t.localScale.z));
                }
                else if (t.name == "WindowFrame" && parent.name.StartsWith("Cabins"))
                {
                    frames++;
                    var p = t.localPosition;
                    moved += Set(t, new Vector3(Mathf.Sign(p.x) * ShipDeckBuilder.WindowFrameX, p.y, p.z), t.localScale);
                }
                else if (t.name == "GableWindowRim")
                {
                    // Out from the gable it belongs to: the nearest one along z.
                    Transform gable = null;
                    foreach (Transform s in parent)
                        if (s.name == "Gable" && (gable == null || Mathf.Abs(s.localPosition.z - t.localPosition.z) < Mathf.Abs(gable.localPosition.z - t.localPosition.z)))
                            gable = s;
                    if (gable == null) continue;
                    rims++;
                    var p = t.localPosition;
                    float z = gable.localPosition.z + Mathf.Sign(p.z - gable.localPosition.z) * ShipDeckBuilder.GableRimOut;
                    moved += Set(t, new Vector3(p.x, p.y, z), t.localScale);
                }
            }
            // The bow, second pass: rebuilt from ShipDeckBuilder.BuildBowHull (prow sides facing out, planking from the
            // deck's own plank tile, a cream band and bulwarks that follow the rising deck) and bow waves along the
            // prow's real waterline. Old bow: a prow mesh of 5 faces. Only these parts are replaced.
            var exterior = root.transform.Find("Hull/Exterior");
            var prow = exterior != null ? exterior.Find("Prow")?.GetComponent<MeshFilter>() : null;
            bool bow = false;
            if (exterior != null && prow != null && (prow.sharedMesh == null || prow.sharedMesh.triangles.Length / 3 < 20))
            {
                for (int i = exterior.childCount - 1; i >= 0; i--)
                {
                    var c = exterior.GetChild(i);
                    if (c.name == "Prow" || c.name == "Foredeck" || c.name == "Bulwark" || c.name == "HullBand_Prow") Object.DestroyImmediate(c.gameObject);
                }
                ShipDeckBuilder.BuildBowHull(exterior);
                var wake = exterior.Find("Wake");
                if (wake != null)
                {
                    for (int i = wake.childCount - 1; i >= 0; i--)
                        if (wake.GetChild(i).name.StartsWith("BowWave_")) Object.DestroyImmediate(wake.GetChild(i).gameObject);
                    ShipDeckBuilder.BuildBowWaves(wake);
                }
                moved++;
                bow = true;
            }
            // The side band ends where the bow's planking starts, and the bow's meshes are rebuilt in place (same
            // assets), so the bow band runs back to meet it with no step or gap.
            var band = root.transform.Find("Hull/HullBand");
            if (band != null)
            {
                var (centre, length) = ShipDeckBuilder.HullBandZ;
                var bp = band.localPosition; var bs = band.localScale;
                moved += Set(band, new Vector3(bp.x, bp.y, centre), new Vector3(bs.x, bs.y, length));
            }
            if (exterior != null && !bow) ShipDeckBuilder.RefreshBowMeshes();
            // Undo an experiment: the bow's planking casts shadows like the deck it carries on from.
            var deckR = exterior != null ? exterior.Find("Foredeck")?.GetComponent<MeshRenderer>() : null;
            if (deckR != null && deckR.shadowCastingMode != UnityEngine.Rendering.ShadowCastingMode.On)
            {
                deckR.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                moved++;
            }
            if (moved > 0)
            {
                PrefabUtility.SaveAsPrefabAsset(root, ShipDeckBuilder.PrefabPath);
                AssetDatabase.SaveAssets();
            }
            Debug.Log($"[OverlapFix] {floors} cabin floors, {frames} window frames, {rims} gable rims found; bow {(bow ? "rebuilt" : exterior == null || prow == null ? "NOT FOUND" : "already rebuilt")}; {moved} changed" +
                      (moved > 0 ? " (ShipDeck prefab saved)" : " (already fixed, nothing saved)"));
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    static int Set(Transform t, Vector3 pos, Vector3 scale)
    {
        if ((t.localPosition - pos).sqrMagnitude < 1e-10f && (t.localScale - scale).sqrMagnitude < 1e-10f) return 0;
        t.localPosition = pos;
        t.localScale = scale;
        return 1;
    }
}
