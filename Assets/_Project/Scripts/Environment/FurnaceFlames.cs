using UnityEngine;

/// <summary>
/// Makes the furnace's flame tongues (every child of this object) lick upward and sway, each on its own noise, so the
/// fire inside the firebox reads as moving 3D flames from any camera angle. Built by ShipDeckBuilder.BuildFurnace.
/// Owner: Samprity.
/// </summary>
public class FurnaceFlames : MonoBehaviour
{
    [Range(0f, 1f)] public float lick = 0.35f;   // how much each tongue stretches and shrinks
    public float sway = 0.03f;                    // side-to-side drift, metres
    public float speed = 5f;

    Transform[] tongues;
    Vector3[] baseScale, basePos;
    float[] seeds;

    void Awake()
    {
        int n = transform.childCount;
        tongues = new Transform[n];
        baseScale = new Vector3[n];
        basePos = new Vector3[n];
        seeds = new float[n];
        for (int i = 0; i < n; i++)
        {
            var t = transform.GetChild(i);
            tongues[i] = t;
            baseScale[i] = t.localScale;
            basePos[i] = t.localPosition;
            seeds[i] = Random.value * 100f;
        }
    }

    void Update()
    {
        float time = Time.time * speed;
        for (int i = 0; i < tongues.Length; i++)
        {
            var t = tongues[i];
            if (t == null) continue;
            float n = Mathf.PerlinNoise(seeds[i], time) * 2f - 1f;
            float m = Mathf.PerlinNoise(seeds[i] + 31f, time * 1.7f) * 2f - 1f;
            float h = 1f + n * lick;
            var s = baseScale[i];
            // Taller is thinner, so a tongue keeps roughly its volume as it licks up.
            t.localScale = new Vector3(s.x * (1f - n * lick * 0.35f), s.y * h, s.z * (1f - n * lick * 0.35f));
            // Grow from the coal bed: keep each tongue's foot where it was.
            var p = basePos[i];
            t.localPosition = new Vector3(p.x + m * sway, p.y + s.y * (h - 1f) * 0.5f, p.z + n * sway * 0.5f);
        }
    }
}
