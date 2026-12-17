using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Part of the ship you see from outside that never blocks the view: while a player stands under it, or it sits
/// between a player and the camera, or the camera is over it, it hides. Hidden parts always
/// keep their shadow: they used to go completely (keepShadow off: the upper cabins and the top deck), and each time the
/// camera moved under or away from one, the sun came in or went out on the floor below (mentor: "there's a light behind
/// Arthur, then there isn't"). Bounds are in the ship's local X/Z, widened by margin. Built by ShipDeckBuilder. Owner: Anadi.
/// </summary>
public class RoofFade : MonoBehaviour
{
    public Vector2 roomMin, roomMax;
    [Tooltip("Metres of slack round the bounds (doorway flicker, or opening up the neighbouring bays too).")]
    public float margin = 0.6f;
    [Tooltip("No longer used: hidden parts always keep their shadow, or the light below them jumps. Kept for the prefab.")]
    public bool keepShadow = true;
    [Tooltip("A camera higher than this above the ship (the opening's aerial shots) sees the whole thing.")]
    public float cameraAbove = 14f;

    /// <summary>(Samprity) Roofs stay put while this is on: the opening's camera flies through the rooms, and a roof
    /// vanishing over it showed the cabins above. OpeningDirector sets it for the intro only.</summary>
    public static bool Suspended;

    /// <summary>The floor this part stands on, ship-local Y (UpperDecksOpen sets it). Once someone is up there, a
    /// floor you are standing on, or one over a camera below it, stays drawn. Infinity: the old behaviour.</summary>
    [System.NonSerialized] public float standY = float.PositiveInfinity;

    /// <summary>Picks up parts added at runtime (UpperDecksOpen's stairs and slabs).</summary>
    public void Refresh()
    {
        if (hidden) SetHidden(false); // remember how each part really looks, not how it hides
        Gather();
    }

    void Gather()
    {
        renderers = GetComponentsInChildren<Renderer>(true);
        shadows = new ShadowCastingMode[renderers.Length];
        shown = new bool[renderers.Length];
        for (int i = 0; i < renderers.Length; i++) { shadows[i] = renderers[i].shadowCastingMode; shown[i] = renderers[i].enabled; }
    }

    Renderer[] renderers;
    ShadowCastingMode[] shadows; // how each part casts when it's drawn
    bool[] shown;                // parts other scripts switched off stay off
    Transform ship;
    bool hidden;

    void Awake()
    {
        Gather();
        var mood = GetComponentInParent<PartMood>();
        ship = mood != null ? mood.transform : transform.root; // the ShipDeck root, whatever the scene parents it under
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        bool useCam = cam != null && Local(cam.transform.position).y < cameraAbove;
        Vector3 camLocal = useCam ? Local(cam.transform.position) : Vector3.zero;

        // The follow camera now stays under the ceiling indoors (ShipCeiling). From there the cabin floor over it is the
        // ceiling you see, and it hides everything above, so nothing needs to go. Hiding it anyway (as when the camera
        // looked down from over the ship) left a hole overhead you could see the cabins and the sky through (mentor:
        // "sometimes I can see through the roof, the floor above shows").
        bool stay = Suspended || (useCam && UnderCeiling(camLocal));
        bool hide;
        if (!float.IsInfinity(standY) && SomeoneUpstairs(out bool onOrAbove))
            // Someone walks the floors over the deck (UpperDecksOpen): never hide the floor they stand on (or one below
            // it), and nothing over a camera that is itself below this floor; otherwise as before.
            hide = !Suspended && !onOrAbove && (useCam
                ? camLocal.y > standY - 0.1f && (Over(camLocal, camLocal) || AnyCovers(true, camLocal))
                : AnyCovers(false, camLocal));
        else
        {
            hide = !stay && useCam && Over(camLocal, camLocal);
            if (!hide && !stay) hide = AnyCovers(useCam, camLocal);
        }
        if (hide != hidden) SetHidden(hide);
    }

    void SetHidden(bool hide)
    {
        hidden = hide;
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (r == null || !shown[i]) continue;
            if (shadows[i] == ShadowCastingMode.Off) r.enabled = !hide; // it never shaded anything: just gone
            else r.shadowCastingMode = hide ? ShadowCastingMode.ShadowsOnly : shadows[i];
        }
    }

    bool AnyCovers(bool useCam, Vector3 camLocal)
    {
        foreach (var c in CrewRegistry.All)
            if (!c.IsBot && Covers(Local(c.Position), useCam, camLocal)) return true;
        foreach (var m in ThirdPersonMover.All)
            if (m != null && Covers(Local(m.transform.position), useCam, camLocal)) return true;
        return false;
    }

    /// <summary>Whether any player is up off the deck, and whether one stands on this floor or higher.</summary>
    bool SomeoneUpstairs(out bool onOrAbove)
    {
        bool any = false;
        onOrAbove = false;
        foreach (var c in CrewRegistry.All)
            if (!c.IsBot) Check(Local(c.Position), ref any, ref onOrAbove);
        foreach (var m in ThirdPersonMover.All)
            if (m != null) Check(Local(m.transform.position), ref any, ref onOrAbove);
        return any;
    }

    void Check(Vector3 p, ref bool any, ref bool onOrAbove)
    {
        if (p.y > 2f) any = true;
        if (p.y > standY - 0.4f) onOrAbove = true;
    }

    /// <summary>The camera is inside the superstructure's footprint and below its ceiling (ship-local).</summary>
    static bool UnderCeiling(Vector3 cam) =>
        cam.y < ShipCeiling.CeilingY && Mathf.Abs(cam.x) < ShipCeiling.HalfWidth &&
        cam.z > ShipCeiling.FromZ && cam.z < ShipCeiling.ToZ;

    /// <summary>Over the player, or anywhere on the line from the player to the camera.</summary>
    bool Covers(Vector3 player, bool useCam, Vector3 cam) => useCam ? Over(player, cam) : Over(player, player);

    bool Over(Vector3 a, Vector3 b)
    {
        float zMin = Mathf.Min(a.z, b.z), zMax = Mathf.Max(a.z, b.z);
        float xMin = Mathf.Min(a.x, b.x), xMax = Mathf.Max(a.x, b.x);
        return zMax > roomMin.y - margin && zMin < roomMax.y + margin && xMax > roomMin.x - margin && xMin < roomMax.x + margin;
    }

    Vector3 Local(Vector3 world) => ship.InverseTransformPoint(world);
}
