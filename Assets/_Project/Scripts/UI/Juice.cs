using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Game juice (mentor: "the game is quite repetitive and the game juice is missing"). Feedback when something
/// happens, built in code and added at runtime so no scene or teammate script changes:
///   An order obeyed:   a burst of gold sparks off the station, a word that pops up and floats away ("DONE!",
///                      "SMARTLY!" on a quick one) and a small camera kick.
///   A fake caught or a station breaking: red sparks and a harder shake.
///   A side job solved: a teal burst over the prop (SideJobs calls Burst).
/// Everything is short (under a second) so it never covers the next order. Owner: Anadi.
/// </summary>
[DefaultExecutionOrder(200)] // after AutoFollowCamera and GameplayCameraRig, so the kick lands on the final pose
public class Juice : MonoBehaviour
{
    public static Juice Instance { get; private set; }

    static readonly Color Gold = new Color(1f, 0.8f, 0.35f);
    static readonly Color Bad = new Color(1f, 0.3f, 0.22f);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded -= OnLoaded;
        SceneManager.sceneLoaded += OnLoaded;
    }

    static void OnLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Ship" || Instance != null) return;
        new GameObject("[Juice]").AddComponent<Juice>();
    }

    class Spark { public Transform t; public Vector3 v; public float life, max; public Material m; }
    class Pop { public RectTransform rt; public Text text; public Vector3 at; public float age; }

    readonly List<Spark> sparks = new List<Spark>();
    readonly Stack<Transform> sparkPool = new Stack<Transform>();
    readonly List<Pop> pops = new List<Pop>();
    readonly Dictionary<Color, Material> mats = new Dictionary<Color, Material>();
    Mesh cube;
    float trauma;
    Canvas canvas;
    Font font;

    void Awake()
    {
        Instance = this;
        var tmp = GameObject.CreatePrimitive(PrimitiveType.Cube);
        cube = tmp.GetComponent<MeshFilter>().sharedMesh;
        Destroy(tmp);
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }

    void OnEnable()
    {
        GameEvents.OrderResolved += OnResolved;
        GameEvents.SmartlyDone += OnSmart;
        GameEvents.FakeNoticed += OnFake;
        GameEvents.StationBroken += OnBroken;
        GameEvents.StationRepaired += OnRepaired;
    }

    void OnDisable()
    {
        GameEvents.OrderResolved -= OnResolved;
        GameEvents.SmartlyDone -= OnSmart;
        GameEvents.FakeNoticed -= OnFake;
        GameEvents.StationBroken -= OnBroken;
        GameEvents.StationRepaired -= OnRepaired;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        foreach (var m in mats.Values) if (m != null) Destroy(m);
    }

    // ---------- Events ----------

    static Vector3? StationAt(StationType type)
    {
        var s = StationRegistry.Get(type);
        return s != null ? s.Position : (Vector3?)null;
    }

    void OnResolved(ActiveOrder o, Choice c)
    {
        if (o?.Data == null) return;
        var at = StationAt(o.Data.CheckStation);
        if (at == null) return;
        if (c == Choice.Obey) { Burst(at.Value + Vector3.up, Gold, 26); Word(at.Value, "DONE!", Gold); Kick(0.35f); }
        else if (c == Choice.Refuse) Word(at.Value, "REFUSED", new Color(0.7f, 0.85f, 1f));
        else if (c == Choice.Expired) Word(at.Value, "TOO LATE", Bad);
    }

    void OnSmart(ActiveOrder o, int streak)
    {
        var at = o?.Data != null ? StationAt(o.Data.CheckStation) : null;
        if (at == null) return;
        Burst(at.Value + Vector3.up * 1.2f, new Color(1f, 0.95f, 0.6f), 30);
        Word(at.Value + Vector3.up * 0.5f, streak >= 3 ? $"SMARTLY x{streak}!" : "SMARTLY!", new Color(1f, 0.95f, 0.6f));
    }

    void OnFake(ActiveOrder o)
    {
        var at = o?.Data != null ? StationAt(o.Data.CheckStation) : null;
        if (at != null) { Burst(at.Value + Vector3.up, Bad, 18); Word(at.Value, "CAUGHT!", Bad); }
        Kick(0.6f);
    }

    void OnBroken(StationType type, ICrewActor by)
    {
        var at = StationAt(type);
        if (at != null) Burst(at.Value + Vector3.up * 1.2f, new Color(1f, 0.55f, 0.15f), 34, 4.5f);
        Kick(0.7f);
    }

    void OnRepaired(StationType type, ICrewActor by)
    {
        var at = StationAt(type);
        if (at != null) { Burst(at.Value + Vector3.up, new Color(0.4f, 1f, 0.5f), 20); Word(at.Value, "FIXED!", new Color(0.4f, 1f, 0.5f)); }
    }

    // ---------- Effects ----------

    /// <summary>A small camera kick; 0..1, stacks up to 1.</summary>
    public void Kick(float amount) => trauma = Mathf.Min(1f, trauma + amount);

    /// <summary>Little glowing chips that fly up and out, fall and shrink away.</summary>
    public void Burst(Vector3 at, Color color, int count, float speed = 3.2f)
    {
        var m = Mat(color);
        for (int i = 0; i < count; i++)
        {
            var t = sparkPool.Count > 0 ? sparkPool.Pop() : NewSpark();
            t.gameObject.SetActive(true);
            t.position = at + Random.insideUnitSphere * 0.25f;
            t.rotation = Random.rotation;
            t.GetComponent<MeshRenderer>().sharedMaterial = m;
            var dir = (Random.insideUnitSphere + Vector3.up * 1.3f).normalized;
            float life = Random.Range(0.55f, 0.95f);
            sparks.Add(new Spark { t = t, v = dir * speed * Random.Range(0.6f, 1.2f), life = life, max = life });
        }
    }

    /// <summary>A word that pops up over a spot, overshoots its size, then floats up and fades.</summary>
    public void Word(Vector3 at, string text, Color color)
    {
        if (canvas == null) BuildCanvas();
        var t = new GameObject("Pop", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
        t.rectTransform.SetParent(canvas.transform, false);
        t.rectTransform.sizeDelta = new Vector2(500f, 90f);
        t.font = font; t.fontSize = 46; t.fontStyle = FontStyle.Bold; t.color = color; t.text = text;
        t.alignment = TextAnchor.MiddleCenter;
        t.raycastTarget = false;
        var o = t.gameObject.AddComponent<Outline>();
        o.effectColor = new Color(0f, 0f, 0f, 0.8f);
        o.effectDistance = new Vector2(3f, -3f);
        pops.Add(new Pop { rt = t.rectTransform, text = t, at = at + Vector3.up * 2.2f });
    }

    void Update()
    {
        float dt = Time.deltaTime;
        for (int i = sparks.Count - 1; i >= 0; i--)
        {
            var s = sparks[i];
            s.life -= dt;
            if (s.life <= 0f || s.t == null)
            {
                if (s.t != null) { s.t.gameObject.SetActive(false); sparkPool.Push(s.t); }
                sparks.RemoveAt(i);
                continue;
            }
            s.v += Physics.gravity * 0.6f * dt;
            s.v *= 1f - 1.5f * dt;
            s.t.position += s.v * dt;
            s.t.Rotate(400f * dt, 230f * dt, 0f, Space.Self);
            s.t.localScale = Vector3.one * 0.07f * Mathf.Clamp01(s.life / s.max * 1.6f);
        }

        var cam = Camera.main;
        var rect = canvas != null ? (RectTransform)canvas.transform : null;
        for (int i = pops.Count - 1; i >= 0; i--)
        {
            var p = pops[i];
            p.age += dt;
            if (p.age > 1.3f || p.rt == null) { if (p.rt != null) Destroy(p.rt.gameObject); pops.RemoveAt(i); continue; }
            // Back-out pop: 0 -> 1.25 -> 1 in a quarter second, then drift up and fade.
            float k = Mathf.Clamp01(p.age / 0.25f);
            float scale = k < 1f ? 1f + 0.25f * Mathf.Sin(k * Mathf.PI) - (1f - k) : 1f;
            p.rt.localScale = Vector3.one * Mathf.Max(0f, scale);
            var c = p.text.color; c.a = 1f - Mathf.Clamp01((p.age - 0.8f) / 0.5f); p.text.color = c;
            Vector3 world = p.at + Vector3.up * p.age * 0.6f;
            var sp = cam != null ? cam.WorldToScreenPoint(world) : Vector3.back;
            p.rt.gameObject.SetActive(sp.z > 0f);
            if (sp.z > 0f && RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, sp, null, out var local))
                p.rt.anchoredPosition = local;
        }
    }

    void LateUpdate()
    {
        if (trauma <= 0f) return;
        trauma = Mathf.Max(0f, trauma - Time.deltaTime * 1.8f);
        float shake = trauma * trauma; // trauma squared: small kicks stay small
        float t = Time.time * 25f;
        foreach (var cam in Camera.allCameras)
        {
            if (cam == null || !cam.TryGetComponent<AutoFollowCamera>(out var f) || !f.isActiveAndEnabled) continue;
            var tr = cam.transform;
            tr.position += tr.right * (Mathf.PerlinNoise(t, 1.7f) - 0.5f) * 0.18f * shake
                         + tr.up * (Mathf.PerlinNoise(3.1f, t) - 0.5f) * 0.18f * shake;
            tr.rotation *= Quaternion.Euler(0f, 0f, (Mathf.PerlinNoise(t, 5.3f) - 0.5f) * 4f * shake);
        }
    }

    Transform NewSpark()
    {
        var go = new GameObject("Spark", typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(transform, false);
        go.GetComponent<MeshFilter>().sharedMesh = cube;
        var r = go.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    Material Mat(Color c)
    {
        if (mats.TryGetValue(c, out var m) && m != null) return m;
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        m = new Material(shader) { color = c };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        return mats[c] = m;
    }

    void BuildCanvas()
    {
        canvas = new GameObject("JuiceCanvas", typeof(Canvas), typeof(CanvasScaler)).GetComponent<Canvas>();
        canvas.transform.SetParent(transform, false);
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 40;
        var scaler = canvas.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
    }
}
