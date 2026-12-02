using UnityEngine;

/// <summary>
/// 2-person door levers (door four, lifeboat store, etc). Owner: Rabib.
/// Obeying order 9 locks the lifeboat store. While no Doors order is active, two crew holding the levers for
/// unlockSeconds reopen it. This runs on its own timer, so it never touches the order's IsDone / green light.
/// </summary>
public class Doors : Station
{
    [Tooltip("Seconds two crew must hold the levers to reopen the lifeboat store.")]
    [SerializeField] float unlockSeconds = 3f;

    float unlockProgress;
    // The pair who just obeyed order 9 are still on the levers when the lock lands. The unlock only arms once
    // the hold drops below two, so they have to let go and pull again.
    bool armed;
    bool wasLocked;

    public override StationType Type => StationType.Doors;
    protected override int RequiredHolders => 2;

    // ---------- The levers move ----------
    // Each lever (the deck's Lever_A / Lever_B) swings on its base: hauled down toward whoever's pulling it, then let
    // back up, again and again while they hold Interact, in time with their lever-pull loop (WorkAnimations.lever).

    [Header("Lever motion")]
    [Tooltip("Degrees a lever swings down toward the crew on each pull.")]
    [SerializeField] float pullAngle = 55f;
    [Tooltip("Seconds for one pull and release. Match the lever-pull animation's length (1 s).")]
    [SerializeField] float pullSeconds = 1f;
    [Tooltip("Metres from a lever within which a crew member working the Doors counts as pulling that one.")]
    [SerializeField] float leverReach = 1.6f;

    class Lever
    {
        public Transform pivot;
        public Quaternion rest;
        public float angle, phase;
        // The visual cue (mentor, incubation: "the levers go up and down but nothing shows it"): the knob glows from
        // red to green as it comes down, a lamp beside it is lit while someone's on it, and an arrow over it points
        // the way it's moving. A clunk at the bottom of each pull.
        public Material knob, lamp, arrow;
        public Transform arrowT;
        public bool bottomed;
        public bool manned;
    }

    static readonly Color KnobUp = new Color(0.85f, 0.12f, 0.08f), KnobDown = new Color(0.25f, 0.95f, 0.35f);
    static readonly Color LampOff = new Color(0.25f, 0.05f, 0.04f), LampOn = new Color(0.3f, 1f, 0.4f);
    static readonly Color ArrowDown = new Color(0.35f, 1f, 0.45f), ArrowUp = new Color(1f, 0.72f, 0.25f);

    Lever[] levers = new Lever[0];
    readonly ICrewActor[] pullers = new ICrewActor[4];

    void Start() => FindLevers();

    /// <summary>Puts each lever on a hinge at its base, so it swings from there instead of round its middle.</summary>
    void FindLevers()
    {
        var found = new System.Collections.Generic.List<Lever>();
        foreach (var name in new[] { "Lever_A", "Lever_B" })
        {
            var lever = transform.Find(name);
            if (lever == null) continue;
            // A unit cube scaled up its local Y: the base is half its height below its centre, along its own up.
            float half = lever.localScale.y * 0.5f;
            var hinge = new GameObject(name + "_Hinge").transform;
            hinge.SetParent(transform, false);
            hinge.localPosition = lever.localPosition - lever.localRotation * (Vector3.up * half);
            hinge.localRotation = lever.localRotation;
            lever.SetParent(hinge, true);
            var l = new Lever { pivot = hinge, rest = hinge.localRotation };
            BuildCue(l, lever);
            found.Add(l);
        }
        levers = found.ToArray();
    }

    /// <summary>The knob's own glow, a lamp on the bank beside the lever and an arrow over it (no colliders).</summary>
    void BuildCue(Lever l, Transform lever)
    {
        var knobR = lever.Find("Knob")?.GetComponent<Renderer>();
        Material baseMat = knobR != null ? knobR.sharedMaterial : null;
        if (knobR != null && baseMat != null)
        {
            // Swap only the first slot, so InteractHighlight's outline (if already added) stays on.
            var mats = knobR.sharedMaterials;
            mats[0] = l.knob = new Material(baseMat);
            knobR.sharedMaterials = mats;
        }

        // Lamp on top of the lever bank, toward the corridor from the lever's foot.
        var lamp = Cue(PrimitiveType.Sphere, "LeverLamp", transform, baseMat, out l.lamp);
        lamp.localPosition = new Vector3(lever.localPosition.x + 0.42f, 1.04f, lever.localPosition.z + 0.38f);
        lamp.localScale = Vector3.one * 0.13f;

        // Arrow over the lever's top, facing the corridor (where the crew pull from): two bars in a V.
        l.arrowT = new GameObject(lever.name + "_Arrow").transform;
        l.arrowT.SetParent(transform, false);
        l.arrowT.localPosition = new Vector3(lever.localPosition.x - 0.1f, ArrowY, lever.localPosition.z);
        foreach (float side in new[] { -1f, 1f })
        {
            var bar = Cue(PrimitiveType.Cube, "ArrowBar", l.arrowT, l.arrow == null ? baseMat : null, out var m);
            if (l.arrow == null) l.arrow = m;
            else { if (m != l.arrow) Destroy(m); bar.GetComponent<Renderer>().sharedMaterial = l.arrow; }
            // The V points down (-Y) at rest; it turns half over to point up.
            bar.localPosition = new Vector3(0f, 0.06f, side * 0.07f);
            bar.localRotation = Quaternion.Euler(side * 40f, 0f, 0f);
            bar.localScale = new Vector3(0.04f, 0.2f, 0.05f);
        }
        l.arrowT.gameObject.SetActive(false);
        Tint(l.knob, KnobUp, 1.2f);
        Tint(l.lamp, LampOff, 0.4f);
    }

    const float ArrowY = 2.15f;

    static Transform Cue(PrimitiveType type, string name, Transform parent, Material baseMat, out Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        var r = go.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        if (baseMat != null) { mat = new Material(baseMat); r.sharedMaterial = mat; }
        else mat = r.material; // a copy of the default material; the caller swaps in the shared one
        return go.transform;
    }

    static void Tint(Material m, Color c, float glow)
    {
        if (m == null) return;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * glow); }
    }

    void OnDestroy()
    {
        foreach (var l in levers)
        {
            if (l.knob != null) Destroy(l.knob);
            if (l.lamp != null) Destroy(l.lamp);
            if (l.arrow != null) Destroy(l.arrow);
        }
    }

    /// <summary>The knob, lamp and arrow for this lever's state this frame; a clunk when it hits the bottom.</summary>
    void ShowCue(Lever l, bool pulled, float down, float p)
    {
        Tint(l.knob, Color.Lerp(KnobUp, KnobDown, down), 1.2f + 1.6f * down);
        if (pulled != l.manned)
        {
            l.manned = pulled;
            Tint(l.lamp, pulled ? LampOn : LampOff, pulled ? 2.5f : 0.4f);
        }
        if (l.arrowT != null)
        {
            l.arrowT.gameObject.SetActive(pulled);
            if (pulled)
            {
                bool hauling = p < 0.45f;
                // Bob the way it's going: down while hauling, back up while it rides home.
                float bob = hauling ? -Mathf.SmoothStep(0f, 0.12f, p / 0.45f) : -0.12f + Mathf.SmoothStep(0f, 0.12f, (p - 0.45f) / 0.55f);
                var pos = l.arrowT.localPosition;
                pos.y = ArrowY + bob;
                l.arrowT.localPosition = pos;
                l.arrowT.localRotation = hauling ? Quaternion.identity : Quaternion.Euler(180f, 0f, 0f);
                Tint(l.arrow, hauling ? ArrowDown : ArrowUp, 2.2f);
            }
        }
        // The bottom of the stroke: one clunk per pull.
        bool atBottom = pulled && down > 0.97f;
        if (atBottom && !l.bottomed) AudioManager.Instance?.PlayLeverClunk(l.pivot.position);
        l.bottomed = atBottom || (l.bottomed && down > 0.5f);
    }

    void LateUpdate()
    {
        if (levers.Length == 0) return;
        int n = GetFreshHolders(pullers);
        foreach (var l in levers)
        {
            bool pulled = false;
            for (int i = 0; i < n; i++)
                if (pullers[i] != null && ClosestLever(pullers[i].Position) == l) { pulled = true; break; }
            float p = 0f;
            if (pulled)
            {
                l.phase += Time.deltaTime / Mathf.Max(0.2f, pullSeconds);
                // Haul down over the first 45%, ease back up over the rest.
                p = Mathf.Repeat(l.phase, 1f);
                float down = p < 0.45f ? Mathf.SmoothStep(0f, 1f, p / 0.45f) : Mathf.SmoothStep(1f, 0f, (p - 0.45f) / 0.55f);
                l.angle = down * pullAngle;
            }
            else
            {
                l.phase = 0f; // the next pull starts from the top, in step with the animation
                l.angle = Mathf.MoveTowards(l.angle, 0f, pullAngle * 3f * Time.deltaTime);
            }
            ShowCue(l, pulled, pullAngle > 0f ? l.angle / pullAngle : 0f, p);
            // The levers lean toward the corridor; pulling tips them further that way (round the bank's long axis).
            l.pivot.localRotation = l.rest * Quaternion.Euler(0f, 0f, l.angle);
        }
    }

    Lever ClosestLever(Vector3 world)
    {
        Lever best = null;
        float bestD = leverReach * leverReach;
        foreach (var l in levers)
        {
            var d = l.pivot.position - world;
            d.y = 0f;
            if (d.sqrMagnitude < bestD) { bestD = d.sqrMagnitude; best = l; }
        }
        return best;
    }

    /// <summary>True when two crew pulling the levers now would reopen the lifeboat store.</summary>
    public bool CanUnlock => RunRecord.LifeboatStoreLocked && armed && !IsBroken && !DoorsOrderActive() && BeforeIceberg();

    protected override void Update()
    {
        base.Update();
        TickUnlock();
    }

    void TickUnlock()
    {
        bool locked = RunRecord.LifeboatStoreLocked;
        if (locked != wasLocked)
        {
            wasLocked = locked;
            armed = false;
            unlockProgress = 0f;
        }
        if (!locked) return;

        if (!armed && ActiveHolders < 2)
        {
            armed = true;
            Debug.Log("[Doors] Lifeboat store locked; unlock armed. Two crew can pull the levers to reopen it.");
        }

        if (!CanUnlock || ActiveHolders < 2)
        {
            unlockProgress = 0f;
            return;
        }

        unlockProgress += Time.deltaTime;
        if (unlockProgress < unlockSeconds) return;

        RunRecord.LifeboatStoreLocked = false;
        Debug.Log("[Doors] Two crew pulled the levers: RunRecord.LifeboatStoreLocked = false (lifeboat store reopened).");
    }

    static bool DoorsOrderActive()
    {
        var od = OrderDirector.Instance;
        if (od == null) return false;
        foreach (var o in od.Active)
            if (o.Data.station == StationType.Doors || o.Data.CheckStation == StationType.Doors) return true;
        return false;
    }

    static bool BeforeIceberg()
    {
        var gm = GameManager.Instance;
        return gm == null || gm.State < GameState.Iceberg;
    }
}
