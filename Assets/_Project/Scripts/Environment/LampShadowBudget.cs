using UnityEngine;

/// <summary>
/// Real-time shadows from the room lamps, on a budget: only the lamps nearest the players cast soft shadows (each
/// shadowed point light renders six shadow views), so every room still gets moving shadows where the player is
/// while the whole long ship stays cheap enough for an ordinary laptop. Reads PartMood's lamp list. Owner: Anadi.
/// Measured from the players, not the camera, and faded in and out: ranked by the camera, just turning it round
/// swapped lamps' shadows, and the floor lit up or went dark in one frame (mentor: "there's a light behind Arthur,
/// then there isn't").
/// </summary>
public class LampShadowBudget : MonoBehaviour
{
    [Tooltip("How many of the nearest lamps cast shadows at once.")]
    [Range(0, 8)] public int shadowedLamps = 4;
    [Tooltip("Seconds between re-sorting the lamps by distance.")]
    [Min(0.05f)] public float interval = 0.5f;
    [Tooltip("Seconds a lamp's shadows take to fade in or out.")]
    [Min(0.1f)] public float fadeSeconds = 2f;

    Light[] lamps = new Light[0];
    float[] full;    // each lamp's own shadow strength
    float[] level;   // 0 no shadows, 1 its full strength
    bool[] wanted;
    float next;
    bool first = true;

    void Start()
    {
        if (TryGetComponent(out PartMood mood) && mood.lamps != null) lamps = mood.lamps;
        full = new float[lamps.Length];
        level = new float[lamps.Length];
        wanted = new bool[lamps.Length];
        for (int i = 0; i < lamps.Length; i++) if (lamps[i] != null) full[i] = lamps[i].shadowStrength;
    }

    void Update()
    {
        if (lamps.Length == 0) return;
        if (Time.unscaledTime >= next) { next = Time.unscaledTime + interval; Rank(); }

        for (int i = 0; i < lamps.Length; i++)
        {
            if (lamps[i] == null) continue;
            level[i] = first ? (wanted[i] ? 1f : 0f) : Mathf.MoveTowards(level[i], wanted[i] ? 1f : 0f, Time.unscaledDeltaTime / fadeSeconds);
            var shadows = level[i] > 0f ? LightShadows.Soft : LightShadows.None;
            if (lamps[i].shadows != shadows) lamps[i].shadows = shadows;
            lamps[i].shadowStrength = full[i] * Mathf.SmoothStep(0f, 1f, level[i]);
        }
        first = false;
    }

    /// <summary>Ranks each lamp by how many lamps are closer to a player than it; the closest few get shadows.</summary>
    void Rank()
    {
        for (int i = 0; i < lamps.Length; i++)
        {
            if (lamps[i] == null) continue;
            float d = Nearest(lamps[i].transform.position);
            int closer = 0;
            for (int j = 0; j < lamps.Length; j++)
                if (j != i && lamps[j] != null && Nearest(lamps[j].transform.position) < d) closer++;
            // Hysteresis: a lamp gets shadows among the closest few, but only loses them once it has dropped two
            // places further, so walking between two lamps doesn't swap them back and forth.
            wanted[i] = closer < shadowedLamps + (wanted[i] ? 2 : 0);
        }
    }

    /// <summary>Squared distance to the nearest player, or to the camera while there are none (the opening).</summary>
    static float Nearest(Vector3 lamp)
    {
        float best = float.MaxValue;
        foreach (var c in CrewRegistry.All)
            if (!c.IsBot) best = Mathf.Min(best, (c.Position - lamp).sqrMagnitude);
        if (best < float.MaxValue) return best;
        var cam = Camera.main;
        return cam != null ? (cam.transform.position - lamp).sqrMagnitude : best;
    }
}
