using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The safe uses a clickable keypad. The other side jobs use dials. Both read the current player's keyboard or
/// controller, close on walking away, and validate through the same submit callback without pausing the voyage.
/// </summary>
public class CodeLock : MonoBehaviour
{
    static readonly Color Paper = new Color(0.99f, 0.98f, 0.96f, 0.98f);
    static readonly Color Ink = new Color(0.1f, 0.12f, 0.18f);
    static readonly Color Dim = new Color(0.38f, 0.39f, 0.43f);
    static readonly Color Brass = new Color(0.86f, 0.68f, 0.34f);
    static readonly Color Green = new Color(0.2f, 0.6f, 0.28f);
    static readonly Color Red = new Color(0.86f, 0.3f, 0.26f);
    static readonly Color Enamel = new Color(0.15f, 0.19f, 0.20f);
    static readonly Color KeyFace = new Color(0.22f, 0.25f, 0.24f);
    static readonly Color Display = new Color(0.075f, 0.10f, 0.10f);
    static readonly string[] KeyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "Clear", "0", "Enter", "Close" };
    const int ClearKey = 9, ZeroKey = 10, EnterKey = 11, CloseKey = 12, KeyColumns = 3;

    public static bool IsOpen => instance != null && instance.open;
    public static bool TakesFocus => IsOpen && instance.focusHud;
    public static bool IsOpenFor(Component viewer) => IsOpen && (instance.focusHud || instance.who == viewer);
    public static bool WantsPointer => IsOpen && instance.keypad && instance.pointerAllowed;

    static CodeLock instance;
    static readonly Key[] TopRow = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
    static readonly Key[] Numpad = { Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9 };

    bool open;
    bool focusHud;
    bool keypad, pointerAllowed, padOwner;
    int[] digits;
    int sel;
    int selectedKey, hoveredKey, mouseDownKey, pressedKey;
    float keyReleaseAt;
    Transform at;
    Component who;
    System.Action onSolved;
    System.Func<string, bool> submit;
    System.Func<bool> ownerCanReach;
    float shake, solvedAt = -1f, openedAt;
    bool wasHeld;

    RectTransform root;
    CanvasGroup group;
    Text titleText, hintText, feedText;
    Text[] dialText;
    Image[] dialBack;
    Image[] keypadKeys;
    Image statusLamp;

    /// <summary>Opens a self-contained lock for its current player.</summary>
    public static void Open(string title, string code, Transform where, Component who, System.Action solved)
        => Open(title, code.Length, where, who, tried => tried == code, solved);

    /// <summary>Submit records the outcome immediately. Solved handles presentation after the lock feedback.</summary>
    public static void Open(string title, int count, Transform where, Component who, System.Func<string, bool> submit,
        System.Action solved, System.Func<bool> ownerCanReach = null, bool focusHud = true, string crewNotes = null,
        bool useKeypad = false)
    {
        if (IsOpen) return;
        if (instance == null) instance = new GameObject("[CodeLock]").AddComponent<CodeLock>();
        instance.focusHud = focusHud;
        instance.Show(title, count, where, who, submit, solved, ownerCanReach, crewNotes, useKeypad);
    }

    public static void Close() { if (instance != null) instance.open = false; }

    void OnDestroy() { if (instance == this) instance = null; }

    void Show(string t, int count, Transform where, Component player, System.Func<string, bool> tryPassword,
        System.Action solved, System.Func<bool> canReach, string crewNotes, bool useKeypad)
    {
        if (root == null || dialText.Length != count || keypad != useKeypad)
        {
            if (root != null)
            {
                root.gameObject.SetActive(false);
                Destroy(root.parent.gameObject);
            }
            keypad = useKeypad;
            Build(count);
        }
        at = where;
        who = player;
        submit = tryPassword;
        onSolved = solved;
        ownerCanReach = canReach;
        digits = new int[count];
        sel = 0;
        if (keypad) System.Array.Fill(digits, -1);
        selectedKey = 0;
        hoveredKey = mouseDownKey = pressedKey = -1;
        shake = 0f;
        solvedAt = -1f;
        open = true;
        openedAt = Time.unscaledTime;
        wasHeld = true; // the E that opened it mustn't also try the code
        titleText.text = t;
        feedText.text = "";
        padOwner = who != null && who.TryGetComponent(out PlayerInput input) && input.currentControlScheme == "Gamepad";
        pointerAllowed = focusHud || !padOwner;
        hintText.text = keypad
            ? padOwner ? "D-pad to move  ·  A to press  ·  Walk away to close"
                : "Click or type the numbers  ·  Enter to try"
            : padOwner ? "D-pad to set the dials  ·  A to try" : "Type the code  ·  Enter to try  ·  walk away to close";
        if (!string.IsNullOrEmpty(crewNotes)) hintText.text += "\n" + crewNotes;
        Draw();
    }

    void Update()
    {
        if (root == null) return;
        float dt = Time.unscaledDeltaTime;
        group.alpha = Mathf.MoveTowards(group.alpha, open ? 1f : 0f, dt * 7f);
        if (!open) return;

        if (who == null || at == null || (who.TryGetComponent<ICrewActor>(out var actor) && actor.IsLockedOut)
            || (ownerCanReach != null ? !ownerCanReach() : Flat(who.transform.position - at.position) > 2.4f)
            || (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused)) { open = false; return; }

        if (solvedAt > 0f)
        {
            if (Time.unscaledTime - solvedAt > 0.9f) { open = false; onSolved?.Invoke(); }
            Draw();
            return;
        }

        Keyboard kb = null;
        Gamepad pad = null;
        if (who.TryGetComponent(out PlayerInput input))
        {
            foreach (var device in input.devices)
            {
                if (device is Keyboard pairedKeyboard) kb = pairedKeyboard;
                if (device is Gamepad pairedPad) pad = pairedPad;
            }
        }
        else kb = Keyboard.current; // debug keyboard crew (no PlayerInput)

        var src = who.GetComponent<IInteractSource>();
        bool held = src != null && src.InteractHeld;
        bool interact = held && !wasHeld && Time.unscaledTime - openedAt > 0.2f;
        wasHeld = held;
        if (keypad) ReadKeypad(kb, pad, interact);
        else ReadDials(kb, pad, interact);
        Draw();
    }

    void ReadDials(Keyboard kb, Gamepad pad, bool interact)
    {
        bool submitted = false;
        if (kb != null)
        {
            // Digits only (the arrows and WASD walk), so typing never moves anyone.
            for (int d = 0; d <= 9; d++)
                if (kb[TopRow[d]].wasPressedThisFrame || kb[Numpad[d]].wasPressedThisFrame)
                { digits[sel] = d; sel = Mathf.Min(sel + 1, digits.Length - 1); feedText.text = ""; }
            if (kb.backspaceKey.wasPressedThisFrame) { digits[sel] = 0; sel = Mathf.Max(0, sel - 1); }
            submitted = kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame;
        }
        if (pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame) sel = Mathf.Max(0, sel - 1);
            if (pad.dpad.right.wasPressedThisFrame) sel = Mathf.Min(digits.Length - 1, sel + 1);
            if (pad.dpad.up.wasPressedThisFrame) digits[sel] = (digits[sel] + 1) % 10;
            if (pad.dpad.down.wasPressedThisFrame) digits[sel] = (digits[sel] + 9) % 10;
        }
        if (submitted || interact) Try();
    }

    void ReadKeypad(Keyboard kb, Gamepad pad, bool interact)
    {
        var mouse = pointerAllowed ? Mouse.current : null;
        hoveredKey = -1;
        if (mouse != null)
        {
            Vector2 position = mouse.position.ReadValue();
            for (int i = 0; i < keypadKeys.Length; i++)
                if (RectTransformUtility.RectangleContainsScreenPoint(keypadKeys[i].rectTransform, position, null))
                {
                    hoveredKey = i;
                    break;
                }
            if (mouse.leftButton.wasPressedThisFrame) mouseDownKey = hoveredKey;
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                int pressed = mouseDownKey;
                mouseDownKey = -1;
                if (pressed >= 0 && pressed == hoveredKey)
                {
                    PressKey(pressed);
                    return;
                }
            }
        }
        if (kb != null)
        {
            for (int d = 0; d <= 9; d++)
                if (kb[TopRow[d]].wasPressedThisFrame || kb[Numpad[d]].wasPressedThisFrame)
                    PressKey(d == 0 ? ZeroKey : d - 1);
            if (kb.backspaceKey.wasPressedThisFrame && sel > 0)
            {
                digits[--sel] = -1;
                feedText.text = "";
                shake = 0f;
            }
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame || interact)
                PressKey(EnterKey);
        }
        if (pad == null) return;
        int row = selectedKey / KeyColumns;
        int col = selectedKey % KeyColumns;
        if (pad.dpad.left.wasPressedThisFrame) col--;
        if (pad.dpad.right.wasPressedThisFrame) col++;
        if (pad.dpad.up.wasPressedThisFrame) row--;
        if (pad.dpad.down.wasPressedThisFrame) row++;
        selectedKey = Mathf.Clamp(row, 0, 3) * KeyColumns + Mathf.Clamp(col, 0, 2);
        if (interact && solvedAt < 0f) PressKey(selectedKey);
    }

    void PressKey(int key)
    {
        pressedKey = key;
        keyReleaseAt = Time.unscaledTime + 0.14f;
        Sting(UiStingers.Neutral, 0.22f);
        if (key == CloseKey) { Close(); return; }
        if (key == EnterKey)
        {
            if (sel == digits.Length) Try();
            else
            {
                feedText.text = $"Enter all {digits.Length} digits.";
                feedText.color = Brass;
            }
            return;
        }
        if (key == ClearKey || sel == digits.Length)
        {
            System.Array.Fill(digits, -1);
            sel = 0;
        }
        if (key != ClearKey) digits[sel++] = key == ZeroKey ? 0 : key + 1;
        feedText.text = "";
        shake = 0f;
    }

    void Try()
    {
        var tried = new char[digits.Length];
        for (int i = 0; i < digits.Length; i++) tried[i] = (char)('0' + digits[i]);
        if (submit(new string(tried)))
        {
            solvedAt = Time.unscaledTime;
            feedText.text = "Unlocked!";
            feedText.color = Green;
            Sting(UiStingers.Good, 0.6f);
        }
        else
        {
            shake = 1f;
            feedText.text = "Wrong code. Try again.";
            feedText.color = Red;
            Sting(UiStingers.Bad, 0.35f);
        }
    }

    static void Sting(AudioClip clip, float volume)
    {
        if (clip != null && AudioManager.Instance != null) AudioManager.Instance.PlayStinger(clip, volume);
    }

    void Draw()
    {
        shake = Mathf.MoveTowards(shake, 0f, Time.unscaledDeltaTime * 3f);
        root.anchoredPosition = new Vector2(Mathf.Sin(Time.unscaledTime * 60f) * 14f * shake, keypad ? 0f : 40f);
        bool solved = solvedAt > 0f;
        for (int i = 0; i < digits.Length; i++)
        {
            dialText[i].text = digits[i] < 0 ? "–" : digits[i].ToString();
            bool on = i == sel && !solved;
            dialBack[i].color = solved ? Green : shake > 0.01f ? Color.Lerp(Ink, Red, shake) : on ? Brass : Ink;
            dialText[i].color = keypad && on && shake <= 0.01f ? Ink : Paper;
        }
        if (!keypad) return;
        statusLamp.color = solved ? Green : shake > 0.01f ? Red : Brass;
        for (int i = 0; i < keypadKeys.Length; i++)
        {
            bool pressed = i == mouseDownKey && i == hoveredKey || i == pressedKey && Time.unscaledTime < keyReleaseAt;
            bool highlighted = i == hoveredKey || padOwner && i == selectedKey;
            Color idle = i == EnterKey ? new Color(0.40f, 0.28f, 0.13f) : KeyFace;
            keypadKeys[i].color = pressed ? new Color(0.54f, 0.36f, 0.16f) : highlighted ? Color.Lerp(idle, Brass, 0.38f) : idle;
        }
    }

    static float Flat(Vector3 v) { v.y = 0f; return v.magnitude; }

    void Build(int count)
    {
        var theme = UiTheme.Load();
        var fallback = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        Font titleFont = theme != null && theme.title != null ? theme.title : fallback;
        Font bodyFont = theme != null && theme.body != null ? theme.body : fallback;

        var canvas = new GameObject("CodeLockCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 45; // over the HUD and the Captain's chat, under the pause menu
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        float dialW = 86f, gap = 16f;
        float width = Mathf.Max(520f, count * dialW + (count - 1) * gap + 80f);
        root = new GameObject("Lock", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        root.SetParent(canvas.transform, false);
        root.anchorMin = root.anchorMax = root.pivot = new Vector2(0.5f, 0.5f);
        group = root.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        if (keypad)
        {
            BuildKeypad(count, titleFont, bodyFont, theme?.typewriter ?? bodyFont);
            return;
        }
        root.sizeDelta = new Vector2(width, 300f);
        Stretch(UiShapes.Panel(root, "Edge", Brass), -3f);
        Stretch(UiShapes.Panel(root, "Back", Paper), 0f);

        titleText = Label(root, titleFont, 30, Ink, new Vector2(0f, -26f), new Vector2(width - 40f, 40f));
        BuildDigits(count, titleFont, dialW, 110f, gap, -86f, 64);
        feedText = Label(root, titleFont, 24, Red, new Vector2(0f, -206f), new Vector2(width - 40f, 32f));
        hintText = Label(root, bodyFont, 19, Dim, new Vector2(0f, -243f), new Vector2(width - 40f, 49f));
    }

    void BuildKeypad(int count, Font titleFont, Font bodyFont, Font numberFont)
    {
        const float slotWidth = 68f, slotGap = 10f;
        float displayWidth = Mathf.Max(346f, count * slotWidth + (count - 1) * slotGap + 24f);
        root.sizeDelta = new Vector2(Mathf.Max(430f, displayWidth + 48f), 640f);
        Stretch(UiShapes.Panel(root, "Shadow", new Color(0f, 0f, 0f, 0.48f), true), -12f);
        Stretch(UiShapes.Panel(root, "Brass rim", new Color(0.57f, 0.42f, 0.22f)), 0f);
        Stretch(UiShapes.Panel(root, "Enamel faceplate", Enamel), 4f);
        Label(root, titleFont, 38, Paper, new Vector2(-35f, -24f), new Vector2(300f, 45f)).text = "Purser's Safe";
        titleText = Label(root, bodyFont, 22, Brass, new Vector2(0f, -76f), new Vector2(370f, 34f));
        Place(UiShapes.Panel(root, "Display", Display).rectTransform, 0f, -119f, displayWidth, 84f);
        BuildDigits(count, numberFont, slotWidth, 58f, slotGap, -132f, 43);
        statusLamp = UiShapes.Panel(root, "Status lamp", Brass);
        Place(statusLamp.rectTransform, 0f, -212f, 30f, 5f);

        keypadKeys = new Image[KeyLabels.Length];
        for (int i = 0; i <= EnterKey; i++)
            BuildKey(i, (i % KeyColumns - 1) * 117f, -231f - i / KeyColumns * 73f, 108f, 64f,
                i == ClearKey || i == EnterKey ? bodyFont : numberFont);
        BuildKey(CloseKey, 152f, -29f, 78f, 36f, bodyFont);
        feedText = Label(root, bodyFont, 25, Red, new Vector2(0f, -526f), new Vector2(380f, 35f));
        hintText = Label(root, bodyFont, 20, UiTheme.DimCream, new Vector2(0f, -569f), new Vector2(392f, 54f));
    }

    void BuildKey(int key, float x, float top, float w, float h, Font font)
    {
        var rim = UiShapes.Panel(root, "Key " + KeyLabels[key], new Color(0.55f, 0.45f, 0.30f));
        Place(rim.rectTransform, x, top, w, h);
        var face = UiShapes.Panel(rim.rectTransform, "Face", KeyFace);
        Stretch(face, 2f);
        keypadKeys[key] = face;
        var label = Label(face.rectTransform, font, key == CloseKey ? 20 : key == ClearKey || key == EnterKey ? 25 : 35,
            Paper, Vector2.zero, new Vector2(w - 4f, h - 4f));
        label.text = KeyLabels[key];
    }

    void BuildDigits(int count, Font font, float dialW, float height, float gap, float top, int textSize)
    {
        dialText = new Text[count];
        dialBack = new Image[count];
        float x0 = -(count * dialW + (count - 1) * gap) * 0.5f + dialW * 0.5f;
        for (int i = 0; i < count; i++)
        {
            var back = UiShapes.Panel(root, keypad ? "Digit " + (i + 1) : "Dial", Ink);
            var r = back.rectTransform;
            Place(r, x0 + i * (dialW + gap), top, dialW, height);
            dialBack[i] = back;
            var t = Label(r, font, textSize, Paper, Vector2.zero, new Vector2(dialW, height));
            t.rectTransform.anchorMin = t.rectTransform.anchorMax = t.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            t.rectTransform.anchoredPosition = Vector2.zero;
            dialText[i] = t;
        }
    }

    static void Place(RectTransform rect, float x, float top, float w, float h)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(x, top);
        rect.sizeDelta = new Vector2(w, h);
    }

    static void Stretch(Image img, float inset)
    {
        var r = img.rectTransform;
        r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
        r.offsetMin = new Vector2(inset, inset); r.offsetMax = new Vector2(-inset, -inset);
    }

    static Text Label(RectTransform parent, Font font, int size, Color c, Vector2 pos, Vector2 box)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = font; t.fontSize = size; t.color = c;
        t.alignment = TextAnchor.MiddleCenter;
        t.raycastTarget = false;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        var r = t.rectTransform;
        r.anchorMin = r.anchorMax = r.pivot = new Vector2(0.5f, 1f);
        r.anchoredPosition = pos;
        r.sizeDelta = box;
        return t;
    }
}
