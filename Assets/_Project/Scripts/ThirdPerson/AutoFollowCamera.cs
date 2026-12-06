using UnityEngine;

/// <summary>
/// Third-person follow camera. With mouseLook on (the default), the mouse turns it round the character and tilts it,
/// smoothed; a gamepad's right stick does the same, and the cursor is locked while playing. With mouseLook off it
/// swings itself behind the character as before. Owner: Samprity (mouse look: Anadi).
/// Put it on the Camera. It runs in LateUpdate, after the mover has moved.
///
/// Tuning cheat sheet (all live in Play mode):
///   distance / height  where the camera sits behind and above the focus point
///   pitch              how far it looks down; lower than the arm's angle puts the character in the lower half of the screen
///   rotationSmoothTime how lazily it swings round after a turn (bigger = lazier)
///   recenterSpeed      the fastest it may swing, in degrees per second
/// </summary>
[DisallowMultipleComponent]
public class AutoFollowCamera : MonoBehaviour
{
    [Header("Target")]
    public Transform target;
    [Tooltip("Optional. Lets the camera know when the character is moving and which way it faces.")]
    public ThirdPersonMover mover;
    [Tooltip("Point on the character the camera orbits around, in metres above its feet.")]
    public float focusHeight = 1.0f;

    [Header("Framing")]
    [Tooltip("Metres behind the focus point.")]
    [Min(0.5f)] public float distance = 4.8f;
    [Tooltip("Metres above the focus point.")]
    public float height = 2.2f;
    [Tooltip("Degrees the camera looks down.")]
    [Range(0f, 89f)] public float pitch = 22f;
    [Tooltip("Vertical field of view. 0 leaves the Camera's own value alone.")]
    [Range(0f, 100f)] public float fieldOfView = 45f;

    [Header("Follow")]
    [Tooltip("Seconds to catch up with the character's position. Small = tight, big = floaty.")]
    [Range(0f, 1f)] public float followSmoothTime = 0.16f;

    [Header("Automatic rotation")]
    [Tooltip("Seconds to swing behind the character after it turns. Bigger = lazier.")]
    [Range(0.01f, 3f)] public float rotationSmoothTime = 0.55f;
    [Tooltip("Fastest the camera may swing round, in degrees per second.")]
    [Min(1f)] public float recenterSpeed = 160f;
    [Tooltip("Keep settling behind the character after it stops. Off = the camera coasts to a stop where it is.")]
    public bool recenterWhenIdle = true;

    [Header("Mouse look")]
    [Tooltip("The mouse (or right stick) turns the camera; it no longer swings behind the character by itself.")]
    public bool mouseLook = true;
    [Tooltip("Degrees per pixel of mouse movement at the middle Camera turn setting.")]
    [Min(0.01f)] public float mouseSensitivity = 0.14f;
    [Tooltip("Degrees per second at full right-stick deflection.")]
    [Min(1f)] public float stickSpeed = 160f;
    [Tooltip("Seconds the turn takes to catch up with the mouse. Small = snappy, big = floaty.")]
    [Range(0f, 0.3f)] public float lookSmoothTime = 0.08f;
    [Tooltip("How far the mouse may tilt the view up or down from the framing pitch, in degrees.")]
    public Vector2 pitchRange = new Vector2(-14f, 30f);

    [Header("Collision")]
    [Tooltip("Layers that block the camera (walls, machinery). The character's own colliders are always ignored.")]
    public LayerMask collisionMask = ~0;
    [Tooltip("Comfort zone round the camera. Walls entering it ease the camera in.")]
    [Range(0.05f, 1f)] public float collisionRadius = 0.32f;
    [Tooltip("Hard limit round the camera, about the size of its near plane. Walls entering it push the camera in at once.")]
    [Range(0.05f, 0.5f)] public float hardRadius = 0.22f;
    [Tooltip("Gap kept between the camera and whatever blocked it.")]
    [Range(0f, 1f)] public float collisionPadding = 0.15f;
    [Tooltip("Closest the camera may get to the focus point.")]
    [Min(0.1f)] public float minDistance = 1.5f; // closer and a high camera ends up inside the hat (playtest)
    [Tooltip("Closest the lens may come when a wall is nearer than minDistance. A wall always wins over minDistance: " +
             "holding the camera out at minDistance put the lens inside or behind the wall, and you saw through it " +
             "(mentor: \"sometimes I can see through the roof, the floor above shows\").")]
    [Min(0.05f)] public float closestLens = 0.3f;
    [Tooltip("Closer than this (backed into a wall), your own character hides, keeping its shadow, so the view isn't " +
             "the inside of its head; the camera then looks ahead instead of down at the focus.")]
    [Min(0f)] public float hideCharacterBelow = 0.9f;
    [Tooltip("Seconds to ease in when a wall enters the comfort zone.")]
    [Range(0.01f, 1f)] public float pullInSmoothTime = 0.2f;
    [Tooltip("Seconds to ease back out once the wall is gone.")]
    [Range(0.01f, 2f)] public float returnSmoothTime = 0.9f;
    [Tooltip("Other crew members (CharacterControllers) never push the camera in.")]
    public bool ignoreOtherCrew = true;

    [Header("Rise over walls")]
    [Tooltip("When a wall is right behind the character, the camera may rise this many degrees to look over it " +
             "instead of pushing in to the back of the head. Ship rooms have open tops, so this usually works. 0 = off.")]
    [Range(0f, 60f)] public float maxLift = 30f; // 60 swung it overhead under the bridge roof (playtest)
    [Tooltip("Seconds to rise or settle back down.")]
    [Range(0.01f, 2f)] public float liftSmoothTime = 0.5f;

    [Header("Steadiness")]
    [Tooltip("Seconds the way back must stay clear before the camera eases back out (or lowers). Stops it pumping in " +
             "and out, or up and down, as a wall edge flickers in and out of reach.")]
    [Range(0f, 2f)] public float settleDelay = 0.45f;
    [Tooltip("Fastest the camera may slide in or out along its arm, in metres per second.")]
    [Min(0.5f)] public float maxArmSpeed = 4f;

    readonly RaycastHit[] hits = new RaycastHit[16];
    float armGoal, liftGoal, armClearSince = -1f, liftLowerSince = -1f, clock; // clock: own time, so fixed-dt tests work too
    Vector3 focus, focusVelocity;
    float yaw, yawVelocity;
    float arm, armVelocity;
    float lift, liftVelocity;
    int turnSign;
    bool initialised;
    float lookYaw, lookPitch, tilt, tiltVelocity;

    /// <summary>True while the player steers the camera themselves; the mover then reads the live camera facing.</summary>
    public bool PlayerSteers => mouseLook;

    /// <summary>The camera's facing around Y, 0-360. The mover measures W/A/S/D against this.</summary>
    public float Yaw => Mathf.Repeat(yaw, 360f);
    /// <summary>Current camera arm length; shorter than the full arm when a wall pushed it in.</summary>
    public float CurrentArm => arm;
    public float FullArm => new Vector2(distance, height).magnitude;

    void Start()
    {
        if (mover == null && target != null) mover = target.GetComponent<ThirdPersonMover>();
        if (target == null && mover != null) target = mover.transform;
        ApplyFieldOfView();
        SnapToTarget();
    }

    void OnValidate() => ApplyFieldOfView();

    void ApplyFieldOfView()
    {
        if (fieldOfView > 0f && TryGetComponent(out Camera cam)) cam.fieldOfView = fieldOfView;
    }

    void LateUpdate() => Tick(Time.deltaTime);

    /// <summary>Jump straight behind the target with no smoothing. Use after teleporting the character.</summary>
    public void SnapToTarget()
    {
        if (target == null) return;
        focus = FocusPoint();
        focusVelocity = Vector3.zero;
        yaw = TargetYaw();
        yawVelocity = 0f;
        lookYaw = yaw;
        lookPitch = tilt = tiltVelocity = 0f;
        turnSign = 0;
        arm = FullArm;
        armVelocity = 0f;
        lift = liftVelocity = 0f;
        armGoal = arm; liftGoal = 0f; armClearSince = liftLowerSince = -1f;
        initialised = true;
        Tick(0f);
    }

    /// <summary>One camera step. LateUpdate calls this; tests call it directly with a fixed dt.</summary>
    public void Tick(float dt)
    {
        if (target == null) return;
        if (!initialised) { SnapToTarget(); return; }

        if (dt > 0f)
        {
            clock += dt;
            focus = followSmoothTime > 0f
                ? Vector3.SmoothDamp(focus, FocusPoint(), ref focusVelocity, followSmoothTime, Mathf.Infinity, dt)
                : FocusPoint();
            UpdateYaw(dt);
        }

        float fullArm = FullArm;
        if (dt > 0f && maxLift > 0f)
        {
            // Rise at once (a wall is in the way), but only come back down once the lower angle has stayed clear.
            float want = ChooseLift(fullArm);
            if (want >= liftGoal) { liftGoal = want; liftLowerSince = -1f; }
            else if (liftLowerSince < 0f) liftLowerSince = clock;
            else if (clock - liftLowerSince >= settleDelay) { liftGoal = want; liftLowerSince = -1f; }
            lift = Mathf.SmoothDamp(lift, liftGoal, ref liftVelocity, liftSmoothTime, 90f, dt);
        }
        Vector3 armDir = ArmDirection(lift);

        // Two casts: the wide one eases the camera in when it brushes a corner, the thin one is a hard
        // limit so the lens never ends up inside a wall. One wide hard cast made corners snap the camera in.
        // minDistance only holds while no wall is nearer: a wall within it pulls the camera in past it, never through it.
        float hard = Mathf.Max(closestLens, ClearDistance(focus, armDir, fullArm, hardRadius));
        float comfort = Mathf.Max(Mathf.Min(minDistance, hard), ClearDistance(focus, armDir, fullArm, collisionRadius));
        if (dt > 0f)
        {
            // Same idea for the arm: in straight away, out only after the way back has stayed clear a moment.
            if (comfort <= armGoal) { armGoal = comfort; armClearSince = -1f; }
            else if (armClearSince < 0f) armClearSince = clock;
            else if (clock - armClearSince >= settleDelay) { armGoal = comfort; armClearSince = -1f; }
            float smooth = armGoal < arm ? pullInSmoothTime : returnSmoothTime;
            arm = Mathf.SmoothDamp(arm, armGoal, ref armVelocity, smooth, maxArmSpeed, dt);
        }
        if (arm > hard) { arm = hard; armVelocity = Mathf.Min(armVelocity, 0f); }

        Vector3 camPos = focus + armDir * arm;

        // Up close (pushed in by a wall) blend towards looking straight at the character so it stays in frame.
        var framed = Quaternion.Euler(Mathf.Clamp(pitch + lift + tilt, -10f, 72f), yaw, 0f);
        Vector3 toFocus = focus - camPos;
        // Closer still, with the character hidden, go back to the framed view: looking at the focus from right behind it
        // only shows the floor at its feet.
        float framedWeight = Mathf.Clamp01(arm / fullArm);
        if (hideCharacterBelow > 0f && arm < hideCharacterBelow) framedWeight = Mathf.Lerp(1f, framedWeight, arm / hideCharacterBelow);
        var rot = toFocus.sqrMagnitude > 1e-4f
            ? Quaternion.Slerp(Quaternion.LookRotation(toFocus, Vector3.up), framed, framedWeight)
            : framed;
        float hideAt = hideCharacterBelow + (ownHidden ? 0.1f : 0f); // a little slack so it never flickers at the edge
        HideCharacter(hideCharacterBelow > 0f && arm < hideAt && talkBlend < 0.01f);

        // Talking to the Captain: ease round to a side-on two-shot so both faces show (playtest: "I can't see any of
        // their faces", the camera sat behind the player, who hid him).
        bool talking = CaptainTalk.IsOpen && CaptainTalk.Talker != null && CaptainOnDeck.Instance != null
                       && target != null && CaptainTalk.Talker.transform.root == target.root;
        if (dt > 0f) talkBlend = Mathf.SmoothDamp(talkBlend, talking ? 1f : 0f, ref talkBlendVelocity, 0.35f, Mathf.Infinity, dt);
        if (!talking) talkSide = 0;
        if (talkBlend > 0.001f && CaptainOnDeck.Instance != null && TalkShot(out var shotPos, out var shotRot))
        {
            float w = Mathf.SmoothStep(0f, 1f, talkBlend);
            camPos = Vector3.Lerp(camPos, shotPos, w);
            rot = Quaternion.Slerp(rot, shotRot, w);
        }

        transform.SetPositionAndRotation(camPos, rot);
    }

    float talkBlend, talkBlendVelocity;

    // ---------- Your own character, hidden while the lens is right up against it ----------
    Renderer[] ownRenderers;
    UnityEngine.Rendering.ShadowCastingMode[] ownShadowModes;
    Transform ownFor;
    bool ownHidden;

    /// <summary>True while the camera is so close (backed into a wall) that the character is hidden, shadow kept.</summary>
    public bool CharacterHidden => ownHidden;

    void HideCharacter(bool hide)
    {
        if (hide == ownHidden && (!hide || ownFor == target)) return;
        if (ownHidden) ShowCharacterAgain(); // also when the target changed while hidden
        if (!hide || target == null) return;
        // Gathered fresh each time it hides: the crew model is swapped in after the camera starts.
        ownFor = target;
        ownRenderers = target.GetComponentsInChildren<Renderer>(true);
        ownShadowModes = new UnityEngine.Rendering.ShadowCastingMode[ownRenderers.Length];
        for (int i = 0; i < ownRenderers.Length; i++)
        {
            var r = ownRenderers[i];
            ownShadowModes[i] = r.shadowCastingMode;
            // Shadow-only: it vanishes from view but still shades the floor. What casts no shadow just goes.
            if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.Off) r.forceRenderingOff = true;
            else r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
        }
        ownHidden = true;
    }

    void ShowCharacterAgain()
    {
        for (int i = 0; ownRenderers != null && i < ownRenderers.Length; i++)
        {
            var r = ownRenderers[i];
            if (r == null) continue;
            r.shadowCastingMode = ownShadowModes[i];
            r.forceRenderingOff = false;
        }
        ownHidden = false;
    }

    void OnDisable() => HideCharacter(false);
    int talkSide; // which side of the pair the two-shot sits, picked once per conversation
    Vector3 talkLook;

    /// <summary>Beside the player and the Captain, a little behind the player, at eye height, looking between them.</summary>
    bool TalkShot(out Vector3 pos, out Quaternion rot)
    {
        Vector3 me = target.position + Vector3.up * 1.5f;
        Vector3 him = CaptainOnDeck.Instance.HeadTop - Vector3.up * 0.55f;
        Vector3 axis = him - me; axis.y = 0f;
        // Only a conversation at talking distance (and never a broken pose): otherwise keep the normal camera.
        if (axis.sqrMagnitude < 0.01f || axis.sqrMagnitude > 16f || float.IsNaN(him.x)) { pos = transform.position; rot = transform.rotation; return false; }
        axis.Normalize();
        Vector3 side = Vector3.Cross(Vector3.up, axis);
        Vector3 mid = (me + him) * 0.5f;
        const float Want = 3.0f;
        Vector3 Dir(int s) => (side * s * 0.85f - axis * 0.5f + Vector3.up * 0.12f).normalized;
        if (talkSide == 0)
        {
            float right = ClearDistance(mid, Dir(1), Want, collisionRadius), left = ClearDistance(mid, Dir(-1), Want, collisionRadius);
            talkSide = right >= left ? 1 : -1;
        }
        Vector3 dir = Dir(talkSide);
        float dist = Mathf.Max(1.1f, ClearDistance(mid, dir, Want, hardRadius));
        pos = mid + dir * dist;
        // Aim a little above the heads, so they sit below the middle and his speech card has room over them.
        talkLook = mid + Vector3.up * 0.25f;
        rot = Quaternion.LookRotation(talkLook - pos, Vector3.up);
        return true;
    }

    void UpdateYaw(float dt)
    {
        if (mouseLook) { UpdateLook(dt); return; }
        bool moving = mover == null || mover.IsMoving;
        if (!moving && !recenterWhenIdle)
        {
            // Coast to a stop instead of drifting on.
            yawVelocity = Mathf.MoveTowards(yawVelocity, 0f, recenterSpeed * 4f * dt);
            yaw += yawVelocity * dt;
            return;
        }

        float delta = Mathf.DeltaAngle(yaw, TargetYaw());

        // Near 180 degrees the shortest way round can flip sides every frame. Pick a side and keep it.
        if (Mathf.Abs(delta) > 170f)
        {
            if (turnSign == 0) turnSign = Mathf.Abs(yawVelocity) > 1f ? (int)Mathf.Sign(yawVelocity) : (delta >= 0f ? 1 : -1);
            if (Mathf.Sign(delta) != turnSign) delta += 360f * turnSign;
        }
        else if (Mathf.Abs(delta) < 150f)
        {
            turnSign = 0;
        }

        yaw = Mathf.SmoothDamp(yaw, yaw + delta, ref yawVelocity, rotationSmoothTime, recenterSpeed, dt);
        yaw = Mathf.Repeat(yaw, 360f);
    }

    /// <summary>
    /// Mouse / right stick: the input moves a target yaw and tilt, and the camera eases toward them, so a flick of the
    /// mouse turns the view smoothly instead of in steps. Input is ignored while paused or when the cursor is free.
    /// </summary>
    void UpdateLook(float dt)
    {
        float speed = Mathf.Lerp(0.5f, 1.8f, GameSettings.CameraTurn); // Settings > Camera turn speed
        bool paused = Time.timeScale <= 0f || (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused);
        if (!paused)
        {
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 d = MouseLookDelta(mouse.delta.ReadValue());
                lookYaw += d.x * mouseSensitivity * speed;
                lookPitch -= d.y * mouseSensitivity * speed;
            }
            foreach (var pad in UnityEngine.InputSystem.Gamepad.all)
            {
                // A radial deadzone, rescaled so the stick still reaches full speed: a worn stick resting a little off
                // centre must not creep the camera round (and the player with it, since W walks where it looks).
                Vector2 s = pad.rightStick.ReadValue();
                float m = s.magnitude;
                if (m < StickDeadzone) continue;
                s = s / m * Mathf.InverseLerp(StickDeadzone, 1f, Mathf.Min(m, 1f));
                lookYaw += s.x * stickSpeed * speed * dt;
                lookPitch -= s.y * stickSpeed * speed * 0.6f * dt;
            }
            lookPitch = Mathf.Clamp(lookPitch, pitchRange.x, pitchRange.y);
        }
        // Keep the target close to the current yaw so the smoothing never takes the long way round.
        lookYaw = yaw + Mathf.DeltaAngle(yaw, lookYaw);
        yaw = lookSmoothTime > 0f ? Mathf.SmoothDamp(yaw, lookYaw, ref yawVelocity, lookSmoothTime, Mathf.Infinity, dt) : lookYaw;
        tilt = lookSmoothTime > 0f ? Mathf.SmoothDamp(tilt, lookPitch, ref tiltVelocity, lookSmoothTime, Mathf.Infinity, dt) : lookPitch;
        yaw = Mathf.Repeat(yaw, 360f);
        lookYaw = yaw + Mathf.DeltaAngle(yaw, lookYaw);
    }

    // Playtest: "holding only W, he slowly drifts left". W walks where the camera looks, and on a laptop a hand resting
    // on the touchpad feeds the camera a trickle of 1-2 pixel moves, so the view (and the walk) crept round. Mouse look
    // now wakes only once the pointer has clearly moved (MouseWakePixels within MouseWakeSeconds), then passes every
    // move through until the mouse rests for MouseRestSeconds. Real mouse look feels the same; stray twitches are ignored.
    const float StickDeadzone = 0.25f;
    const float MouseWakePixels = 4f, MouseWakeSeconds = 0.15f, MouseRestSeconds = 0.25f;
    float mouseAwakeUntil = -1f, mouseGatherStart = -1f;
    Vector2 mouseGathered;

    Vector2 MouseLookDelta(Vector2 d)
    {
        float now = Time.unscaledTime;
        if (d == Vector2.zero) return Vector2.zero;
        if (now < mouseAwakeUntil) { mouseAwakeUntil = now + MouseRestSeconds; return d; }
        // Asleep: gather this burst; wake (and use it) once it adds up to a real move, else let it go.
        if (mouseGatherStart < 0f || now - mouseGatherStart > MouseWakeSeconds) { mouseGatherStart = now; mouseGathered = Vector2.zero; }
        mouseGathered += d;
        if (mouseGathered.magnitude < MouseWakePixels) return Vector2.zero;
        mouseAwakeUntil = now + MouseRestSeconds;
        var all = mouseGathered;
        mouseGathered = Vector2.zero;
        mouseGatherStart = -1f;
        return all;
    }

    /// <summary>The arm from the focus to the camera, tilted up by extra degrees of lift.</summary>
    Vector3 ArmDirection(float extraLift)
    {
        float elevation = Mathf.Atan2(height, distance) * Mathf.Rad2Deg + extraLift + tilt;
        float e = Mathf.Clamp(elevation, -80f, 68f) * Mathf.Deg2Rad; // never straight down on the head
        return Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, Mathf.Sin(e), -Mathf.Cos(e));
    }

    /// <summary>Lowest lift (in 15 degree steps) that leaves most of the arm clear. If none does, the clearest one.</summary>
    float ChooseLift(float fullArm)
    {
        float bestLift = 0f, bestClear = -1f;
        for (float l = 0f; l <= maxLift + 0.01f; l += 15f)
        {
            float clear = ClearDistance(focus, ArmDirection(l), fullArm, collisionRadius);
            if (clear >= fullArm * 0.75f) return l;
            // Only rise when it buys real room: under a roof every angle is short, and rising just looks down on the head.
            if (l == 0f) bestClear = clear;
            else if (clear > bestClear + 0.6f) { bestClear = clear; bestLift = l; }
        }
        return bestLift;
    }

    float TargetYaw() => mover != null ? mover.FacingYaw : target.eulerAngles.y;

    Vector3 FocusPoint() => target.position + Vector3.up * focusHeight;

    /// <summary>How far the camera can go from the focus along the arm before it hits something.</summary>
    float ClearDistance(Vector3 origin, Vector3 dir, float maxDist, float radius)
    {
        int count = Physics.SphereCastNonAlloc(origin, radius, dir, hits, maxDist + collisionPadding,
            collisionMask, QueryTriggerInteraction.Ignore);
        float best = maxDist;
        var root = target.root;
        for (int i = 0; i < count; i++)
        {
            var h = hits[i];
            // distance 0 means the sphere started inside it (the character hugging a wall): skip it.
            if (h.distance <= 0f) continue;
            var col = h.collider;
            if (col.transform.IsChildOf(root)) continue;
            if (ignoreOtherCrew && (col is CharacterController || col.GetComponentInParent<ICrewActor>() != null)) continue; // bots too (Anadi)
            // Props (the wheel, chairs, the telegraph) don't push the camera: it can't rise over them up close, and
            // minDistance then put the lens inside them (playtest: the wheel's hub filled the screen). Only walls do.
            if (IsSmallProp(col)) continue;
            best = Mathf.Min(best, h.distance - collisionPadding);
        }
        // The decks over you have no colliders (the NavMesh mustn't see them): stay under the ceiling anyway.
        best = Mathf.Min(best, ShipCeiling.ClearDistance(origin, dir, maxDist));
        return Mathf.Max(0f, best);
    }

    [Tooltip("Colliders whose longest side is under this many metres are props the camera passes, not walls.")]
    public float propSize = 1.8f;

    bool IsSmallProp(Collider col)
    {
        var size = col.bounds.size;
        return Mathf.Max(size.x, Mathf.Max(size.y, size.z)) < propSize;
    }

    void OnDrawGizmosSelected()
    {
        if (target == null) return;
        Gizmos.color = Color.cyan;
        Vector3 f = Application.isPlaying ? focus : FocusPoint();
        Gizmos.DrawWireSphere(f, 0.1f);
        Gizmos.DrawLine(f, transform.position);
        Gizmos.DrawWireSphere(transform.position, collisionRadius);
    }
}
