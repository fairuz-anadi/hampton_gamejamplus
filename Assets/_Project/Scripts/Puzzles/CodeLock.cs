using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// A number lock on screen: a row of dials for a side job's code (SideJobs). Keyboard: type the digits (top row or
/// numpad), Backspace to go back, Enter or E to try. Controller: D-pad left/right picks a dial, up/down turns it, A tries. Walking away
/// closes it. A wrong code shakes red; the right one turns green and calls back. Never pauses the game. Owner: Anadi.
/// </summary>
public class CodeLock : MonoBehaviour
{
    static readonly Color Paper = new Color(0.99f, 0.98f, 0.96f, 0.98f);
    static readonly Color Ink = new Color(0.1f, 0.12f, 0.18f);
    static readonly Color Dim = new Color(0.38f, 0.39f, 0.43f);
    static readonly Color Brass = new Color(0.86f, 0.68f, 0.34f);
    static readonly Color Green = new Color(0.2f, 0.6f, 0.28f);
    static readonly Color Red = new Color(0.86f, 0.3f, 0.26f);

    public static bool IsOpen => instance != null && instance.open;
    public static bool TakesFocus => IsOpen && instance.focusHud;
    public static bool IsOpenFor(Component viewer) => IsOpen && (instance.focusHud || instance.who == viewer);

    static CodeLock instance;
    static readonly Key[] TopRow = { Key.Digit0, Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6, Key.Digit7, Key.Digit8, Key.Digit9 };
    static readonly Key[] Numpad = { Key.Numpad0, Key.Numpad1, Key.Numpad2, Key.Numpad3, Key.Numpad4, Key.Numpad5, Key.Numpad6, Key.Numpad7, Key.Numpad8, Key.Numpad9 };

    bool open;
    bool focusHud;
    string title;
    int[] digits;
    int sel;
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

    /// <summary>Opens a self-contained lock for its current player.</summary>
    public static void Open(string title, string code, Transform where, Component who, System.Action solved)
        => Open(title, code.Length, where, who, tried => tried == code, solved);

    /// <summary>Submit records the outcome immediately. Solved handles presentation after the dial feedback.</summary>
    public static void Open(string title, int count, Transform where, Component who, System.Func<string, bool> submit,
        System.Action solved, System.Func<bool> ownerCanReach = null, bool focusHud = true, string crewNotes = null)
    {
        if (IsOpen) return;
        if (instance == null) instance = new GameObject("[CodeLock]").AddComponent<CodeLock>();
        instance.focusHud = focusHud;
        instance.Show(title, count, where, who, submit, solved, ownerCanReach, crewNotes);
    }

    public static void Close() { if (instance != null) instance.open = false; }

    void OnDestroy() { if (instance == this) instance = null; }

    void Show(string t, int count, Transform where, Component player, System.Func<string, bool> tryPassword,
        System.Action solved, System.Func<bool> canReach, string crewNotes)
    {
        if (root == null) Build(count);
        if (dialText.Length != count) { Destroy(root.parent.gameObject); root = null; Build(count); }
        title = t;
        at = where;
        who = player;
        submit = tryPassword;
        onSolved = solved;
        ownerCanReach = canReach;
        digits = new int[count];
        sel = 0;
        shake = 0f;
        solvedAt = -1f;
        open = true;
        openedAt = Time.unscaledTime;
        wasHeld = true; // the E that opened it mustn't also try the code
        titleText.text = title;
        feedText.text = "";
        bool pad = who != null && who.TryGetComponent(out PlayerInput input) && input.currentControlScheme == "Gamepad";
        hintText.text = pad ? "D-pad to set the dials  ·  A to try" : "Type the code  ·  Enter to try  ·  walk away to close";
        if (!string.IsNullOrEmpty(crewNotes)) hintText.text += "\n" + crewNotes;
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
        ReadDials(kb, pad, interact);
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
        root.anchoredPosition = new Vector2(Mathf.Sin(Time.unscaledTime * 60f) * 14f * shake, 40f);
        bool solved = solvedAt > 0f;
        for (int i = 0; i < digits.Length; i++)
        {
            dialText[i].text = digits[i].ToString();
            bool on = i == sel && !solved;
            dialBack[i].color = solved ? Green : shake > 0.01f ? Color.Lerp(Ink, Red, shake) : on ? Brass : Ink;
            dialText[i].color = Paper;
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
        root.sizeDelta = new Vector2(width, 300f);
        group = root.GetComponent<CanvasGroup>();
        group.alpha = 0f;
        group.blocksRaycasts = false;
        Stretch(UiShapes.Panel(root, "Edge", Brass), -3f);
        Stretch(UiShapes.Panel(root, "Back", Paper), 0f);

        titleText = Label(root, titleFont, 30, Ink, new Vector2(0f, -26f), new Vector2(width - 40f, 40f));
        BuildDigits(count, titleFont, dialW, 110f, gap, -86f, 64);
        feedText = Label(root, titleFont, 24, Red, new Vector2(0f, -206f), new Vector2(width - 40f, 32f));
        hintText = Label(root, bodyFont, 19, Dim, new Vector2(0f, -243f), new Vector2(width - 40f, 49f));
    }

    void BuildDigits(int count, Font font, float dialW, float height, float gap, float top, int textSize)
    {
        dialText = new Text[count];
        dialBack = new Image[count];
        float x0 = -(count * dialW + (count - 1) * gap) * 0.5f + dialW * 0.5f;
        for (int i = 0; i < count; i++)
        {
            var back = UiShapes.Panel(root, "Dial", Ink);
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
