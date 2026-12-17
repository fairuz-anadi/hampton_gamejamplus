using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Optional jobs look optional (mentor: "give the optional tasks a different coloured outline, you can't tell them
/// apart"; and of the lamp: "first of all I couldn't find it"). Captain's stations glow gold when you come near;
/// side-job props (crates, locker, signal box, safe and its clues) glow teal instead. The side job on offer also gets
/// a teal pointer on the screen to the place to go next, and its outline shows from any distance, so it can be found.
/// </summary>
public partial class SideJobs
{
    public static readonly Color OptionalTeal = new Color(0.25f, 0.92f, 0.86f);

    Material optionalOutline;
    readonly System.Collections.Generic.HashSet<Transform> outlined = new System.Collections.Generic.HashSet<Transform>();
    RectTransform marker;
    Text markerText;
    CanvasGroup markerGroup;

    void MarkOptional()
    {
        // Outline every side-job prop once (props are added as the jobs build).
        if (optionalOutline == null)
        {
            var template = FindAnyObjectByType<InteractHighlight>();
            if (template != null && template.outlineTemplate != null)
            {
                optionalOutline = new Material(template.outlineTemplate);
                optionalOutline.SetColor("_OutlineColor", OptionalTeal);
                optionalOutline.SetFloat("_OutlineWidth", 0f);
            }
        }
        if (optionalOutline != null)
            foreach (var p in props)
                if (p.t != null && outlined.Add(p.t))
                {
                    var prop = p.t;
                    prop.gameObject.AddComponent<OptionalGlow>().Setup(optionalOutline,
                        () => { var job = Current; return job != null && !job.Done && job.Lock == prop; });
                }

        UpdateMarker();
    }

    /// <summary>
    /// A teal pointer on the screen itself (mentor, second round: "I can't find the flashing lamp"; the old marker
    /// hung in the world, so from inside the ship a wall hid it). On screen it sits over the place to go; off screen it
    /// waits at the edge with an arrow toward it. Names the place and how far it is.
    /// </summary>
    void UpdateMarker()
    {
        var job = Current;
        var cam = Camera.main;
        Component who = null;
        float metres = float.MaxValue;
        Transform target = job != null && !job.Done ? job.Lock : null;
        if (target != null)
            foreach (var c in CrewRegistry.All)
                if (!c.IsBot && c is Component comp && Flat(c.Position - target.position) < metres) { metres = Flat(c.Position - target.position); who = comp; }

        bool covered = Time.timeScale == 0f || ChartView.IsOpen || ClueCloseUp.IsOpen || CaptainTalk.IsOpen || SignalGame.IsOpen;
        bool show = target != null && who != null && cam != null && !covered && metres > 3f; // close by, the outline and prompt do it
        if (marker == null) { if (!show) return; BuildMarker(); }
        markerGroup.alpha = Mathf.MoveTowards(markerGroup.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 4f);
        if (!show) return;

        bool lamp = job.Code == lampCode && lampBulb != null;
        Vector3 world = lamp ? lampBulb.transform.position + Vector3.up * 0.7f : target.position + Vector3.up * 2f;
        Vector3 vp = cam.WorldToViewportPoint(world);
        bool behind = vp.z < 0f;
        if (behind) { vp.x = 1f - vp.x; vp.y = 1f - vp.y; }
        Vector2 size = markerCanvas.rect.size;
        var pos = new Vector2((vp.x - 0.5f) * size.x, (vp.y - 0.5f) * size.y);
        // Inside the edges TaskPointer uses, so the two never sit on top of each other there.
        float halfW = size.x * 0.5f - 230f, top = size.y * 0.5f - 430f, bottom = -size.y * 0.5f + 420f;
        bool onScreen = !behind && Mathf.Abs(pos.x) < halfW && pos.y > bottom && pos.y < size.y * 0.5f - 300f;
        if (!onScreen)
        {
            var mid = new Vector2(0f, (top + bottom) * 0.5f);
            var dir = pos - mid;
            if (behind && dir.y > 0f) dir.y = -dir.y;
            if (dir.sqrMagnitude < 1f) dir = Vector2.down;
            float sx = dir.x != 0f ? halfW / Mathf.Abs(dir.x) : float.MaxValue;
            float sy = dir.y > 0f ? (top - mid.y) / dir.y : dir.y < 0f ? (bottom - mid.y) / dir.y : float.MaxValue;
            pos = mid + dir * Mathf.Min(sx, sy);
            markerArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);
        }
        else markerArrow.localRotation = Quaternion.Euler(0f, 0f, -90f); // pointing down at it
        marker.anchoredPosition = pos;
        marker.localScale = Vector3.one * (1f + 0.06f * Mathf.Sin(Time.unscaledTime * 4f));
        string place = lamp ? "FLASHING LAMP" : job.Title.ToUpperInvariant();
        markerText.text = $"{place}\n<size=20>optional  ·  {Mathf.RoundToInt(metres)} m</size>";
    }

    RectTransform markerCanvas, markerArrow;

    void BuildMarker()
    {
        var canvas = new GameObject("OptionalMarker", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 29; // under TaskPointer: the Captain's order comes first
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        markerCanvas = (RectTransform)canvas.transform;

        marker = new GameObject("Marker", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
        marker.SetParent(markerCanvas, false);
        marker.sizeDelta = new Vector2(60f, 60f);
        markerGroup = marker.GetComponent<CanvasGroup>();
        markerGroup.alpha = 0f;
        markerGroup.blocksRaycasts = false;

        Image Dot(RectTransform parent, float across, Color c)
        {
            var img = new GameObject("Dot", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.rectTransform.SetParent(parent, false);
            img.rectTransform.sizeDelta = new Vector2(across, across);
            img.sprite = UiShapes.Circle;
            img.color = c;
            img.raycastTarget = false;
            return img;
        }
        var dark = new Color(0.05f, 0.1f, 0.13f, 0.9f);
        // The arrow turns round the dot: a square on its corner, half hidden behind it, reads as a pin's tip.
        markerArrow = new GameObject("Arrow", typeof(RectTransform)).GetComponent<RectTransform>();
        markerArrow.SetParent(marker, false);
        foreach (var (across, colour) in new[] { (30f, dark), (22f, OptionalTeal) })
        {
            var tip = Dot(markerArrow, across, colour);
            tip.sprite = null;
            tip.rectTransform.anchoredPosition = new Vector2(24f, 0f);
            tip.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        }
        Dot(marker, 54f, dark);
        Dot(marker, 46f, OptionalTeal);
        Dot(marker, 34f, dark);
        Dot(marker, 16f, OptionalTeal);

        markerText = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        markerText.rectTransform.SetParent(marker, false);
        markerText.rectTransform.sizeDelta = new Vector2(420f, 64f);
        markerText.rectTransform.anchoredPosition = new Vector2(0f, 70f);
        var theme = UiTheme.Load();
        markerText.font = theme != null && theme.body != null ? theme.body : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        markerText.fontSize = 26;
        markerText.alignment = TextAnchor.MiddleCenter;
        markerText.color = OptionalTeal;
        markerText.supportRichText = true;
        markerText.verticalOverflow = VerticalWrapMode.Overflow;
        markerText.raycastTarget = false;
        var o = markerText.gameObject.AddComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.9f);
        o.effectDistance = new Vector2(1.5f, -1.5f);
    }

    /// <summary>The teal outline on one side-job prop: grows in as a player comes within a few metres,
    /// pulsing. The job on offer keeps it on from any distance.</summary>
    class OptionalGlow : MonoBehaviour
    {
        Material outline;
        float shown;
        System.Func<bool> always;

        public void Setup(Material shared, System.Func<bool> onFromAfar)
        {
            always = onFromAfar;
            outline = new Material(shared);
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                if (r.GetComponent<TextMesh>() != null) continue;
                if (r.name == "Lamp") { lampBody = r; continue; } // BlinkLamp swaps its material: outlined on its own
                var mats = r.sharedMaterials;
                var with = new Material[mats.Length + 1];
                mats.CopyTo(with, 0);
                with[mats.Length] = outline;
                r.sharedMaterials = with;
            }
            if (lampBody == null) return;
            var hull = new GameObject("LampOutline", typeof(MeshFilter), typeof(MeshRenderer));
            hull.transform.SetParent(lampBody.transform, false);
            hull.GetComponent<MeshFilter>().sharedMesh = lampBody.GetComponent<MeshFilter>().sharedMesh;
            var hr = hull.GetComponent<MeshRenderer>();
            hr.sharedMaterial = outline;
            hr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        MeshRenderer lampBody;

        void OnDestroy() { if (outline != null) Destroy(outline); }

        void Update()
        {
            if (outline == null) return;
            float best = float.MaxValue;
            foreach (var c in CrewRegistry.All)
                if (!c.IsBot) best = Mathf.Min(best, Flat(c.Position - transform.position));
            shown = Mathf.MoveTowards(shown, best < 4f || (always != null && always()) ? 1f : 0f, Time.unscaledDeltaTime * 4f);
            float pulse = 0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * 4f);
            outline.SetFloat("_OutlineWidth", 2.4f * Mathf.SmoothStep(0f, 1f, shown) * pulse);
        }
    }
}
