using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Optional jobs look optional (mentor: "give the optional tasks a different coloured outline, you can't tell them
/// apart"; and of the lamp: "first of all I couldn't find it"). Captain's stations glow gold when you come near;
/// side-job props (crates, locker, signal box, safe and its clues) glow teal instead. The side job on offer also gets
/// a teal "OPTIONAL" marker floating over the place to go next, seen from across the deck, so it can be found.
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
                    p.t.gameObject.AddComponent<OptionalGlow>().Setup(optionalOutline);

        UpdateMarker();
    }

    /// <summary>A floating teal marker over where the current side job sends you next.</summary>
    void UpdateMarker()
    {
        var job = Current;
        Transform target = job != null && !job.Done ? job.Lock : null;
        if (target == null)
        {
            if (markerGroup != null) markerGroup.alpha = Mathf.MoveTowards(markerGroup.alpha, 0f, Time.deltaTime * 3f);
            return;
        }
        if (marker == null) BuildMarker();
        var cam = Camera.main;
        float distance = cam != null ? Vector3.Distance(cam.transform.position, target.position) : 10f;
        // Close by, the prop's own outline and prompt take over.
        markerGroup.alpha = Mathf.MoveTowards(markerGroup.alpha, distance > 4.5f ? 1f : 0f, Time.deltaTime * 3f);
        marker.position = target.position + Vector3.up * (3.4f + 0.12f * Mathf.Sin(Time.time * 3f)); // over the lamp post
        if (cam != null)
        {
            marker.rotation = Quaternion.LookRotation(marker.position - cam.transform.position);
            marker.localScale = Vector3.one * Mathf.Clamp(distance * 0.0006f, 0.003f, 0.012f); // about the same size on screen near or far
        }
        markerText.text = $"OPTIONAL\n<size=34>{job.Title}</size>";
    }

    void BuildMarker()
    {
        var canvas = new GameObject("OptionalMarker", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 50;
        marker = (RectTransform)canvas.transform;
        marker.SetParent(transform, false);
        marker.sizeDelta = new Vector2(900f, 200f);
        markerGroup = canvas.GetComponent<CanvasGroup>();
        markerGroup.alpha = 0f;
        markerGroup.blocksRaycasts = false;
        markerText = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        markerText.rectTransform.SetParent(marker, false);
        markerText.rectTransform.anchorMin = Vector2.zero;
        markerText.rectTransform.anchorMax = Vector2.one;
        markerText.rectTransform.offsetMin = markerText.rectTransform.offsetMax = Vector2.zero;
        markerText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        markerText.fontSize = 52;
        markerText.fontStyle = FontStyle.Bold;
        markerText.alignment = TextAnchor.MiddleCenter;
        markerText.color = OptionalTeal;
        markerText.supportRichText = true;
        var o = markerText.gameObject.AddComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.85f);
        o.effectDistance = new Vector2(2f, -2f);
    }

    /// <summary>The teal outline on one side-job prop: grows in as a player comes within a few metres, pulsing.</summary>
    class OptionalGlow : MonoBehaviour
    {
        Material outline;
        float shown;

        public void Setup(Material shared)
        {
            outline = new Material(shared);
            foreach (var r in GetComponentsInChildren<MeshRenderer>())
            {
                var mats = r.sharedMaterials;
                var with = new Material[mats.Length + 1];
                mats.CopyTo(with, 0);
                with[mats.Length] = outline;
                r.sharedMaterials = with;
            }
        }

        void OnDestroy() { if (outline != null) Destroy(outline); }

        void Update()
        {
            if (outline == null) return;
            float best = float.MaxValue;
            foreach (var c in CrewRegistry.All)
                if (!c.IsBot) best = Mathf.Min(best, Flat(c.Position - transform.position));
            shown = Mathf.MoveTowards(shown, best < 4f ? 1f : 0f, Time.unscaledDeltaTime * 4f);
            float pulse = 0.8f + 0.2f * Mathf.Sin(Time.unscaledTime * 4f);
            outline.SetFloat("_OutlineWidth", 2.4f * Mathf.SmoothStep(0f, 1f, shown) * pulse);
        }
    }
}
