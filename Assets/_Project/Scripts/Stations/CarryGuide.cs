using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Carry orders you can't miss (mentor playtest: with two tasks at once the Captain's log at the wheel went unnoticed,
/// and "judges play once; if they miss it they'll mark it as a bug"). The log and the passenger list were a flat grey
/// card hovering over the station. On Ship load each CarryItem becomes a proper book (leather cover, cream pages)
/// lying on a table: the log on a little stand beside the wheel, the list on the wireless desk (second round: "why is this
/// still floating? keep it on the table and point at it"). While its order is live and nobody holds it, it gets a
/// gold outline, a yellow circle round it and a label: "E  Pick up the Captain's log". Otherwise it just lies there. The prompt and E-at-the-desk fixes live in Interactor.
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
            if (item.GetComponent<CarryGuide>() == null)
            {
                RestOnTable(item); // now, before CrewRoster bakes the NavMesh: the crew walk round the stand
                item.gameObject.AddComponent<CarryGuide>();
            }
    }

    const float StandTop = 0.84f, DeskTop = 0.9f, HalfCover = 0.0175f;

    static void RestOnTable(CarryItem item)
    {
        bool log = item.name == "CaptainsLog";
        var station = GameObject.Find(log ? "Station_Wheel" : item.name == "PassengerList" ? "Station_Wireless" : "");
        if (station == null) return;
        var s = station.transform;
        // Station-local: beside the wheel, between it and the binnacle; on the desk's front edge, under the dials.
        var at = log ? new Vector3(-1.5f, StandTop, -0.1f) : new Vector3(0.36f, DeskTop, 0.45f);
        if (log) BuildStand(s, new Vector3(at.x, 0f, at.z));
        item.SetHome(s.TransformPoint(at + Vector3.up * (HalfCover + 0.002f)), s.rotation * Quaternion.Euler(0f, log ? 14f : -8f, 0f));
    }

    /// <summary>A small wooden reading stand in the wheel's own wood.</summary>
    static void BuildStand(Transform station, Vector3 at)
    {
        var stand = new GameObject("LogStand").transform;
        stand.SetParent(station.parent, false); // not under the station: its gold outline is for the wheel
        stand.SetPositionAndRotation(station.TransformPoint(at), station.rotation);
        var pedestal = station.Find("Pedestal");
        var wood = pedestal != null ? pedestal.GetComponent<MeshRenderer>().sharedMaterial : null;
        void Wood(string part, Vector3 pos, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = part;
            DestroyImmediate(go.GetComponent<Collider>()); // gone before the NavMesh bake; one box for all of it below
            go.transform.SetParent(stand, false);
            go.transform.localPosition = pos;
            go.transform.localScale = size;
            if (wood != null) go.GetComponent<MeshRenderer>().sharedMaterial = wood;
        }
        Wood("Top", new Vector3(0f, StandTop - 0.025f, 0f), new Vector3(0.6f, 0.05f, 0.66f));
        Wood("Apron", new Vector3(0f, StandTop - 0.09f, 0f), new Vector3(0.48f, 0.08f, 0.54f));
        Wood("Leg", new Vector3(0f, 0.4f, 0f), new Vector3(0.14f, 0.7f, 0.14f));
        Wood("Foot", new Vector3(0f, 0.07f, 0f), new Vector3(0.42f, 0.06f, 0.42f));
        var body = stand.gameObject.AddComponent<BoxCollider>();
        body.center = new Vector3(0f, StandTop * 0.5f, 0f);
        body.size = new Vector3(0.5f, StandTop, 0.56f);
        var mod = stand.gameObject.AddComponent<Unity.AI.Navigation.NavMeshModifier>();
        mod.overrideArea = true;
        mod.area = UnityEngine.AI.NavMesh.GetAreaFromName("Not Walkable");
    }

    CarryItem item;
    Transform book;
    Material outline;
    RectTransform label;
    Text labelText;
    CanvasGroup labelGroup;
    RectTransform ring;
    CanvasGroup ringGroup;
    Material onTop;
    float shown;

    /// <summary>True while its order is live and the item waits to be picked up (for checks).</summary>
    public bool Calling { get; private set; }

    void Start()
    {
        item = GetComponent<CarryItem>();
        BuildBook();
        BuildLabel();
        BuildRing();
    }

    /// <summary>A yellow circle facing the camera round the book, drawn over whatever is in front of it.</summary>
    void BuildRing()
    {
        var canvas = new GameObject("PickUpRing", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup)).GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 44;
        ring = (RectTransform)canvas.transform;
        ring.sizeDelta = new Vector2(256f, 256f);
        ringGroup = canvas.GetComponent<CanvasGroup>();
        ringGroup.alpha = 0f;
        ringGroup.blocksRaycasts = false;
        onTop = new Material(Shader.Find("UI/Default"));
        onTop.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always);
        var img = new GameObject("Ring", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.rectTransform.SetParent(ring, false);
        img.rectTransform.sizeDelta = new Vector2(256f, 256f);
        img.sprite = RingSprite();
        img.material = onTop;
        img.color = new Color(1f, 0.85f, 0.2f);
        foreach (var g in label.GetComponentsInChildren<Image>()) g.material = onTop;
        // The label's letters stay on the normal material; they stand clear of the book.
    }

    static Sprite ringSprite;

    static Sprite RingSprite()
    {
        if (ringSprite != null) return ringSprite;
        const int size = 256;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "PickUpRing" };
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(size * 0.5f, size * 0.5f));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(6.5f - Mathf.Abs(d - 118f)))); // 13 px wide, soft edge
        }
        tex.Apply();
        return ringSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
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
        if (ring != null) Destroy(ring.gameObject);
        if (onTop != null) Destroy(onTop);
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

        // It lies still on its table; only the outline and the circle move.
        float t = Time.time;
        if (outline != null) outline.SetFloat("_OutlineWidth", 3f * shown * (0.8f + 0.2f * Mathf.Sin(t * 5f)));

        var cam = Camera.main;
        if (label == null || cam == null) return;
        float distance = Vector3.Distance(cam.transform.position, transform.position);
        // From across the ship the TaskPointer leads there; the circle and label take over in the room itself.
        bool call = Calling && distance < 14f;
        labelGroup.alpha = Mathf.MoveTowards(labelGroup.alpha, call ? 1f : 0f, Time.deltaTime * 4f);
        ringGroup.alpha = labelGroup.alpha;
        if (labelGroup.alpha <= 0f) return;
        ring.SetPositionAndRotation(transform.position + Vector3.up * 0.04f, cam.transform.rotation);
        ring.localScale = Vector3.one * ((0.86f + 0.07f * Mathf.Sin(t * 4f)) / 256f); // metres across
        label.position = transform.position + Vector3.up * (0.75f + 0.06f * Mathf.Sin(t * 3f));
        label.rotation = cam.transform.rotation; // square to the screen: aimed at the lens it leaned over near the edges
        label.localScale = Vector3.one * Mathf.Clamp(distance * 0.00055f, 0.0016f, 0.006f);
        var who = order?.Assignee as Component;
        string key = HudText.KeyFor(HudText.Key.Interact, who);
        string what = name == "CaptainsLog" ? "the Captain's log" : name == "PassengerList" ? "the passenger list" : "this";
        string whose = who != null && order.Assignee.IsBot ? $"{CrewRegistry.SeatName(order.Assignee.Seat)}'s job" : "";
        labelText.text = whose.Length > 0 ? $"{whose}\n<size=30>{what}</size>" : $"{key}  Pick up\n<size=30>{what}</size>";
    }
}
