using UnityEngine;

/// <summary>
/// Short stings that say "that was good" or "that was bad" when the meters move (mentor, incubation: the trust card
/// needs a sound so it's clear something was achieved or went wrong). Built from tones in code, like StationSfx, so
/// they need no asset; swap in recorded ones by setting Good / Bad. Played by AudioManager. Owner: Samprity.
///   Good:    a bright rising bell arpeggio (C E G C).
///   Bad:     two low falling notes with a dull edge, a minor second apart, then a thud.
///   Neutral: one soft tick.
/// </summary>
public static class UiStingers
{
    const int Rate = 44100;
    static AudioClip good, bad, neutral, clunk;

    public static AudioClip Good => good != null ? good : (good = Bells("sting_good", 523.25f, 659.25f, 783.99f, 1046.5f));
    public static AudioClip Bad => bad != null ? bad : (bad = Fall("sting_bad"));
    public static AudioClip Neutral => neutral != null ? neutral : (neutral = Tick("sting_neutral"));
    /// <summary>A lever hitting the bottom of its stroke: a short metal clunk.</summary>
    public static AudioClip Clunk => clunk != null ? clunk : (clunk = MetalClunk("sfx_lever_clunk"));

    /// <summary>Rising bell notes, each ringing on under the next.</summary>
    static AudioClip Bells(string name, params float[] hz)
    {
        const float step = 0.09f, ring = 0.7f;
        int len = Mathf.CeilToInt((step * (hz.Length - 1) + ring) * Rate);
        var data = new float[len];
        for (int n = 0; n < hz.Length; n++)
        {
            int start = Mathf.RoundToInt(n * step * Rate);
            for (int s = 0; start + s < len; s++)
            {
                float t = s / (float)Rate;
                float env = Mathf.Exp(-t * 6f) * Mathf.Clamp01(t * 400f);
                // A bell: the note plus a quieter, slightly sharp octave and fifth.
                float v = Mathf.Sin(2f * Mathf.PI * hz[n] * t) + 0.35f * Mathf.Sin(2f * Mathf.PI * hz[n] * 2.01f * t)
                          + 0.15f * Mathf.Sin(2f * Mathf.PI * hz[n] * 3.02f * t);
                data[start + s] += v * env * 0.28f;
            }
        }
        return Make(name, data);
    }

    /// <summary>"Dun... dun": two falling low notes with a soft square edge, then a low thud under the second.</summary>
    static AudioClip Fall(string name)
    {
        (float hz, float at, float dur)[] notes = { (233.08f, 0f, 0.22f), (220f, 0.24f, 0.5f) };
        int len = Mathf.CeilToInt(0.8f * Rate);
        var data = new float[len];
        foreach (var (hz, at, dur) in notes)
        {
            int start = Mathf.RoundToInt(at * Rate), n = Mathf.CeilToInt(dur * Rate);
            for (int s = 0; s < n && start + s < len; s++)
            {
                float t = s / (float)Rate;
                float env = Mathf.Clamp01(t * 200f) * Mathf.Clamp01((dur - t) * 12f);
                float bend = 1f - 0.04f * (t / dur); // sags a little: it sounds let down
                float ph = 2f * Mathf.PI * hz * bend * t;
                float v = Mathf.Sin(ph) * 0.7f + 0.3f * Mathf.Sign(Mathf.Sin(ph)) * 0.5f + 0.25f * Mathf.Sin(ph * 0.5f);
                data[start + s] += v * env * 0.32f;
            }
        }
        int thud = Mathf.RoundToInt(0.24f * Rate);
        for (int s = 0; s < 0.25f * Rate && thud + s < len; s++)
        {
            float t = s / (float)Rate;
            data[thud + s] += Mathf.Sin(2f * Mathf.PI * (70f - 30f * t) * t) * Mathf.Exp(-t * 14f) * 0.5f;
        }
        return Make(name, data);
    }

    static AudioClip Tick(string name)
    {
        int len = Mathf.CeilToInt(0.12f * Rate);
        var data = new float[len];
        for (int s = 0; s < len; s++)
        {
            float t = s / (float)Rate;
            data[s] = Mathf.Sin(2f * Mathf.PI * 1400f * t) * Mathf.Exp(-t * 60f) * 0.3f;
        }
        return Make(name, data);
    }

    static AudioClip MetalClunk(string name)
    {
        int len = Mathf.CeilToInt(0.35f * Rate);
        var data = new float[len];
        var rng = new System.Random(3);
        for (int s = 0; s < len; s++)
        {
            float t = s / (float)Rate;
            float noise = (float)(rng.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 90f);
            float body = Mathf.Sin(2f * Mathf.PI * 180f * t) * Mathf.Exp(-t * 18f);
            float ring = 0.35f * Mathf.Sin(2f * Mathf.PI * 1230f * t) * Mathf.Exp(-t * 25f);
            data[s] = (noise * 0.5f + body + ring) * 0.45f;
        }
        return Make(name, data);
    }

    static AudioClip Make(string name, float[] data)
    {
        float peak = 0f;
        foreach (var v in data) peak = Mathf.Max(peak, Mathf.Abs(v));
        if (peak > 0.95f) for (int i = 0; i < data.Length; i++) data[i] *= 0.95f / peak;
        var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
