using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>
/// Props between the camera and your character get out of the way (mentor: "the camera goes inside things in some
/// places in the game"). The follow camera passes through props on purpose (a playtest found it jammed against the
/// wheel's hub otherwise), and a sweep of 9,540 camera poses showed where that shows: the galley counters and stove,
/// the boiler, the foremast. Each frame, any prop whose box the camera sits in, or that stands across the line from
/// the camera to the character, draws only its shadow until the camera has passed (the same trick as RoofFade).
/// Walls, floors and ceilings are left to the camera's own collision and RoofFade. Runtime only. Owner: Anadi.
/// </summary>
[DefaultExecutionOrder(300)] // after AutoFollowCamera, GameplayCameraRig and Juice have placed the camera
public class CameraPropFade : MonoBehaviour
{
    const float MaxFootprint = 4.5f; // wider than this in both x and z is structure (decks, walls), not a prop
    const float NearPlane = 0.1f;
    const float LensMargin = 0.4f;   // a box this close to the lens is cut by the near plane

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Hook()
    {
        SceneManager.sceneLoaded -= OnLoaded;
        SceneManager.sceneLoaded += OnLoaded;
    }

    static void OnLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Ship" || FindAnyObjectByType<CameraPropFade>() != null) return;
        // The Ship camera cut everything closer than 0.3 m, and the corners of that cut reach 0.39 m: further than the
        // 0.22 m the follow camera keeps from walls, so a wall beside the lens opened up and showed the rooms behind it.
        var main = Camera.main;
        if (main != null) main.nearClipPlane = Mathf.Min(main.nearClipPlane, NearPlane);
        new GameObject("[CameraPropFade]").AddComponent<CameraPropFade>();
    }

    readonly List<MeshRenderer> candidates = new List<MeshRenderer>();
    readonly List<Collider> shapes = new List<Collider>(); // each candidate's own solid collider, or null
    readonly Dictionary<MeshRenderer, ShadowCastingMode> hidden = new Dictionary<MeshRenderer, ShadowCastingMode>();
    readonly HashSet<MeshRenderer> wanted = new HashSet<MeshRenderer>();
    readonly List<MeshRenderer> scratch = new List<MeshRenderer>();
    float nextRefresh;

    /// <summary>How many props are hidden right now (for checks).</summary>
    public int HiddenCount => hidden.Count;
    /// <summary>How many props it watches (for checks).</summary>
    public int Watching => candidates.Count;

    void Refresh()
    {
        candidates.Clear();
        shapes.Clear();
        foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
        {
            if (r is null || r.GetComponentInParent<ICrewActor>() != null || r.GetComponentInParent<Canvas>() != null) continue;
            var size = r.bounds.size;
            if (size.x > MaxFootprint && size.z > MaxFootprint) continue;
            if (size.y > 12f && (size.x > 1.5f || size.z > 1.5f)) continue; // hull sides and funnels
            float wide = Mathf.Max(size.x, size.z), thin = Mathf.Min(size.x, size.z);
            if (thin < 0.35f && wide > 1.8f && size.y > 1.5f) continue;     // a wall panel: hiding it shows the sea
            if (size.y < 0.3f && wide > 1.5f) continue;                      // a floor or ceiling slab
            if (r.transform.root.name.StartsWith("[")) continue;           // our own runtime effects (Juice sparks)
            candidates.Add(r);
            var c = r.GetComponent<Collider>();
            shapes.Add(c != null && !c.isTrigger && c.enabled ? c : null);
        }
    }

    void LateUpdate() => Apply();

    /// <summary>Hides what's in the way of every follow camera now. Checks call it after moving the camera by hand.</summary>
    public void Apply()
    {
        if (Time.time >= nextRefresh || candidates.Count == 0) { nextRefresh = Time.time + 5f; Refresh(); }

        wanted.Clear();
        foreach (var cam in Camera.allCameras)
        {
            // The camera, not its follow script: checks (and the finale rig) move it with the script switched off.
            if (cam == null || !cam.TryGetComponent<AutoFollowCamera>(out var follow) || follow.target == null) continue;
            Vector3 lens = cam.transform.position;
            Vector3 focus = follow.target.position + Vector3.up * follow.focusHeight;
            Vector3 toLens = lens - focus;
            float span = toLens.magnitude;
            if (span < 0.05f) continue;
            var fromFocus = new Ray(focus, toLens / span);
            var fromLens = new Ray(lens, -toLens / span);
            float near = cam.nearClipPlane + LensMargin;
            float reach = (span + 1f) * (span + 1f);
            for (int i = 0; i < candidates.Count; i++)
            {
                var r = candidates[i];
                if (r == null || !r.enabled) continue;
                var b = r.bounds;
                if (b.SqrDistance(lens) > reach && b.SqrDistance(focus) > reach) continue; // nowhere near
                bool hit = b.SqrDistance(lens) < near * near; // the near plane cuts it
                if (!hit)
                {
                    var shape = shapes[i];
                    // Across the line from the lens to the character. With a collider, its real shape, from the lens
                    // side (so a counter you stand at isn't hidden just because your head is inside its box).
                    if (shape != null && shape.enabled) hit = shape.Raycast(fromLens, out _, span - 0.1f);
                    else hit = !b.Contains(focus) && b.IntersectRay(fromFocus, out float d) && d < span - 0.05f;
                }
                if (hit) wanted.Add(r);
            }
        }

        // Show again what's out of the way now.
        scratch.Clear();
        foreach (var kv in hidden) if (!wanted.Contains(kv.Key)) scratch.Add(kv.Key);
        foreach (var r in scratch)
        {
            if (r != null) r.shadowCastingMode = hidden[r];
            hidden.Remove(r);
        }
        foreach (var r in wanted)
        {
            if (hidden.ContainsKey(r) || r.shadowCastingMode == ShadowCastingMode.ShadowsOnly) continue; // RoofFade's already
            hidden[r] = r.shadowCastingMode;
            r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        }
    }

    void OnDisable()
    {
        foreach (var kv in hidden) if (kv.Key != null) kv.Key.shadowCastingMode = kv.Value;
        hidden.Clear();
    }
}
