using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Talking to the Captain in person. Owner: Samprity. Added by CaptainOnDeck.
/// A player standing by him with free hands and no station or chart in reach gets "E  Talk to the Captain". He
/// stops, turns to them and answers in a speech bubble, typed out like his speaker lines (slower and stumbling when
/// he's had a few, the bubble swaying in Part 2). E finishes the line / turns the page / ends it; walking off ends it,
/// and so does his next line on the speaker. Talking changes nothing in the game: no meters, no orders, no timers.
/// What he says, all of it from CaptainScript except Part 1's small talk:
///   you have an order:  he repeats it, word for word as he gave it on the speaker;
///   Part 1:             small talk (PartOneTalk, below; Riham may rewrite these);
///   Part 2:             his rambles for his mood, or his asides to a favourite (Captain's Trust 75+) or the
///                       suspicious ones (25 or less);
///   Part 3:             "It doesn't matter now."
/// </summary>
public class CaptainTalk : MonoBehaviour
{
    [Tooltip("How close (metres, flat) a player must stand to talk to him.")]
    public float range = 1.9f;
    [Tooltip("Walking this far away ends the conversation.")]
    public float leaveRange = 3.2f;
    public float charsPerSecond = 34f;

    /// <summary>Part 1 small talk, warm and a bit pleased with himself. Riham: rewrite freely.</summary>
    public static readonly string[] PartOneTalk =
    {
        "Ah, the new one. {seat}, isn't it? Welcome aboard.\nMind the boiler. It bites.",
        "Two days to the Promised Port, {seat}. Keep the fires fed and we'll have ourselves a record.",
        "Questions, {seat}? Write them down.\nThen feed them to the boiler. Saves everyone time.",
        "You're doing fine, {seat}. Better than fine.\nAdequate, even.",
        "The boiler, the wheel, the doors, the wireless. Learn them well, {seat}.\nI'll be watching. Fondly.",
    };

    static readonly float[] MoodTyping = { 1f, 0.97f, 0.9f, 0.8f, 0.75f };
    static readonly float[] MoodStumble = { 0f, 0f, 0.03f, 0.08f, 0f };

    CaptainOnDeck captain;
    Transform chart;
    RectTransform canvasRect, prompt, bubble, lineRect;
    CanvasGroup promptGroup, bubbleGroup;
    Text promptText, lineText, moreText;

    Component near, talker;
    CrewGestures.Player talkGesture; // the player talks back with their hands, instead of standing still (or pushing)
    IInteractSource lastSource;
    bool wasHeld;
    string[] pages;
    int page;
    float shownChars, pauseLeft;
    string lastLine;
    Vector2 lineHome;

    /// <summary>A conversation is on screen.</summary>
    public static bool IsOpen { get; private set; }
    /// <summary>Who he's talking to, while IsOpen (the follow camera frames the two of them).</summary>
    public static Component Talker { get; private set; }

    void Start()
    {
        captain = GetComponent<CaptainOnDeck>();
        var c = GameObject.Find("Chart");
        if (c != null) chart = c.transform;
        Build();
    }

    void OnDestroy()
    {
        IsOpen = false;
        talkGesture?.Dispose();
        if (canvasRect != null) Destroy(canvasRect.gameObject);
    }

    void Update()
    {
        if (captain == null || !captain.Ready || canvasRect == null) return;
        var gm = GameManager.Instance;
        bool playing = gm != null && gm.State >= GameState.Part1 && gm.State <= GameState.Part3
                       && !(PauseMenu.Instance != null && PauseMenu.Instance.IsPaused);

        if (talker != null)
        {
            bool speaker = CaptainDirector.Instance != null && CaptainDirector.Instance.IsSpeaking;
            if (!playing || speaker || Flat(talker.transform.position) > leaveRange) Close();
            // Turn to face him, so the camera's two-shot sees both faces (walking still turns them away).
            else
            {
                var to = captain.transform.position - talker.transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 0.01f)
                    talker.transform.rotation = Quaternion.RotateTowards(talker.transform.rotation, Quaternion.LookRotation(to), 360f * Time.deltaTime);
            }
        }

        near = null;
        if (talker == null && playing && captain.Available)
            foreach (var c in CrewRegistry.All)
            {
                if (c.IsBot || !(c is Component comp) || !CanTalk(comp)) continue;
                near = comp;
                break;
            }

        // Interact, on the press (not the hold), from whoever is talking or about to.
        var who = talker != null ? talker : near;
        var src = who != null ? who.GetComponent<IInteractSource>() : null;
        bool held = src != null && src.InteractHeld;
        bool pressed = src == lastSource && held && !wasHeld;
        lastSource = src;
        wasHeld = held;
        if (pressed)
        {
            if (talker == null) Open(near);
            else Advance();
        }

        if (talkGesture != null && !talkGesture.Tick()) talkGesture = null;
        Type();
        Draw();
    }

    bool CanTalk(Component who)
    {
        if (Flat(who.transform.position) > range) return false;
        if (chart != null && Vector3.Distance(Flat3(who.transform.position), Flat3(chart.position)) < 2.1f) return false; // the chart's E
        if (ChartView.IsOpen) return false;
        if (ShipClues.NearBottle(who.transform.position)) return false; // E there looks at his bottle (Anadi)
        var interactor = who.GetComponent<Interactor>();
        return interactor == null || (!interactor.IsCarrying && interactor.NearestStation == null);
    }

    // ---------- The conversation ----------

    void Open(Component who)
    {
        if (who == null) return;
        talker = who;
        Talker = who;
        IsOpen = true;
        pages = LineFor(who).Split('\n');
        page = 0;
        shownChars = 0f;
        pauseLeft = 0.25f;
        captain.BeginConversation(who);
        var g = CrewGestures.Load();
        var anim = who.GetComponentInChildren<Animator>();
        talkGesture?.Dispose();
        talkGesture = g != null && g.talk != null && anim != null ? new CrewGestures.Player(anim, g.talk, true, 0.3f) : null;
        FitPage(pages[0]);
        CaptainNarrator.SayInPerson(pages[0]); // his recorded voice, if there is one
    }

    void Advance()
    {
        if (pages == null) { Close(); return; }
        if (shownChars < pages[page].Length) { shownChars = pages[page].Length; return; } // finish the line first
        if (++page >= pages.Length) { Close(); return; }
        shownChars = 0f;
        pauseLeft = 0.15f;
        FitPage(pages[page]);
        CaptainNarrator.SayInPerson(pages[page]);
    }

    void Close()
    {
        talker = null;
        Talker = null;
        pages = null;
        IsOpen = false;
        talkGesture?.Dispose();
        talkGesture = null;
        captain.EndConversation();
        CaptainNarrator.StopInPerson();
    }

    void Type()
    {
        if (pages == null) return;
        string text = pages[page];
        if (shownChars < text.Length)
        {
            int mood = Mood;
            if (pauseLeft > 0f) pauseLeft -= Time.deltaTime;
            else
            {
                int before = (int)shownChars;
                shownChars = Mathf.Min(text.Length, shownChars + Time.deltaTime * charsPerSecond * MoodTyping[mood]);
                // Same rhythm as his speaker lines: a beat on punctuation, and little drunken stumbles.
                for (int i = before; i < (int)shownChars; i++)
                {
                    char ch = text[i];
                    if (ch == '.' || ch == ',' || ch == '?' || ch == '!' || ch == ':') { pauseLeft = 0.12f; shownChars = i + 1; break; }
                    if (Random.value < MoodStumble[mood]) { pauseLeft = Random.Range(0.1f, 0.3f); shownChars = i + 1; break; }
                }
            }
        }
        lineText.text = text.Substring(0, (int)shownChars);
        bool done = shownChars >= text.Length;
        pageDone = done;
        keyText.text = HudText.KeyFor(HudText.Key.Interact, talker);
        moreText.text = page < pages.Length - 1 ? "Next" : "Close";
    }

    static int Mood => CaptainDirector.Instance != null ? Mathf.Clamp(CaptainDirector.Instance.Mood, 0, 4) : 0;

    string LineFor(Component who)
    {
        var actor = who.GetComponent<ICrewActor>();
        int seat = actor != null ? actor.Seat : 0;
        string line;
        var order = actor != null && OrderDirector.Instance != null ? OrderDirector.Instance.GetOrderFor(actor) : null;
        if (order != null && !order.IsResolved && !string.IsNullOrEmpty(order.Data.captainLine))
            line = FinalText(order.Data.captainLine);
        else
        {
            int mood = Mood;
            int trust = MeterSystem.Instance != null ? MeterSystem.Instance.CaptainTrust : 50;
            string[] from =
                mood == 0 ? PartOneTalk :
                mood >= 4 ? new[] { CaptainScript.ForMood(CaptainScript.Expired, 4)[0] } :
                trust >= 75 ? CaptainScript.PrivateLines :
                trust <= 25 ? CaptainScript.SuspiciousLines :
                CaptainScript.ForMood(CaptainScript.Rambles, mood);
            if (from == null || from.Length == 0) from = PartOneTalk;
            line = from[Random.Range(0, from.Length)];
            if (from.Length > 1 && line == lastLine) line = from[(System.Array.IndexOf(from, line) + 1) % from.Length];
        }
        lastLine = line;
        return line.Replace("{seat}", seat > 0 ? CrewRegistry.SeatName(seat) : "sailor");
    }

    /// <summary>A line as it finally reads: CaptainDirector types {wrong|right} as a correction, which ends as right.</summary>
    static string FinalText(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '{')
            {
                int bar = text.IndexOf('|', i), close = text.IndexOf('}', i);
                if (bar > i && close > bar) { sb.Append(text, bar + 1, close - bar - 1); i = close; continue; }
            }
            sb.Append(text[i]);
        }
        return sb.ToString();
    }

    float Flat(Vector3 p) => Vector3.Distance(Flat3(p), Flat3(captain.Position));
    static Vector3 Flat3(Vector3 p) => new Vector3(p.x, 0f, p.z);

    // ---------- Drawing ----------

    void Draw()
    {
        float dt = Time.unscaledDeltaTime;
        var cam = Camera.main;
        bool showPrompt = near != null && talker == null && cam != null;
        bool showBubble = talker != null && cam != null;
        promptGroup.alpha = Mathf.MoveTowards(promptGroup.alpha, showPrompt ? 1f : 0f, dt * 6f);
        bubbleGroup.alpha = Mathf.MoveTowards(bubbleGroup.alpha, showBubble ? 1f : 0f, dt * 5f);
        if (cam == null) return;

        Vector3 sp = cam.WorldToScreenPoint(captain.HeadTop);
        if (sp.z <= 0f || !RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRect, sp, null, out var local)) return;
        if (showPrompt) { promptText.text = $"{HudText.KeyFor(HudText.Key.Interact, near)}   Talk to the Captain"; prompt.anchoredPosition = local; }

        if (bubbleGroup.alpha > 0f)
        {
            // Beside him, clear of the order cards and readout (top right) and the speaker strip (bottom).
            var half = canvasRect.rect.size * 0.5f;
            local.x = Mathf.Clamp(local.x + 60f, -half.x + 320f, half.x - 620f);
            local.y = Mathf.Clamp(local.y, -half.y + 260f, half.y - bubble.sizeDelta.y - 320f);
            bubble.anchoredPosition = Vector2.Lerp(bubble.anchoredPosition, local, 1f - Mathf.Exp(-dt * 14f));

            // The continue prompt fades in once the page is typed out, its arrow nudging right.
            continueGroup.alpha = Mathf.MoveTowards(continueGroup.alpha, pageDone ? 1f : 0f, dt * 6f);
            arrow.anchoredPosition = new Vector2(-14f + Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3.2f)) * 5f, 0f);

            // Part 2: the words won't sit still. Part 3: dead still.
            float act = GameManager.Instance != null && GameManager.Instance.State == GameState.Part2 ? Mathf.Clamp01(Mood / 3f) : 0f;
            float t = Time.unscaledTime;
            lineRect.anchoredPosition = lineHome + new Vector2(Mathf.Sin(t * 0.9f), Mathf.Cos(t * 1.7f) * 0.4f) * 6f * act;
            lineRect.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(t * 1.3f) * 1.2f * act);
            if (avatar != null)
            {
                // His face sways when he's had a few, and goes cold and red-lit in Part 3.
                avatar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, (Mathf.Sin(t * 0.8f) * 7f + Mathf.Sin(t * 1.9f) * 2f) * act);
                bool truth = GameManager.Instance != null && GameManager.Instance.State >= GameState.Part3;
                avatar.color = truth ? new Color(1f, 0.78f, 0.74f) : Color.white;
            }
        }
    }

    void Build()
    {
        var theme = UiTheme.Load();
        Font F(Font f) => f != null ? f : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        var canvas = new GameObject("[CaptainTalk]", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 41; // over the crew's whispers, under the chart and the pause menu
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        canvasRect = (RectTransform)canvas.transform;

        // The prompt over his cap, like the chart table's.
        prompt = new GameObject("Prompt", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        prompt.SetParent(canvasRect, false);
        prompt.sizeDelta = new Vector2(380f, 48f);
        promptGroup = prompt.GetComponent<CanvasGroup>();
        promptGroup.alpha = 0f;
        promptGroup.blocksRaycasts = false;
        Box(prompt, "Back", new Color(0.03f, 0.04f, 0.07f, 0.72f), Vector2.zero, new Vector2(380f, 48f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
        promptText = Label(prompt, F(theme ? theme.body : null), 24, new Color(0.97f, 0.93f, 0.84f), Vector2.zero, new Vector2(360f, 44f), TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f));

        // His dialogue panel (mentor, incubation: "the dialogue box should be better"): a dark navy card with rounded
        // corners, a brass edge and a soft shadow, his portrait in a round brass frame, his name in brass capitals over
        // a thin rule, his words in large upright cream type, and a keycap prompt that bobs once the page is typed.
        bubble = new GameObject("Bubble", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        bubble.SetParent(canvasRect, false);
        bubble.sizeDelta = new Vector2(PanelW, 170f);
        bubble.pivot = new Vector2(0.5f, 0f);
        bubbleGroup = bubble.GetComponent<CanvasGroup>();
        bubbleGroup.alpha = 0f;
        bubbleGroup.blocksRaycasts = false;
        var bottom = new Vector2(0.5f, 0f);

        shadowRect = Rounded(bubble, "Shadow", new Color(0f, 0f, 0f, 0.55f), true);
        // The tail: a brass-edged diamond under the panel's left side, pointing down at him.
        var tailEdge = Box(bubble, "TailEdge", Brass, new Vector2(TailX, 20f), new Vector2(30f, 30f), bottom, new Vector2(0.5f, 0.5f));
        tailEdge.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        borderRect = Rounded(bubble, "Border", Brass, false);
        var tail = Box(bubble, "Tail", Navy, new Vector2(TailX, 22.5f), new Vector2(26f, 26f), bottom, new Vector2(0.5f, 0.5f));
        tail.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        paperRect = Rounded(bubble, "Panel", Navy, false);
        // A faint lighter band along the top, so the card reads as lit from above.
        sheenRect = Rounded(bubble, "Sheen", new Color(1f, 1f, 1f, 0.05f), false);

        var title = Label(bubble, F(theme ? theme.title : null), 22, Brass, Vector2.zero, new Vector2(300f, 28f), TextAnchor.MiddleLeft, bottom);
        title.text = "THE CAPTAIN";
        titleRect = title.rectTransform;
        ruleRect = Box(bubble, "Rule", new Color(Brass.r, Brass.g, Brass.b, 0.55f), Vector2.zero, new Vector2(300f, 2f), bottom, new Vector2(0.5f, 0.5f)).rectTransform;
        // Typed from the top left, so the words don't climb the box as more lines arrive.
        lineText = Label(bubble, F(theme ? theme.body : null), 28, Cream, Vector2.zero, new Vector2(LineWidth, 80f), TextAnchor.UpperLeft, bottom);
        lineText.horizontalOverflow = HorizontalWrapMode.Wrap;
        lineText.lineSpacing = 1.08f;
        lineRect = lineText.rectTransform;
        lineHome = lineRect.anchoredPosition;

        // "E  Next" in the bottom right corner: a keycap pill and the word, with a small arrow that bobs.
        promptRect = new GameObject("Continue", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        promptRect.SetParent(bubble, false);
        promptRect.anchorMin = promptRect.anchorMax = bottom;
        promptRect.sizeDelta = new Vector2(190f, 34f);
        continueGroup = promptRect.GetComponent<CanvasGroup>();
        continueGroup.alpha = 0f;
        var cap = Rounded(promptRect, "Keycap", new Color(Cream.r, Cream.g, Cream.b, 0.95f), false);
        cap.anchorMin = cap.anchorMax = new Vector2(0f, 0.5f);
        cap.pivot = new Vector2(0f, 0.5f);
        cap.anchoredPosition = new Vector2(30f, 0f);
        cap.sizeDelta = new Vector2(38f, 30f);
        keyText = Label(cap, F(theme ? theme.body : null), 18, Navy, Vector2.zero, new Vector2(38f, 30f), TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f));
        moreText = Label(promptRect, F(theme ? theme.body : null), 22, Cream, new Vector2(44f, 0f), new Vector2(110f, 30f), TextAnchor.MiddleLeft, new Vector2(0.5f, 0.5f));
        arrow = Box(promptRect, "Arrow", Brass, new Vector2(-14f, 0f), new Vector2(10f, 10f), new Vector2(1f, 0.5f), new Vector2(0.5f, 0.5f)).rectTransform;
        arrow.localRotation = Quaternion.Euler(0f, 0f, 45f);

        // His face in a round brass frame at the top left (the portrait from Resources/CaptainSet).
        var set = CaptainSet.Load();
        if (set != null && set.portrait != null)
        {
            avatarFrame = Box(bubble, "AvatarFrame", Brass, Vector2.zero, new Vector2(AvatarSize + 6f, AvatarSize + 6f), bottom, new Vector2(0.5f, 0.5f)).rectTransform;
            avatarFrame.GetComponent<Image>().sprite = UiShapes.Circle;
            var mask = Box(avatarFrame, "Mask", new Color(0.12f, 0.15f, 0.22f), Vector2.zero, new Vector2(AvatarSize, AvatarSize), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f));
            mask.sprite = UiShapes.Circle;
            mask.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            avatar = new GameObject("Avatar", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            avatar.transform.SetParent(mask.transform, false);
            avatar.sprite = set.portrait;
            avatar.preserveAspect = true;
            avatar.raycastTarget = false;
            var r = avatar.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 0.5f);
            r.pivot = new Vector2(0.5f, 0.5f);
            r.sizeDelta = new Vector2(AvatarSize * 1.12f, AvatarSize * 1.12f);
        }
        FitPage("");
    }

    static readonly Color Navy = new Color(0.075f, 0.095f, 0.15f, 0.96f);
    static readonly Color Brass = new Color(0.86f, 0.68f, 0.34f);
    static readonly Color Cream = new Color(0.97f, 0.94f, 0.87f);
    const float PanelW = 700f, AvatarSize = 92f, Pad = 24f, TailX = -230f;
    // With his face at the left, the title and his words start further right.
    const float TextLeft = Pad + AvatarSize + 26f, LineWidth = PanelW - TextLeft - Pad - 6f;
    RectTransform paperRect, ruleRect, titleRect, shadowRect, borderRect, sheenRect, avatarFrame, promptRect, arrow;
    CanvasGroup continueGroup;
    Text keyText;
    bool pageDone;
    Image avatar;

    static RectTransform Rounded(RectTransform parent, string name, Color c, bool soft)
    {
        var img = UiShapes.Panel(parent, name, c, soft);
        var r = img.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 0f);
        r.pivot = new Vector2(0.5f, 0f);
        return r;
    }

    /// <summary>
    /// Sizes the panel to the whole page before it types out, so it never grows mid-line and a long page never spills
    /// out of it: the name and rule ride the top edge, the continue prompt sits in the bottom right corner.
    /// </summary>
    void FitPage(string page)
    {
        if (paperRect == null) return;
        float h = lineText.cachedTextGeneratorForLayout.GetPreferredHeight(page, lineText.GetGenerationSettings(new Vector2(LineWidth, 0f))) / lineText.pixelsPerUnit;
        h = Mathf.Max(36f, h);
        const float top = 74f, foot = 54f; // room for the name above the words and the prompt below them
        float panelH = Mathf.Max(AvatarSize + Pad * 2f + 10f, h + top + foot);
        float baseY = 22f, left = -PanelW * 0.5f;

        paperRect.anchoredPosition = new Vector2(0f, baseY);
        paperRect.sizeDelta = new Vector2(PanelW, panelH);
        borderRect.anchoredPosition = new Vector2(0f, baseY - 2f);
        borderRect.sizeDelta = new Vector2(PanelW + 4f, panelH + 4f);
        sheenRect.anchoredPosition = new Vector2(0f, baseY + panelH - 30f);
        sheenRect.sizeDelta = new Vector2(PanelW - 8f, 26f);
        shadowRect.anchoredPosition = new Vector2(8f, baseY - 14f);
        shadowRect.sizeDelta = new Vector2(PanelW + 30f, panelH + 26f);

        float textCx = left + TextLeft + LineWidth * 0.5f;
        titleRect.anchoredPosition = new Vector2(left + TextLeft + 150f, baseY + panelH - Pad - 12f);
        ruleRect.anchoredPosition = new Vector2(left + TextLeft + 150f, baseY + panelH - Pad - 32f);
        if (avatarFrame != null) avatarFrame.anchoredPosition = new Vector2(left + Pad + AvatarSize * 0.5f, baseY + panelH - Pad - AvatarSize * 0.5f);
        lineRect.sizeDelta = new Vector2(LineWidth, h);
        lineHome = new Vector2(textCx, baseY + panelH - top - h * 0.5f);
        lineRect.anchoredPosition = lineHome;
        promptRect.anchoredPosition = new Vector2(PanelW * 0.5f - 110f, baseY + 26f);
        bubble.sizeDelta = new Vector2(PanelW, panelH + baseY);
    }

    static Image Box(RectTransform parent, string name, Color c, Vector2 pos, Vector2 size, Vector2 anchor, Vector2 pivot)
    {
        var img = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.transform.SetParent(parent, false);
        img.color = c;
        img.raycastTarget = false;
        var r = img.rectTransform;
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = pivot; r.anchoredPosition = pos; r.sizeDelta = size;
        return img;
    }

    static Text Label(RectTransform parent, Font font, int size, Color c, Vector2 pos, Vector2 box, TextAnchor a, Vector2 anchor)
    {
        var t = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.transform.SetParent(parent, false);
        t.font = font; t.fontSize = size; t.color = c; t.alignment = a;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        var r = t.rectTransform;
        r.anchorMin = r.anchorMax = anchor;
        r.pivot = new Vector2(0.5f, 0.5f); r.anchoredPosition = pos; r.sizeDelta = box;
        return t;
    }
}
