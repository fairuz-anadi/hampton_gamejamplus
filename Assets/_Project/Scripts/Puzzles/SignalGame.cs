using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// The signal lamp side job, rethought (mentor: "counting the lamp's blinks 1-2-3 is a weird task, not a good one;
/// rethink it or add a fun one"). At the signal box the bow lamp flashes a short run of colours (red, green, white)
/// and you flash it back: three rounds, three, four and five flashes long. A miss shakes the panel and the lamp
/// shows the same run again, so nobody gets stuck. Every flash lights the real lamp on its post (and its light
/// colours the deck) and a little lamp on the panel, with a note per colour, so it reads like a conversation with a
/// ship out in the dark.
///   Keyboard 1 / 2 / 3 (or click the buttons) · D-pad left / up / right · walk away to close.
/// Reads the player's own keyboard or pad like CodeLock; nothing pauses.
/// </summary>
public class SignalGame : MonoBehaviour
{
    public static readonly Color[] Colours = { new Color(0.95f, 0.22f, 0.18f), new Color(0.25f, 0.9f, 0.35f), new Color(1f, 0.96f, 0.85f) };
    static readonly string[] Names = { "RED", "GREEN", "WHITE" };
    static readonly float[] Notes = { 0.8f, 1.0f, 1.26f }; // pitch per colour
    static readonly Color Panel = new Color(0.07f, 0.09f, 0.11f, 0.94f);
    static readonly Color Brass = new Color(0.86f, 0.68f, 0.34f);
    static readonly Color Cream = new Color(0.97f, 0.93f, 0.84f);
    const float On = 0.5f, Off = 0.22f, Lead = 0.9f;
    static readonly int[] RoundLength = { 3, 4, 5 };

    public static bool IsOpen => instance != null && instance.open;
    public static bool IsOpenFor(Component viewer) => IsOpen && instance.who == viewer;

    static SignalGame instance;

    enum Phase { Watch, Repeat, Won }

    bool open;
    Component who;
    Transform at;
    System.Action<int> setLamp;
    System.Action solved;
    int[] run;
    int round, typed;
    Phase phase;
    float phaseAt, shake, flashUntil;
    int flashColour = -1;

    // UI
    CanvasGroup group;
    RectTransform root;
    Text title, status, hint;
    Image miniLamp;
    readonly Image[] buttons = new Image[3];
    readonly Image[] pips = new Image[5];

    public static void Open(Transform where, Component player, System.Action<int> lamp, System.Action onSolved)
    {
        if (IsOpen || CodeLock.IsOpen) return;
        if (instance == null) instance = new GameObject("[SignalGame]").AddComponent<SignalGame>();
        instance.Begin(where, player, lamp, onSolved);
    }

    public static void Close() { if (instance != null) instance.Stop(); }

    void OnDestroy() { if (instance == this) instance = null; }

    void Begin(Transform where, Component player, System.Action<int> lamp, System.Action onSolved)
    {
        if (root == null) Build();
        at = where; who = player; setLamp = lamp; solved = onSolved;
        round = 0;
        NewRun();
        open = true;
        bool pad = who != null && who.TryGetComponent(out PlayerInput input) && input.currentControlScheme == "Gamepad";
        hint.text = pad ? "D-pad  left red  ·  up green  ·  right white  ·  walk away to close"
                        : "Keys  1 red   2 green   3 white   (or click)   ·   walk away to close";
        StartPhase(Phase.Watch);
    }

    void Stop()
    {
        open = false;
        setLamp?.Invoke(-1);
    }

    void NewRun()
    {
        run = new int[RoundLength[round]];
        for (int i = 0; i < run.Length; i++)
        {
            run[i] = Random.Range(0, 3);
            if (i >= 2 && run[i] == run[i - 1] && run[i] == run[i - 2]) run[i] = (run[i] + 1) % 3; // never three the same
        }
    }

    void StartPhase(Phase p)
    {
        phase = p;
        phaseAt = Time.unscaledTime;
        typed = 0;
        title.text = $"SIGNAL BOX  ·  ROUND {round + 1} OF {RoundLength.Length}";
        status.text = p == Phase.Watch ? "Watch the lamp..." : p == Phase.Repeat ? "Your turn: flash it back" : "Message received!";
        for (int i = 0; i < pips.Length; i++) pips[i].gameObject.SetActive(i < run.Length);
    }

    void Update()
    {
        if (root == null) return;
        float dt = Time.unscaledDeltaTime;
        group.alpha = Mathf.MoveTowards(group.alpha, open ? 1f : 0f, dt * 7f);
        if (!open) return;

        if (who == null || at == null || (who.TryGetComponent<ICrewActor>(out var actor) && actor.IsLockedOut)
            || Flat(who.transform.position - at.position) > 2.6f || (PauseMenu.Instance != null && PauseMenu.Instance.IsPaused))
        {
            Stop();
            return;
        }

        float t = Time.unscaledTime - phaseAt;
        int lamp = -1;
        switch (phase)
        {
            case Phase.Watch:
            {
                float u = t - Lead;
                int i = u < 0f ? -1 : Mathf.FloorToInt(u / (On + Off));
                if (i >= 0 && i < run.Length && u - i * (On + Off) < On)
                {
                    lamp = run[i];
                    if (flashColour != i + 100) { flashColour = i + 100; Note(run[i]); }
                }
                if (i >= run.Length) StartPhase(Phase.Repeat);
                ReadInput(out _); // keep the edge state fresh
                break;
            }
            case Phase.Repeat:
                if (ReadInput(out int pressed))
                {
                    flashUntil = Time.unscaledTime + 0.3f;
                    flashColour = pressed;
                    Note(pressed);
                    if (pressed == run[typed])
                    {
                        typed++;
                        if (typed >= run.Length)
                        {
                            AudioManager.Instance?.PlayStinger(UiStingers.Good, 0.8f);
                            round++;
                            if (round >= RoundLength.Length) StartPhase(Phase.Won);
                            else { NewRun(); StartPhase(Phase.Watch); status.text = "Good! Watch again..."; }
                        }
                    }
                    else
                    {
                        shake = 1f;
                        AudioManager.Instance?.PlayStinger(UiStingers.Bad, 0.6f);
                        StartPhase(Phase.Watch);
                        status.text = "Not quite. Watch again...";
                    }
                }
                if (Time.unscaledTime < flashUntil) lamp = flashColour;
                break;
            case Phase.Won:
                lamp = Mathf.FloorToInt(t * 8f) % 3;
                if (t > 1.2f) { Stop(); solved?.Invoke(); return; }
                break;
        }
        setLamp?.Invoke(lamp);
        Draw(lamp, dt);
    }

    /// <summary>True on the frame a colour is pressed.</summary>
    bool ReadInput(out int colour)
    {
        colour = -1;
        Keyboard kb = null; Gamepad pad = null;
        if (who.TryGetComponent(out PlayerInput input))
        {
            foreach (var device in input.devices)
            {
                if (device is Keyboard k) kb = k;
                if (device is Gamepad g) pad = g;
            }
        }
        else kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame || kb.numpad1Key.wasPressedThisFrame) colour = 0;
            else if (kb.digit2Key.wasPressedThisFrame || kb.numpad2Key.wasPressedThisFrame) colour = 1;
            else if (kb.digit3Key.wasPressedThisFrame || kb.numpad3Key.wasPressedThisFrame) colour = 2;
        }
        if (colour < 0 && pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame) colour = 0;
            else if (pad.dpad.up.wasPressedThisFrame) colour = 1;
            else if (pad.dpad.right.wasPressedThisFrame) colour = 2;
        }
        if (colour < 0 && clicked >= 0) colour = clicked;
        clicked = -1;
        return colour >= 0 && phase == Phase.Repeat;
    }

    int clicked = -1;

    void Note(int c) => AudioManager.Instance?.PlayStinger(UiStingers.Neutral, 0.9f, Notes[c]);

    void Draw(int lamp, float dt)
    {
        shake = Mathf.MoveTowards(shake, 0f, dt * 2.5f);
        root.anchoredPosition = new Vector2(Mathf.Sin(Time.unscaledTime * 60f) * 14f * shake, 0f);
        miniLamp.color = lamp >= 0 ? Colours[lamp] : new Color(0.16f, 0.15f, 0.13f);
        miniLamp.rectTransform.localScale = Vector3.one * (lamp >= 0 ? 1.12f : 1f);
        for (int i = 0; i < 3; i++)
        {
            bool lit = phase == Phase.Repeat && Time.unscaledTime < flashUntil && flashColour == i;
            var c = Colours[i];
            buttons[i].color = lit ? c : Color.Lerp(c, Color.black, phase == Phase.Repeat ? 0.35f : 0.65f);
            buttons[i].rectTransform.localScale = Vector3.one * (lit ? 1.08f : 1f);
        }
        for (int i = 0; i < run.Length && i < pips.Length; i++)
            pips[i].color = phase == Phase.Won || (phase == Phase.Repeat && i < typed) ? Brass : new Color(1f, 1f, 1f, 0.18f);
    }

    void Build()
    {
        var canvas = new GameObject("SignalGameCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 120;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        group = canvas.gameObject.AddComponent<CanvasGroup>();
        group.alpha = 0f;

        var holder = new GameObject("Holder", typeof(RectTransform)).GetComponent<RectTransform>();
        holder.SetParent(canvas.transform, false);
        holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.42f);
        holder.sizeDelta = new Vector2(620f, 360f);
        root = new GameObject("Panel", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        root.SetParent(holder, false);
        root.anchorMin = Vector2.zero; root.anchorMax = Vector2.one; root.offsetMin = root.offsetMax = Vector2.zero;
        var bg = root.GetComponent<Image>();
        bg.color = Panel;
        bg.sprite = UiShapes.Rounded;
        bg.type = Image.Type.Sliced;
        var edge = root.gameObject.AddComponent<Outline>();
        edge.effectColor = new Color(Brass.r, Brass.g, Brass.b, 0.8f);
        edge.effectDistance = new Vector2(2f, -2f);

        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        title = Label(root, font, 26, Brass, new Vector2(0f, 148f), FontStyle.Bold);
        status = Label(root, font, 30, Cream, new Vector2(0f, 104f), FontStyle.Normal);

        miniLamp = Disc(root, "Lamp", 74f, new Vector2(0f, 30f));
        for (int i = 0; i < pips.Length; i++)
            pips[i] = Disc(root, "Pip", 14f, new Vector2((i - 2) * 26f, -24f));

        for (int i = 0; i < 3; i++)
        {
            var b = new GameObject(Names[i], typeof(RectTransform), typeof(Image), typeof(Button)).GetComponent<Image>();
            b.rectTransform.SetParent(root, false);
            b.rectTransform.anchoredPosition = new Vector2((i - 1) * 180f, -92f);
            b.rectTransform.sizeDelta = new Vector2(160f, 64f);
            b.sprite = UiShapes.Rounded;
            b.type = Image.Type.Sliced;
            int k = i;
            b.GetComponent<Button>().onClick.AddListener(() => clicked = k);
            var l = Label(b.rectTransform, font, 24, new Color(0.08f, 0.08f, 0.1f), Vector2.zero, FontStyle.Bold);
            l.text = $"{i + 1}  {Names[i]}";
            buttons[i] = b;
        }
        hint = Label(root, font, 20, new Color(1f, 1f, 1f, 0.6f), new Vector2(0f, -152f), FontStyle.Normal);
    }

    static Text Label(RectTransform parent, Font font, int size, Color c, Vector2 pos, FontStyle style)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.rectTransform.SetParent(parent, false);
        t.rectTransform.anchoredPosition = pos;
        t.rectTransform.sizeDelta = new Vector2(600f, 44f);
        t.font = font; t.fontSize = size; t.color = c; t.fontStyle = style;
        t.alignment = TextAnchor.MiddleCenter;
        t.raycastTarget = false;
        return t;
    }

    static Image Disc(RectTransform parent, string name, float size, Vector2 pos)
    {
        var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.rectTransform.SetParent(parent, false);
        img.rectTransform.anchoredPosition = pos;
        img.rectTransform.sizeDelta = new Vector2(size, size);
        img.sprite = UiShapes.Circle;
        img.raycastTarget = false;
        return img;
    }

    static float Flat(Vector3 d) { d.y = 0f; return d.magnitude; }
}
