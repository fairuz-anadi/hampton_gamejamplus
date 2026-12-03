using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The last player aboard said no one time too many: the Captain throws them over the side, here on the ship, at the
/// hour it happened, instead of cutting to a separate film (playtest: "it switches to a different scene at night").
/// His last word plays on deck, then the bow rail: he walks up, they turn, the shove, over the rail, and the splash
/// seen from above. The Results film then starts after the fall (RunRecord.OverboardSeenOnDeck).
/// Same staging as EndingCinematic.Overboard: the open bow deck, starboard rail at x 5.8, sea at y -2.2.
/// Runs on unscaled time so a card or pause can't freeze it. Owner: Anadi.
/// </summary>
[DefaultExecutionOrder(300)] // after the follow camera, ShipRoll and ClueCloseUp, so the shot wins
public class OverboardThrow : MonoBehaviour
{
    const float Z = 74.2f, RailX = 5.8f, RailTop = 1.0f, SeaY = -2.2f;

    Camera cam;
    Vector3 camPos, camLook;
    float camFov = 44f;
    bool driveCamera;
    Image black;
    RectTransform barTop, barBottom;

    /// <summary>The whole sequence; GameManager waits on it before loading Results.</summary>
    public static IEnumerator Play(int seat)
    {
        var go = new GameObject("[OverboardThrow]");
        var self = go.AddComponent<OverboardThrow>();
        yield return self.Run(seat);
    }

    IEnumerator Run(int seat)
    {
        BuildOverlay();
        cam = Camera.main;

        // 1. His last word on deck (CaptainDirector says it), bars slide in, then a quick dip to black.
        yield return Over(1.6f, k => Bars(k));
        yield return Over(0.35f, k => black.color = new Color(0f, 0f, 0f, k));

        // 2. Set the stage at the bow rail, where he called them.
        HideRealOnes(seat);
        var set = EndingSet.Load();
        var victim = Crew(seat - 1, new Vector3(5.1f, 0f, Z), 90f);
        var captain = Captain(new Vector3(2.5f, 0f, Z - 0.05f), 90f);
        if (set != null)
        {
            Swap(victim, ("Fixing_Kneeling", set.struck), ("Interact", set.falling));
            Swap(captain, ("Hit_Head", set.shove));
        }
        PlayState(captain, "Formal", 0f);
        if (cam != null)
        {
            var follow = cam.GetComponent<AutoFollowCamera>();
            if (follow != null) follow.enabled = false;
            camFov = cam.fieldOfView;
        }
        driveCamera = cam != null;
        Shot(new Vector3(1.0f, 1.7f, 75.4f), new Vector3(4.8f, 1.1f, Z), 44f);
        yield return Over(0.35f, k => black.color = new Color(0f, 0f, 0f, 1f - k));

        // 3. He walks up behind them, they turn, the shove, and over the rail they go.
        var capFrom = captain.transform.position;
        var capTo = new Vector3(4.35f, 0f, Z);
        var startAt = victim.transform.position;
        var backAt = new Vector3(5.45f, 0f, Z);          // where the shove sends them: against the rail
        var pivot = new Vector3(RailX, RailTop, Z);      // what they tip over
        var facingOut = Quaternion.Euler(0f, 90f, 0f);
        var facingIn = Quaternion.Euler(0f, 270f, 0f);   // turned round, back to the sea
        int beat = 0;
        const float S1 = 4.6f;
        yield return Over(S1, k =>
        {
            float t = k * S1;
            float e = Mathf.SmoothStep(0f, 1f, k);
            Shot(Vector3.Lerp(new Vector3(1.0f, 1.7f, 75.4f), new Vector3(2.0f, 1.55f, 75.3f), e),
                 Vector3.Lerp(new Vector3(4.8f, 1.1f, Z), new Vector3(5.1f, 1.0f, Z), e), 44f);
            float walk = Mathf.InverseLerp(0.2f, 1.3f, t);
            if (beat < 2) captain.transform.position = Vector3.Lerp(capFrom, capTo, walk);
            SetSpeed(captain, walk > 0f && walk < 1f ? 1.4f : 0f);
            if (beat == 0 && t > 1.3f) { beat = 1; PlayState(captain, "Talk"); }
            if (beat < 3) victim.transform.rotation = Quaternion.Slerp(facingOut, facingIn, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(1.1f, 1.7f, t)));
            if (beat == 1 && t > 2.7f) { beat = 2; PlayState(captain, "Flinch", 0.08f); }
            if (beat >= 2) captain.transform.position = Vector3.Lerp(capTo, capTo + Vector3.right * 0.3f, Mathf.InverseLerp(2.7f, 2.95f, t));
            if (beat == 2 && t > 2.8f) { beat = 3; PlayState(victim, "Fixing", 0.06f); Sfx(AudioBank()?.impactWood, 0.55f); }
            if (beat == 3) victim.transform.position = Vector3.Lerp(startAt, backAt, Mathf.InverseLerp(2.8f, 3.05f, t));
            if (beat == 3 && t > 3.05f) { beat = 4; PlayState(victim, "Interact", 0.1f); Sfx(AudioBank()?.clank, 0.4f); }
            if (beat >= 4)
            {
                float u = Mathf.InverseLerp(3.05f, 4.0f, t);
                var tip = Quaternion.AngleAxis(-125f * u * u, Vector3.forward); // head goes out over the sea (+x)
                var pos = pivot + tip * (backAt - pivot);
                float drop = Mathf.Max(0f, t - 4.0f);
                pos += new Vector3(drop * 0.9f, -4.9f * drop * drop, 0f);
                victim.transform.SetPositionAndRotation(pos, tip * facingIn);
            }
        });

        // 4. Over the side, looking down past the Captain at the rail: the fall and the splash.
        captain.transform.SetPositionAndRotation(new Vector3(5.2f, 0f, Z - 0.1f), facingOut);
        PlayState(captain, "Formal", 0.2f);
        SetSpeed(captain, 0f);
        var fallVel = new Vector3(0.5f, -1.2f, 0f);
        Light ripple = null;
        float splashAt = -1f;
        const float S2 = 3.4f;
        yield return Over(S2, k =>
        {
            float t = k * S2;
            // Out over the water, looking back up the hull at the rail (the film's angle).
            Shot(Vector3.Lerp(new Vector3(11f, SeaY + 0.7f, 69.5f), new Vector3(10.6f, SeaY + 0.8f, 70.6f), k),
                 Vector3.Lerp(new Vector3(6.2f, 0.6f, Z), new Vector3(5.9f, 0.9f, Z), k), 46f);
            if (victim == null) return;
            float dt = Time.unscaledDeltaTime;
            if (splashAt < 0f)
            {
                fallVel += Vector3.down * 9.8f * dt;
                victim.transform.position += fallVel * dt;
                victim.transform.rotation = Quaternion.AngleAxis(-160f * dt, Vector3.forward) * victim.transform.rotation;
                if (victim.transform.position.y <= SeaY - 0.2f)
                {
                    splashAt = t;
                    Sfx(SplashSound.Clip, 0.95f);
                    ripple = WaterLight(new Vector3(victim.transform.position.x, SeaY + 0.3f, Z - 0.3f));
                }
            }
            else
            {
                float since = t - splashAt;
                victim.transform.position += Vector3.down * 2.5f * dt;
                if (ripple != null) ripple.intensity = 3.2f * Mathf.Exp(-since * 2.2f);
                if (since > 0.7f) { Destroy(victim); victim = null; }
            }
        });

        // 5. Black, and on to Results (its film picks up with them left behind in the water).
        RunRecord.OverboardSeenOnDeck = true;
        yield return Over(0.8f, k => black.color = new Color(0f, 0f, 0f, k));
        yield return new WaitForSecondsRealtime(0.4f);
    }

    void LateUpdate()
    {
        if (!driveCamera || cam == null) return;
        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(camLook - camPos));
        cam.fieldOfView = camFov;
    }

    void Shot(Vector3 pos, Vector3 look, float fov)
    {
        camPos = pos;
        camLook = look;
        camFov = fov;
        LateUpdate();
    }

    static IEnumerator Over(float seconds, System.Action<float> tick)
    {
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime)
        {
            tick(Mathf.Clamp01(t / seconds));
            yield return null;
        }
        tick(1f);
    }

    // ---------- The real ones step out, stand-ins step in ----------

    static void HideRealOnes(int seat)
    {
        if (CrewRegistry.BySeat(seat) is PlayerController player)
        {
            foreach (var r in player.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            foreach (var c in player.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            foreach (var b in player.GetComponentsInChildren<Behaviour>(true))
                if (!(b is UnityEngine.InputSystem.PlayerInput)) b.enabled = false;
        }
        if (CaptainOnDeck.Instance != null) CaptainOnDeck.Instance.gameObject.SetActive(false);
    }

    GameObject Crew(int index, Vector3 pos, float yaw)
    {
        var crewSet = CrewVisualSet.Load();
        if (crewSet == null || crewSet.crew.Length == 0) return new GameObject("NoCrew");
        var go = Instantiate(crewSet.crew[Mathf.Max(0, index) % crewSet.crew.Length], pos, Quaternion.Euler(0f, yaw, 0f), transform);
        Prepare(go, crewSet.controller);
        PlayState(go, "Locomotion", 0f);
        return go;
    }

    GameObject Captain(Vector3 pos, float yaw)
    {
        var cs = CaptainSet.Load();
        if (cs == null || cs.prefab == null) return new GameObject("NoCaptain");
        var go = Instantiate(cs.prefab, pos, Quaternion.Euler(0f, yaw, 0f), transform);
        Prepare(go, null);
        return go;
    }

    static void Prepare(GameObject go, RuntimeAnimatorController controller)
    {
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
        var anim = go.GetComponentInChildren<Animator>();
        if (anim == null) return;
        if (controller != null) anim.runtimeAnimatorController = controller;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        anim.updateMode = AnimatorUpdateMode.UnscaledTime;
    }

    /// <summary>Plays other clips in some of this actor's states (a copy of its controller; the shared one is untouched).</summary>
    static void Swap(GameObject who, params (string original, AnimationClip clip)[] swaps)
    {
        var anim = who != null ? who.GetComponentInChildren<Animator>() : null;
        if (anim == null || anim.runtimeAnimatorController == null) return;
        var aoc = new AnimatorOverrideController(anim.runtimeAnimatorController);
        var list = new List<KeyValuePair<AnimationClip, AnimationClip>>(aoc.overridesCount);
        aoc.GetOverrides(list);
        for (int i = 0; i < list.Count; i++)
            foreach (var (original, clip) in swaps)
                if (clip != null && list[i].Key != null && list[i].Key.name.EndsWith(original))
                    list[i] = new KeyValuePair<AnimationClip, AnimationClip>(list[i].Key, clip);
        aoc.ApplyOverrides(list);
        anim.runtimeAnimatorController = aoc;
    }

    static void PlayState(GameObject who, string state, float fade = 0.15f)
    {
        var anim = who != null ? who.GetComponentInChildren<Animator>() : null;
        if (anim == null || !anim.HasState(0, Animator.StringToHash(state))) return;
        if (fade <= 0f) anim.Play(state, 0, 0f);
        else anim.CrossFadeInFixedTime(state, fade);
    }

    static void SetSpeed(GameObject who, float speed)
    {
        var anim = who != null ? who.GetComponentInChildren<Animator>() : null;
        if (anim == null) return;
        foreach (var p in anim.parameters)
            if (p.name == "Speed" && p.type == AnimatorControllerParameterType.Float) { anim.SetFloat("Speed", speed); return; }
    }

    Light WaterLight(Vector3 at)
    {
        var l = new GameObject("SplashLight", typeof(Light)).GetComponent<Light>();
        l.transform.SetParent(transform, false);
        l.transform.position = at;
        l.type = LightType.Point;
        l.color = new Color(0.75f, 0.85f, 1f);
        l.range = 3.5f;
        l.intensity = 3.2f;
        return l;
    }

    static AudioBank bankCache;
    static AudioBank AudioBank() => bankCache != null ? bankCache : (bankCache = global::AudioBank.Load());

    static void Sfx(AudioClip clip, float volume)
    {
        if (clip != null && AudioManager.Instance != null) AudioManager.Instance.PlayStinger(clip, volume);
    }

    // ---------- Black and the letterbox bars ----------

    void BuildOverlay()
    {
        var canvasGo = new GameObject("OverboardOverlay", typeof(Canvas), typeof(CanvasScaler));
        canvasGo.transform.SetParent(transform, false);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300; // over the HUD and the warning strip
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        barTop = Bar(canvasGo.transform, "BarTop", 1f);
        barBottom = Bar(canvasGo.transform, "BarBottom", 0f);
        var blackGo = new GameObject("Black", typeof(RectTransform), typeof(Image));
        blackGo.transform.SetParent(canvasGo.transform, false);
        var rt = (RectTransform)blackGo.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        black = blackGo.GetComponent<Image>();
        black.color = new Color(0f, 0f, 0f, 0f);
        black.raycastTarget = false;
        Bars(0f);
    }

    static RectTransform Bar(Transform parent, string name, float y)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = new Vector2(0f, y);
        rt.anchorMax = new Vector2(1f, y);
        rt.pivot = new Vector2(0.5f, y);
        rt.anchoredPosition = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.color = Color.black;
        img.raycastTarget = false;
        return rt;
    }

    void Bars(float k)
    {
        float h = 130f * Mathf.SmoothStep(0f, 1f, k);
        barTop.sizeDelta = new Vector2(0f, h);
        barBottom.sizeDelta = new Vector2(0f, h);
    }
}
