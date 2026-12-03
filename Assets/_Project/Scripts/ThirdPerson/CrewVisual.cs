using UnityEngine;

/// <summary>
/// Dresses a crew member (a player or a bot) in its seat's crew model, so Ship shows people instead of capsules.
/// Owner: Samprity. Visual only: the capsule's renderer is hidden, its collider, controller and AI are untouched.
/// Bots that already are crew models (CrewRoster spawns them from the crew prefabs) keep their own model; this only
/// gives them the animator with the work loop. The model walks and idles from how fast the actor moves, and plays
/// its work loop while a player holds Interact or a bot works a station. GameplayCameraRig adds this to everyone.
/// The work loop fits the job (WorkAnimations): shovelling coal at the Boiler (with a shovel in hand), hauling a lever
/// at the Doors, hand over hand at the Wheel, tapping the key at the Wireless, kneeling to fix anything broken, and
/// the bots' chores. It plays in the animator's "Push" state through a per-actor override, so the shared controller
/// is untouched; without the WorkAnimations asset it stays the old push.
/// </summary>
public class CrewVisual : MonoBehaviour
{
    static readonly int SpeedHash = Animator.StringToHash("Speed");
    static readonly int WorkHash = Animator.StringToHash("Push");
    static readonly int LocomotionHash = Animator.StringToHash("Locomotion");

    Animator animator;
    PlayerController player;
    BotBrain bot;
    bool driveSpeed = true;
    Vector3 lastPos;
    float speed;
    bool working;

    // The job's own work loop, swapped into the "Push" state for this actor only.
    AnimatorOverrideController overrides;
    AnimationClip pushClip, shownClip;
    Interactor interactor;
    Transform shovel;

    // How the borrowed shovel sits in the hands: the right hand high on the handle, the handle running down through the
    // left hand to the blade, so the work loop's left hand steers the blade. The grips are worked out from the finger
    // bones, so they don't depend on which way the rig's hand bones happen to point. Tune here if the grip looks off.
    public const float ShovelGripUpHandle = 1.2f; // where the right hand holds the handle, in prop units up from the blade end (top is 1.3)
    const float ShovelPalmAlong = 0.55f;      // 0 = wrist, 1 = finger knuckles: where the handle crosses the palm
    const float ShovelPalmDepth = 0.035f;     // metres out of the palm to the handle's centre (inside the fist)
    const float ShovelMinHandGap = 0.12f;     // hands closer than this (metres): fall back to the one-handed grip
    // One-handed grip (no left hand to aim at): the handle runs across the right fist.
    const bool ShovelTopTowardThumb = true;   // true: the handle's top end comes out of the thumb side, blade below
    static readonly Vector3 ShovelTwist = new Vector3(0f, 0f, 50f); // extra turn of the prop (its own axes); z tips the blade forward or back
    // Only used if the rig has no finger bones: the old hand-bone-space grip.
    static readonly Vector3 ShovelGrip = new Vector3(0f, 0.04f, 0.02f);
    static readonly Vector3 ShovelGripEuler = new Vector3(0f, 0f, -90f);

    /// <summary>Puts seat N's crew model on the actor. Does nothing if it already has one or the set is missing.</summary>
    public static CrewVisual Attach(GameObject actor, int seat, CrewVisualSet set, bool human)
    {
        if (actor == null || set == null || set.crew == null || set.crew.Length == 0) return null;
        if (actor.TryGetComponent(out CrewVisual existing)) return existing;

        // Already a crew model (a bot spawned from Crew_N): keep it, swap in the animator that has the work loop.
        var own = actor.GetComponentInChildren<Animator>();
        if (own != null && actor.GetComponentInChildren<SkinnedMeshRenderer>() != null)
        {
            var v = actor.AddComponent<CrewVisual>();
            v.animator = own;
            if (set.controller != null) own.runtimeAnimatorController = set.controller;
            own.applyRootMotion = false;
            v.player = actor.GetComponent<PlayerController>();
            v.bot = actor.GetComponent<BotBrain>();
            v.driveSpeed = actor.GetComponent<BotMover>() == null; // BotMover already feeds Speed
            v.lastPos = actor.transform.position;
            v.SetUpWorkLoop();
            return v;
        }

        var prefab = set.crew[Mathf.Abs(seat - 1) % set.crew.Length];
        if (prefab == null) return null;

        // Feet: the bottom of whatever drew the capsule, else the CharacterController's.
        float feet = 0f;
        var renderers = actor.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            feet = b.min.y - actor.transform.position.y;
        }
        else if (actor.TryGetComponent(out CharacterController cc))
            feet = cc.center.y - cc.height * 0.5f;
        foreach (var r in renderers) r.enabled = false;

        var model = Instantiate(prefab, actor.transform);
        model.name = "CrewModel";
        model.transform.localPosition = new Vector3(0f, feet, 0f);
        model.transform.localRotation = Quaternion.identity;
        foreach (var c in model.GetComponentsInChildren<Collider>()) Destroy(c);

        var visual = actor.AddComponent<CrewVisual>();
        visual.animator = model.GetComponentInChildren<Animator>();
        if (visual.animator != null)
        {
            if (set.controller != null) visual.animator.runtimeAnimatorController = set.controller;
            visual.animator.applyRootMotion = false;
            visual.animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
        }
        visual.player = actor.GetComponent<PlayerController>();
        visual.bot = actor.GetComponent<BotBrain>();
        visual.lastPos = actor.transform.position;
        visual.SetUpWorkLoop();

        // A soft ring in the seat's colour under human players, so each player finds themselves at a glance.
        if (human && set.seatRing != null)
        {
            var ring = new GameObject("SeatRing", typeof(SpriteRenderer)).GetComponent<SpriteRenderer>();
            ring.transform.SetParent(actor.transform, false);
            ring.transform.localPosition = new Vector3(0f, feet + 0.09f, 0f); // clear of the floor tiles' bevels
            ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ring.transform.localScale = Vector3.one * 0.7f;
            ring.sprite = set.seatRing;
            var c = CrewRoster.SeatColors[Mathf.Clamp(seat, 1, CrewRoster.SeatColors.Length - 1)];
            ring.color = new Color(c.r, c.g, c.b, 0.55f);
        }
        return visual;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f || animator == null) return;
        var delta = transform.position - lastPos;
        delta.y = 0f;
        lastPos = transform.position;
        speed = Mathf.Lerp(speed, delta.magnitude / dt, 1f - Mathf.Exp(-dt * 12f));
        if (driveSpeed) animator.SetFloat(SpeedHash, speed < 0.08f ? 0f : speed, 0.08f, dt);

        // Holding Interact (or a bot working a station) while standing still: put your back into it.
        // A player only works when there's a station to work: E also talks to the Captain, reads clues and the chart,
        // and picks things up, and those shouldn't play a work loop (playtest: "everything plays the push").
        bool playerWorks = player != null && player.InteractHeld && interactor != null && interactor.NearestStation != null
                           && !CaptainTalk.IsOpen && !ClueCloseUp.IsOpen && !ChartView.IsOpen;
        bool work = (playerWorks || (bot != null && (bot.IsWorking || BotChores.IsDoingChore(bot)))) && speed < 0.3f;
        // The loop that fits the job; a different job while already working (a station broke) switches over.
        bool newJob = work && ShowWorkLoop(WorkClip());
        ShowShovel(work && shownClip != null && shownClip == WorkAnimations.Load()?.shovel);
        if (work && working && newJob)
        {
            // Already in the work state: crossfading to it again would be ignored, so restart it on the new loop.
            if (animator.HasState(0, WorkHash)) animator.Play(WorkHash, 0, 0f);
            return;
        }
        if (work == working) return;
        working = work;
        if (animator.HasState(0, work ? WorkHash : LocomotionHash))
            animator.CrossFadeInFixedTime(work ? WorkHash : LocomotionHash, 0.2f);
    }

    void LateUpdate()
    {
        // The handle runs between the two hands, which move apart and together through the loop: re-aim it every
        // frame, after the animator has posed the hands.
        if (shovel != null && shovel.gameObject.activeSelf && shovelSource != null)
            PlaceShovel(shovel, animator, shovelSource.transform.lossyScale);
    }

    void OnDestroy()
    {
        if (shovel != null) Destroy(shovel.gameObject);
    }

    // ---------- The job's work loop ----------

    void SetUpWorkLoop()
    {
        interactor = GetComponent<Interactor>();
        if (animator == null || animator.runtimeAnimatorController == null || WorkAnimations.Load() == null) return;
        // Named after the controller it wraps, so it still reads as "CrewCinematic" (BotChecks, the Inspector).
        overrides = new AnimatorOverrideController(animator.runtimeAnimatorController) { name = animator.runtimeAnimatorController.name };
        foreach (var clip in overrides.animationClips)
            if (clip != null && clip.name.EndsWith("Push_Loop")) { pushClip = clip; break; }
        if (pushClip == null) { overrides = null; return; }
        animator.runtimeAnimatorController = overrides;
        shownClip = pushClip;
    }

    /// <summary>What this actor is working on right now, as a clip; null leaves the push.</summary>
    AnimationClip WorkClip()
    {
        var set = WorkAnimations.Load();
        if (set == null) return null;
        if (player != null) return set.For(interactor != null ? interactor.NearestStation as Station : null) ?? set.tap;
        if (bot != null)
        {
            if (bot.WorkingAt != null) return set.For(bot.WorkingAt);
            var spot = BotChores.SpotOf(bot);
            if (spot != null) return set.ForChore(spot.name);
        }
        return set.tap;
    }

    /// <summary>Puts clip in the work state. True when it changed (the state then restarts on the new loop).</summary>
    bool ShowWorkLoop(AnimationClip clip)
    {
        if (overrides == null) return false;
        if (clip == null) clip = pushClip;
        if (clip == shownClip) return false;
        overrides[pushClip] = clip;
        shownClip = clip;
        return true;
    }

    /// <summary>At the coal: one of the boiler room's shovels, copied into the right hand while they work.</summary>
    void ShowShovel(bool show)
    {
        if (!show)
        {
            if (shovel != null) shovel.gameObject.SetActive(false);
            return;
        }
        if (shovel == null)
        {
            var hand = animator.isHuman ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
            var source = hand != null ? FindShovel() : null;
            if (source == null) return;
            shovel = Instantiate(source).transform;
            shovel.name = "HeldShovel";
            foreach (var c in shovel.GetComponentsInChildren<Collider>()) Destroy(c);
            PlaceShovel(shovel, animator, source.transform.lossyScale);
        }
        shovel.gameObject.SetActive(true);
    }

    /// <summary>
    /// Puts a shovel prop in the hands (also used by WorkAnimationsPreview, so the preview shows the real grip): the
    /// right hand high on the handle, the handle aimed down through the left hand. Placed in world space and parented
    /// to the right hand, so a scaled rig (bones in centimetres) can't shrink or blow it up.
    /// </summary>
    public static void PlaceShovel(Transform shovel, Animator animator, Vector3 worldScale)
    {
        var hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (hand == null) return;

        Quaternion rot;
        if (PalmGrip(animator, true, out var grip, out var across, out var palmOut))
        {
            if (PalmGrip(animator, false, out var leftGrip, out _, out _) && (grip - leftGrip).magnitude > ShovelMinHandGap)
            {
                // Two hands: the handle runs from the left fist up to the right one. The blade lies flat to the floor
                // as far as the handle's slope allows (its face toward up, leaning the way the body faces).
                var up = (grip - leftGrip).normalized;
                var face = Vector3.ProjectOnPlane(animator.transform.up + animator.transform.forward * 0.25f, up);
                rot = Quaternion.LookRotation(face, up);
            }
            else
            {
                // One hand: the handle runs across the fist; the blade's face looks the way the palm does.
                var up = ShovelTopTowardThumb ? across : -across;
                rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(palmOut, up), up) * Quaternion.Euler(ShovelTwist);
            }
        }
        else
        {
            rot = hand.rotation * Quaternion.Euler(ShovelGripEuler);
            grip = hand.position + hand.rotation * ShovelGrip;
        }

        // The prop's origin is the blade end; slide it (in its own scaled units) so the grip point is on the handle.
        var pos = grip - rot * new Vector3(0f, ShovelGripUpHandle * worldScale.y, 0f);
        if (shovel.parent != hand)
        {
            shovel.SetParent(null, true);
            shovel.localScale = worldScale;
            shovel.SetParent(hand, true);
        }
        shovel.SetPositionAndRotation(pos, rot);
    }

    /// <summary>
    /// Where a fist holds a handle: the hand's own frame from its bones, fingers (wrist -> knuckles), across (little
    /// finger -> index) and out of the palm. False if the rig has no finger bones.
    /// </summary>
    static bool PalmGrip(Animator animator, bool right, out Vector3 grip, out Vector3 across, out Vector3 palmOut)
    {
        grip = across = palmOut = Vector3.zero;
        var hand = animator.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
        var index = animator.GetBoneTransform(right ? HumanBodyBones.RightIndexProximal : HumanBodyBones.LeftIndexProximal);
        var middle = animator.GetBoneTransform(right ? HumanBodyBones.RightMiddleProximal : HumanBodyBones.LeftMiddleProximal) ?? index;
        var little = animator.GetBoneTransform(right ? HumanBodyBones.RightLittleProximal : HumanBodyBones.LeftLittleProximal)
                     ?? animator.GetBoneTransform(right ? HumanBodyBones.RightRingProximal : HumanBodyBones.LeftRingProximal);
        if (hand == null || index == null || middle == null || little == null || index == little) return false;
        var fingers = middle.position - hand.position;
        across = (index.position - little.position).normalized;
        // A right hand's fingers x across points out of the palm; a left hand is the mirror image.
        palmOut = (right ? Vector3.Cross(fingers, across) : Vector3.Cross(across, fingers)).normalized;
        grip = hand.position + fingers * ShovelPalmAlong + palmOut * ShovelPalmDepth;
        return true;
    }

    static GameObject shovelSource;

    /// <summary>The deck's own shovel prop (ShipDeckBuilder leans two in the boiler room).</summary>
    static GameObject FindShovel()
    {
        if (shovelSource != null) return shovelSource;
        foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
            if (t.name == "Shovel" && t.GetComponentInChildren<Renderer>() != null) { shovelSource = t.gameObject; break; }
        return shovelSource;
    }
}
