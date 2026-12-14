using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Carry orders you can't miss (mentor playtest: with two tasks at once the Captain's log at the wheel went unnoticed,
/// and "judges play once; if they miss it they'll mark it as a bug"). The log and the passenger list were a flat grey
/// card hovering over the station. On Ship load each CarryItem becomes a proper book (leather cover, cream pages)
/// with a gold outline, and while its order is live and nobody holds it, it bobs and turns, the outline pulses and a
/// label floats over it: "E  Pick up the Captain's log". The prompt and E-at-the-desk fixes live in Interactor.
/// Runtime only; scenes untouched. Owner: Anadi.
/// </summary>
public class CarryGuide : MonoBehaviour
{
    static readonly Color Gold = new Color(1f, 0.8f, 0.35f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded -= OnLoaded;
        SceneManager.sceneLoaded += OnLoaded;
    }

    static void OnLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Ship") return;
        foreach (var item in FindObjectsByType<CarryItem>(FindObjectsInactive.Include))
            if (item.GetComponent<CarryGuide>() == null) item.gameObject.AddComponent<CarryGuide>();
    }

    CarryItem item;
    Transform book;
    Material outline;
    RectTransform label;
    Text labelText;
    CanvasGroup labelGroup;
    float shown;

    /// <summary>True while its order is live and the item waits to be picked up (for checks).</summary>
    public bool Calling { get; private set; }

    void Start()
    {
        item = GetComponent<CarryItem>();
        BuildBook();
        BuildLabel();
    }

    void BuildBook()
    {
        // The flat card becomes a book of its own size, a little bigger so it reads from across the bridge.
        var flat = GetComponent<MeshRenderer>();
        if (flat != null) flat.enabled = false;
        transform.localScale = Vector3.one; // the card's own squash only shaped the hidden cube; the book is in metres
        book = new GameObject("Book").transform;
        book.SetParent(transform, false);
        bool log = name == "CaptainsLog";
        var cover = log ? new Color(0.42f, 0.16f, 0.1f) : new Color(0.16f, 0.25f, 0.4f);
        Piece(book, new Vector3(0f, 0f, 0f), new Vector3(0.36f, 0.035f, 0.46f), cover);           // back cover
        Piece(book, new Vector3(0.005f, 0.035f, 0f), new Vector3(0.34f, 0.04f, 0.44f), new Color(0.95f, 0.91f, 0.8f)); // pages
        Piece(book, new Vector3(0f, 0.07f, 0f), new Vector3(0.36f, 0.035f, 0.46f), cover);        // front cover
        Piece(book, new Vector3(-0.175f, 0.035f, 0f), new Vector3(0.03f, 0.1f, 0.46f), cover * 0.8f); // spine
        Piece(book, new Vector3(0.02f, 0.09f, 0f), new Vector3(0.16f, 0.004f, 0.22f), Gold);      // gold plate on the cover

        var template = FindAnyObjectByType<InteractHighlight>();
        if (template != null && template.outlineTemplate != null)
        {
            outline = new Material(template.outlineTemplate);
            outline.SetColor("_OutlineColor", Gold);
            outline.SetFloat("_OutlineWidth", 0f);
            foreach (var r in book.GetComponentsInChildren<MeshRenderer>())
                r.sharedMaterials = new[] { r.sharedMaterial, outline };
        }
    }

    static void Piece(Transform parent, Vector3 pos, Vector3 size, Color c)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        var m = new Material(shader) { color = c };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.3f);
        go.GetComponent<MeshRenderer>().sharedMaterial = m;
    }

    void BuildLabel()
    {
        var canvas = new GameObject("PickUpLabel", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 45;
        label = (RectTransform)canvas.transform;
        label.SetParent(null, false); // not under the item: it mustn't follow the carrier's hands or inherit the scale
        label.sizeDelta = new Vector2(700f, 160f);
        labelGroup = canvas.GetComponent<CanvasGroup>();
        labelGroup.alpha = 0f;
        labelGroup.blocksRaycasts = false;
        var bg = new GameObject("Back", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        bg.rectTransform.SetParent(label, false);
        bg.rectTransform.sizeDelta = new Vector2(560f, 110f);
        bg.sprite = UiShapes.Rounded;
        bg.type = Image.Type.Sliced;
        bg.color = new Color(0.07f, 0.08f, 0.1f, 0.82f);
        labelText = new GameObject("Text", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        labelText.rectTransform.SetParent(label, false);
        labelText.rectTransform.sizeDelta = new Vector2(700f, 160f);
        labelText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        labelText.fontSize = 44;
        labelText.fontStyle = FontStyle.Bold;
        labelText.alignment = TextAnchor.MiddleCenter;
        labelText.color = Gold;
        labelText.supportRichText = true;
        var arrow = new GameObject("Arrow", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        arrow.rectTransform.SetParent(label, false);
        arrow.rectTransform.anchoredPosition = new Vector2(0f, -78f);
        arrow.rectTransform.sizeDelta = new Vector2(34f, 34f);
        arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
        arrow.color = Gold;
    }

    void OnDestroy()
    {
        if (label != null) Destroy(label.gameObject);
        if (outline != null) Destroy(outline);
    }

    /// <summary>The live order this item belongs to, if any, and whoever holds it.</summary>
    ActiveOrder Live()
    {
        var od = OrderDirector.Instance;
        if (od == null || item == null || item.Order == null) return null;
        foreach (var o in od.Active) if (o.Data == item.Order) return o;
        return null;
    }

    void LateUpdate()
    {
        if (item == null || book == null) return;
        var order = Live();
        Calling = order != null && !item.IsCarried;
        shown = Mathf.MoveTowards(shown, Calling ? 1f : 0f, Time.deltaTime * 3f);

        // Bob and slowly turn while it waits; still in the carrier's hands.
        float t = Time.time;
        book.localPosition = Vector3.up * (0.08f * shown * Mathf.Sin(t * 2.4f));
        book.localRotation = Quaternion.Euler(0f, shown > 0.01f ? t * 40f : 0f, 0f);
        if (outline != null) outline.SetFloat("_OutlineWidth", (0.6f + 2.4f * shown) * (0.8f + 0.2f * Mathf.Sin(t * 5f)));

        var cam = Camera.main;
        if (label == null || cam == null) return;
        float distance = Vector3.Distance(cam.transform.position, transform.position);
        labelGroup.alpha = Mathf.MoveTowards(labelGroup.alpha, Calling ? 1f : 0f, Time.deltaTime * 4f);
        if (labelGroup.alpha <= 0f) return;
        label.position = transform.position + Vector3.up * (0.75f + 0.06f * Mathf.Sin(t * 3f));
        label.rotation = Quaternion.LookRotation(label.position - cam.transform.position);
        label.localScale = Vector3.one * Mathf.Clamp(distance * 0.00055f, 0.0016f, 0.006f);
        var who = order?.Assignee as Component;
        string key = HudText.KeyFor(HudText.Key.Interact, who);
        string what = name == "CaptainsLog" ? "the Captain's log" : name == "PassengerList" ? "the passenger list" : "this";
        string whose = who != null && order.Assignee.IsBot ? $"{CrewRegistry.SeatName(order.Assignee.Seat)}'s job" : "";
        labelText.text = whose.Length > 0 ? $"{whose}\n<size=30>{what}</size>" : $"{key}  Pick up\n<size=30>{what}</size>";
    }
}
