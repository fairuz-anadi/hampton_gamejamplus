using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Mentor playtest: "too many lights in small spaces; the light where you load coal keeps going off and on".
/// On Ship and MainMenu load:
///  - the furnace had three lights within a metre or two (FireCore, FireGlow and its status light) next to the boiler
///    lamp: FireCore goes, FireGlow stays as the fire's one light and breathes gently instead of pulsing;
///  - each station's StatusLight bulb also carried a small point light; the bulb's own red/green colour is what you
///    read, so those lights go (four fewer lights in the busiest rooms).
///  - FireGlow no longer casts shadows: it sits at knee height right where you shovel, so your own body (or a
///    crewmate's) blacked out half the room behind you and gave it back with every step (mentor, second round:
///    "there's a light behind Arthur, then there isn't"). Its reach drops from 9 to 7 m to stay in the boiler room;
///  - the ten little lamps on the upper decks are off until somebody goes up there. They have no shadows, so they
///    also shone down through the floor onto the deck you play on.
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
        if (scene.name == "Ship") new GameObject("[UpstairsLamps]").AddComponent<UpstairsLamps>();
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
                l.shadows = LightShadows.None;
                l.range = Mathf.Min(l.range, 7f);
            }
        }
        return off;
    }

    /// <summary>Fades the upper decks' own lamps (UpperDecksOpen builds them) in while a player is off the main deck.</summary>
    sealed class UpstairsLamps : MonoBehaviour
    {
        readonly System.Collections.Generic.List<(Light light, float full)> lamps = new System.Collections.Generic.List<(Light, float)>();
        bool found;
        float level;

        void Update()
        {
            if (!found)
            {
                if (!UpperDecksOpen.Ready) return;
                found = true;
                foreach (var l in UpperDecksOpen.Instance.Ship.GetComponentsInChildren<Light>(true))
                    if (l.name == "CorridorLamp" || l.name == "ClosetBulb" || l.name == "CabinLamp") lamps.Add((l, l.intensity));
                Show();
            }
            bool up = false;
            foreach (var c in CrewRegistry.All)
                if (!c.IsBot && UpperDecksOpen.Local(c.Position).y > 1.5f) up = true; // on the Purser's stair or above
            float to = up ? 1f : 0f;
            if (level == to) return;
            level = Mathf.MoveTowards(level, to, Time.deltaTime / 1.5f);
            Show();
        }

        void Show()
        {
            foreach (var (light, full) in lamps)
            {
                if (light == null) continue;
                light.intensity = full * level;
                light.enabled = level > 0f;
            }
        }
    }
}
