using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Mentor playtest: "too many lights in small spaces; the light where you load coal keeps going off and on".
/// On Ship and MainMenu load:
///  - the furnace had three lights within a metre or two (FireCore, FireGlow and its status light) next to the boiler
///    lamp: FireCore goes, FireGlow stays as the fire's one light and breathes gently instead of pulsing;
///  - each station's StatusLight bulb also carried a small point light; the bulb's own red/green colour is what you
///    read, so those lights go (four fewer lights in the busiest rooms).
/// PartMood's lamp flicker and LampShadowBudget's shadow swapping were calmed in those files. Scenes untouched.
/// </summary>
public static class LightTidy
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != "Ship" && scene.name != "MainMenu") return;
        Apply();
    }

    /// <summary>Returns how many lights were switched off.</summary>
    public static int Apply()
    {
        int off = 0;
        foreach (var l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (l.type != LightType.Point) continue;
            string n = l.name;
            bool station = l.GetComponentInParent<Station>(true) != null;
            if ((n == "FireCore") || (n == "StatusLight" && station))
            {
                if (l.enabled) { l.enabled = false; off++; }
                continue;
            }
            if (n == "FireGlow" && l.TryGetComponent(out FireFlicker flicker))
            {
                flicker.amount = 0.12f;
                flicker.speed = 2.5f;
            }
        }
        return off;
    }
}
