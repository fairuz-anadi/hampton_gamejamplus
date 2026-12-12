using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// A keypad you use with your own hands (playtest: "I want him to interact with the object to type the password by
/// himself"). It's a brass plate on the wall with twelve real buttons (1-9, C, 0, E), a four-digit display and a lamp.
/// E at it brings the camera in over your shoulder. Your character steps up to the plate, and his
/// right index finger touches each key the moment it is pressed (ReachForKey). There is no screen panel.
///   Mouse:    click the buttons.
///   Keyboard: digits, Backspace, Enter. E again steps back.
///   Gamepad:  d-pad picks a button, A presses it, B steps back.
/// Walking away also steps back. Enter checks the code through the given submit function (SideJobs.SubmitAtSafe, so the
/// alarm after three tries and the Captain's reactions are unchanged). Green lamp and solved() when it's right, red lamp
/// and a buzz when it's wrong. Crew notes are pencilled on a slip of paper stuck beside the plate.
/// Built and placed by SideJobs.SecretRoom. One keypad is open at a time.
/// </summary>
[DefaultExecutionOrder(1000)] // after the follow camera, so the close-up wins
public class WallKeypad : MonoBehaviour
{
    public static WallKeypad Open { get; private set; }
    public static bool IsOpen => Open != null && Open.user != null;
    /// <summary>Who is typing on this keypad right now, or null.</summary>
    public Component User => user;

    static readonly string[] Labels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "C", "0", "E" };
    static readonly Key[] TopRow = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
    static readonly Key[] Numpad = { Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9 };

    static readonly Color Brass = new Color(0.8f, 0.63f, 0.3f);
    static readonly Color KeyFace = new Color(0.17f, 0.18f, 0.2f);
    static readonly Color KeyLit = new Color(0.95f, 0.78f, 0.42f);
    static readonly Color LampIdle = new Color(0.35f, 0.3f, 0.2f);
    static readonly Color LampGood = new Color(0.3f, 0.95f, 0.4f);
    static readonly Color LampBad = new Color(0.95f, 0.2f, 0.15f);

    int length = 4;
    System.Func<string, bool> submit;
    System.Action solved;
    System.Func<string> notes;
    Transform[] keys = new Transform[12];
    Renderer[] keyFaces = new Renderer[12];
    float[] pressed = new float[12];
    Text display, noteText;
    Renderer lamp;
    Material lampMat;
    string entry = "";
    int padIndex = 4;
    bool done, interactWasHeld = true;
    float lampUntil, closeBlocked;
    Component user;
    Camera cam;
    float blend;
    Vector3 camFromPos;
    Quaternion camFromRot;

    /// <summary>Builds the plate as a child of parent, its face toward parent's -z (the office side).</summary>
    public static WallKeypad Build(Transform parent, Vector3 local, Font font, System.Func<string, bool> submit,
        System.Action solved, System.Func<string> crewNotes, int length = 4)
    {
        var root = new GameObject("WallKeypad").transform;
        root.SetParent(parent, false);
        root.localPosition = local;
        var pad = root.gameObject.AddComponent<WallKeypad>();
        pad.submit = submit;
        pad.solved = solved;
        pad.notes = crewNotes;
        pad.length = length;

        Cube(root, "Plate", new Vector3(0f, 0f, 0f), new Vector3(0.3f, 0.44f, 0.03f), Brass, false);
        Cube(root, "Screen", new Vector3(0f, 0.15f, -0.017f), new Vector3(0.22f, 0.07f, 0.008f), new Color(0.07f, 0.1f, 0.08f), false);
        pad.display = Words(root, new Vector3(0f, 0.15f, -0.022f), "- - - -", 0.0016f, KeyLit, 44, font);
        pad.lamp = Cube(root, "Lamp", new Vector3(0.12f, 0.2f, -0.02f), new Vector3(0.025f, 0.025f, 0.015f), LampIdle, false).GetComponent<Renderer>();
        pad.lampMat = pad.lamp.material;
        Words(root, new Vector3(-0.04f, 0.2f, -0.018f), "PRIVATE", 0.0009f, new Color(0.15f, 0.12f, 0.08f), 34, font);

        for (int i = 0; i < 12; i++)
        {
            int col = i % 3, row = i / 3;
            var key = Cube(root, "Key_" + Labels[i], new Vector3(-0.08f + col * 0.08f, 0.06f - row * 0.07f, -0.022f),
                new Vector3(0.062f, 0.052f, 0.018f), KeyFace, true);
            Words(key, new Vector3(0f, 0f, -0.52f), Labels[i], 0.05f / 0.062f * 0.01f, KeyLit, 40, font,
                new Vector3(1f / 0.062f, 1f / 0.052f, 1f) * 0.0011f);
            pad.keys[i] = key;
            pad.keyFaces[i] = key.GetComponent<Renderer>();
            pad.keyFaces[i].material = new Material(pad.keyFaces[i].sharedMaterial);
        }

        // The crew's pencilled note, stuck to the wall beside the plate.
        var slip = Cube(root, "CrewNote", new Vector3(0.26f, -0.02f, 0.0f), new Vector3(0.16f, 0.12f, 0.004f), new Color(0.95f, 0.91f, 0.78f), false);
        pad.noteText = Words(root, new Vector3(0.26f, -0.02f, -0.004f), "", 0.0007f, new Color(0.25f, 0.22f, 0.2f), 30, font);
        slip.gameObject.SetActive(false);
        pad.noteText.gameObject.SetActive(false);
        return pad;
    }

    /// <summary>E at the keypad: step up to it. (E again, handled in Update, steps back.)</summary>
    public void Use(Component who)
    {
        if (done || who == null || IsOpen) return;
        user = who;
        Open = this;
        entry = "";
        interactWasHeld = true; // the E that opened it mustn't close it
        closeBlocked = Time.time + 0.3f;
        cam = Camera.main;
        if (cam != null) { camFromPos = cam.transform.position; camFromRot = cam.transform.rotation; }
        blend = 0f;
        // Step up to the plate, right shoulder in front of it, so the finger can reach every key.
        var facing = Flat(transform.forward).normalized; // into the wall
        var right = Vector3.Cross(Vector3.up, facing);
        var spot = transform.position - facing * 0.42f - right * 0.24f;
        spot.y = who.transform.position.y;
        var cc = who.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        who.transform.SetPositionAndRotation(spot, Quaternion.LookRotation(facing));
        if (cc != null) cc.enabled = true;
        FindArm(who);
        aimKey = 4;
        pokeAt = -10f;
        RefreshDisplay();
    }

    public void Close()
    {
        user = null;
        if (Open == this) Open = null;
    }

    void OnDestroy() { if (Open == this) Open = null; }

    void Update()
    {
        // The note shows whenever the crew knows something, open or not.
        string note = notes != null ? notes() : null;
        bool showNote = !string.IsNullOrEmpty(note);
        if (noteText.gameObject.activeSelf != showNote)
        {
            noteText.gameObject.SetActive(showNote);
            transform.Find("CrewNote").gameObject.SetActive(showNote);
        }
        if (showNote) noteText.text = note;

        for (int i = 0; i < 12; i++)
        {
            pressed[i] = Mathf.MoveTowards(pressed[i], 0f, Time.unscaledDeltaTime * 6f);
            keys[i].localPosition = new Vector3(keys[i].localPosition.x, keys[i].localPosition.y, -0.022f + 0.012f * pressed[i]);
            bool highlight = user != null && Gamepad.current != null && i == padIndex;
            keyFaces[i].material.color = Color.Lerp(highlight ? new Color(0.35f, 0.3f, 0.2f) : KeyFace, KeyLit, pressed[i] * 0.6f);
        }
        if (Time.time > lampUntil && !done) lampMat.color = LampIdle;

        if (user == null) return;
        // Walking away steps back. Wider than SideJobs' 1.7 m use range, or it closed the moment you opened it.
        if (Vector3.Distance(Flat(user.transform.position), Flat(transform.position)) > 2.6f || Time.timeScale == 0f) { Close(); return; }

        // Interact again steps back, except a gamepad's A, which presses the keys.
        var source = user.GetComponent<IInteractSource>();
        bool held = source != null && source.InteractHeld;
        bool padSouth = Gamepad.current != null && Gamepad.current.buttonSouth.isPressed;
        if (held && !interactWasHeld && !padSouth && Time.time > closeBlocked) { interactWasHeld = true; Close(); return; }
        interactWasHeld = held;

        var kb = Keyboard.current;
        if (kb != null)
        {
            for (int d = 0; d < 10; d++)
                if (kb[TopRow[d]].wasPressedThisFrame || kb[Numpad[d]].wasPressedThisFrame) Press(d == 0 ? 10 : d - 1);
            if (kb.backspaceKey.wasPressedThisFrame) Press(9);
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) Press(11);
        }

        var mouse = Mouse.current;
        if (mouse != null && mouse.leftButton.wasPressedThisFrame && cam != null)
        {
            // Every hit along the ray, nearest first: the first one that is a key (the player's own body and the
            // wall in front of the camera used to swallow the click).
            var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
            var hits = Physics.RaycastAll(ray, 6f, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            bool done1 = false;
            foreach (var hit in hits)
            {
                for (int i = 0; i < 12; i++)
                    if (hit.collider.transform == keys[i]) { Press(i); done1 = true; break; }
                if (done1) break;
            }
            // Missed every key but aimed at the plate: the nearest key to where the ray meets the plate's face.
            if (!done1 && new Plane(-transform.forward, transform.position).Raycast(ray, out float at))
            {
                var local = transform.InverseTransformPoint(ray.GetPoint(at));
                int best = -1; float bestD = 0.06f;
                for (int i = 0; i < 12; i++)
                {
                    var k = keys[i].localPosition;
                    float d = Vector2.Distance(new Vector2(local.x, local.y), new Vector2(k.x, k.y));
                    if (d < bestD) { bestD = d; best = i; }
                }
                if (best >= 0) Press(best);
            }
        }

        var pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame && padIndex % 3 > 0) padIndex--;
            if (pad.dpad.right.wasPressedThisFrame && padIndex % 3 < 2) padIndex++;
            if (pad.dpad.up.wasPressedThisFrame && padIndex >= 3) padIndex -= 3;
            if (pad.dpad.down.wasPressedThisFrame && padIndex < 9) padIndex += 3;
            if (pad.buttonSouth.wasPressedThisFrame && Time.time > closeBlocked) Press(padIndex);
            if (pad.buttonEast.wasPressedThisFrame) Close();
        }
    }

    void Press(int i)
    {
        if (done) return;
        pressed[i] = 1f;
        aimKey = i;
        pokeAt = Time.unscaledTime;
        var audio = AudioBank.Load();
        if (audio != null && AudioManager.Instance != null)
            AudioManager.Instance.PlayAt(audio.tick, transform.position, 0.5f, audio.sfx, 0.7f, 1.4f + Random.value * 0.2f);

        string label = Labels[i];
        if (label == "C") entry = "";
        else if (label == "E")
        {
            if (entry.Length < length) { Flash(LampBad); entry = ""; }
            else if (submit != null && submit(entry))
            {
                done = true;
                lampMat.color = LampGood;
                if (audio != null && AudioManager.Instance != null)
                    AudioManager.Instance.PlayAt(audio.success, transform.position, 0.6f, audio.sfx, 0.7f);
                var finish = solved;
                Close();
                finish?.Invoke();
            }
            else
            {
                Flash(LampBad);
                if (audio != null && AudioManager.Instance != null)
                    AudioManager.Instance.PlayAt(audio.refuseHm, transform.position, 0.5f, audio.sfx, 0.7f);
                entry = "";
            }
        }
        else if (entry.Length < length) entry += label;
        RefreshDisplay();
    }

    void Flash(Color c)
    {
        lampMat.color = c;
        lampUntil = Time.time + 1.2f;
    }

    void RefreshDisplay()
    {
        var shown = new System.Text.StringBuilder();
        for (int k = 0; k < length; k++)
        {
            if (k > 0) shown.Append(' ');
            shown.Append(k < entry.Length ? entry[k] : '-');
        }
        display.text = done ? "OPEN" : shown.ToString();
    }

    /// <summary>The close-up: over the user's shoulder onto the plate, eased in and out.</summary>
    void LateUpdate()
    {
        ReachForKey();
        if (cam == null) return;
        float target = user != null ? 1f : 0f;
        blend = Mathf.MoveTowards(blend, target, Time.unscaledDeltaTime * 2.5f);
        if (blend <= 0f) { cam = null; return; }
        if (user == null && target == 0f)
        {
            // Easing back: start from the follow camera's own pose this frame.
            camFromPos = cam.transform.position;
            camFromRot = cam.transform.rotation;
        }
        else if (user != null)
        {
            camFromPos = cam.transform.position;
            camFromRot = cam.transform.rotation;
        }
        // Beside his right shoulder, a little above the plate, so his body never hides it and you see the finger land.
        Vector3 shot = transform.TransformPoint(new Vector3(0.34f, 0.3f, -0.78f));
        Quaternion look = Quaternion.LookRotation(transform.position + transform.up * 0.02f - shot, Vector3.up);
        float k = Mathf.SmoothStep(0f, 1f, blend);
        cam.transform.SetPositionAndRotation(Vector3.Lerp(camFromPos, shot, k), Quaternion.Slerp(camFromRot, look, k));
    }

    // ---- The hand on the keys: a two-bone reach on the right arm, after the animation has posed it. ----
    Transform shoulder, elbow, hand, fingertip;
    float fingerLen, reach;
    int aimKey = 4;
    float pokeAt = -10f;
    Vector3 aimPoint;
    bool aimSet;

    void FindArm(Component who)
    {
        shoulder = elbow = hand = fingertip = null;
        foreach (var a in who.GetComponentsInChildren<Animator>())
        {
            if (!a.isHuman) continue;
            shoulder = a.GetBoneTransform(HumanBodyBones.RightUpperArm);
            elbow = a.GetBoneTransform(HumanBodyBones.RightLowerArm);
            hand = a.GetBoneTransform(HumanBodyBones.RightHand);
            fingertip = a.GetBoneTransform(HumanBodyBones.RightIndexDistal)
                        ?? a.GetBoneTransform(HumanBodyBones.RightIndexIntermediate)
                        ?? a.GetBoneTransform(HumanBodyBones.RightIndexProximal);
            if (shoulder != null && elbow != null && hand != null) break;
        }
        if (hand == null) return;
        fingerLen = fingertip != null ? Vector3.Distance(hand.position, fingertip.position) + 0.02f : 0.12f;
        aimSet = false;
    }

    void ReachForKey()
    {
        float target = user != null ? 1f : 0f;
        reach = Mathf.MoveTowards(reach, target, Time.unscaledDeltaTime * 4f);
        if (reach <= 0f || shoulder == null || elbow == null || hand == null) return;

        Vector3 outOfWall = -transform.forward;
        Vector3 keyFace = keys[aimKey].position + outOfWall * 0.012f;
        // Glide from key to key; on a press, push in to touch it and come back.
        if (!aimSet) { aimPoint = keyFace; aimSet = true; }
        aimPoint = Vector3.Lerp(aimPoint, keyFace, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 22f));
        float since = Time.unscaledTime - pokeAt;
        float poke = since < 0.09f ? since / 0.09f : Mathf.Clamp01(1f - (since - 0.09f) / 0.2f);
        float hover = Mathf.Lerp(0.07f, 0f, Mathf.SmoothStep(0f, 1f, poke));
        Vector3 tip = aimPoint + outOfWall * hover;
        Vector3 handGoal = tip + outOfWall * fingerLen * 0.75f + Vector3.down * fingerLen * 0.35f;
        handGoal = Vector3.Lerp(hand.position, handGoal, Mathf.SmoothStep(0f, 1f, reach));

        // Two bones: place the elbow (pointing down and out), then aim the forearm at the hand goal.
        Vector3 a = shoulder.position;
        float upper = Vector3.Distance(a, elbow.position), lower = Vector3.Distance(elbow.position, hand.position);
        Vector3 toGoal = handGoal - a;
        float d = Mathf.Clamp(toGoal.magnitude, 0.05f, upper + lower - 0.001f);
        Vector3 dir = toGoal.normalized;
        var body = shoulder.root;
        Vector3 pole = Vector3.down + body.right * 0.6f - body.forward * 0.2f;
        pole = Vector3.ProjectOnPlane(pole, dir).normalized;
        float along = (upper * upper - lower * lower + d * d) / (2f * d);
        float up = Mathf.Sqrt(Mathf.Max(0f, upper * upper - along * along));
        Vector3 elbowGoal = a + dir * along + pole * up;
        shoulder.rotation = Quaternion.FromToRotation(elbow.position - a, elbowGoal - a) * shoulder.rotation;
        elbow.rotation = Quaternion.FromToRotation(hand.position - elbow.position, handGoal - elbow.position) * elbow.rotation;
        // Point the index finger at the key.
        if (fingertip != null)
        {
            var turn = Quaternion.FromToRotation(fingertip.position - hand.position, tip - hand.position);
            hand.rotation = Quaternion.Slerp(Quaternion.identity, turn, reach) * hand.rotation;
        }
    }

    static Transform Cube(Transform parent, string name, Vector3 local, Vector3 size, Color color, bool collider)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        if (!collider) Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localScale = size;
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var m = new Material(shader) { color = color };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.35f);
        go.GetComponent<Renderer>().sharedMaterial = m;
        return go.transform;
    }

    static Text Words(Transform parent, Vector3 local, string text, float scale, Color color, int size, Font font, Vector3? scaleOverride = null)
    {
        var canvas = new GameObject("Words", typeof(RectTransform), typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var rt = (RectTransform)canvas.transform;
        rt.SetParent(parent, false);
        rt.localPosition = local;
        rt.localScale = scaleOverride ?? Vector3.one * scale;
        rt.sizeDelta = new Vector2(300f, 100f);
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(rt, false);
        t.font = font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAnchor.MiddleCenter;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.text = text;
        t.raycastTarget = false;
        var tr = t.rectTransform;
        tr.anchorMin = Vector2.zero;
        tr.anchorMax = Vector2.one;
        tr.offsetMin = tr.offsetMax = Vector2.zero;
        return t;
    }

    static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
