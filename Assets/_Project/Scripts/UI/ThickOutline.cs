using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A solid outline for legacy UI Text: the glyphs drawn again in eight directions (the built-in Outline only does
/// the four diagonals, which leaves thin gaps on straight strokes). Mentor playtest: the Captain's film lines still
/// blended into the bright sea and sky. Added at runtime by TextLegibility.Ink.
/// </summary>
[AddComponentMenu("UI/Effects/Thick Outline")]
public class ThickOutline : BaseMeshEffect
{
    public Color effectColor = new Color(0f, 0f, 0f, 0.95f);
    /// <summary>How far the outline reaches, in reference pixels.</summary>
    public float distance = 2.5f;
    /// <summary>Draw a second, softer ring further out, so thin strokes get a wider dark halo.</summary>
    public bool halo = true;

    static readonly Vector2[] Dirs =
    {
        new Vector2(1f, 0f), new Vector2(-1f, 0f), new Vector2(0f, 1f), new Vector2(0f, -1f),
        new Vector2(0.7071f, 0.7071f), new Vector2(-0.7071f, 0.7071f), new Vector2(0.7071f, -0.7071f), new Vector2(-0.7071f, -0.7071f),
    };

    readonly List<UIVertex> src = new List<UIVertex>();
    readonly List<UIVertex> outVerts = new List<UIVertex>();

    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive() || vh.currentVertCount == 0) return;
        src.Clear();
        vh.GetUIVertexStream(src);
        outVerts.Clear();

        if (halo) AddRing(distance * 1.9f, effectColor.a * 0.45f);
        AddRing(distance, effectColor.a);
        outVerts.AddRange(src); // the text itself, on top

        vh.Clear();
        vh.AddUIVertexTriangleStream(outVerts);
    }

    void AddRing(float d, float alpha)
    {
        foreach (var dir in Dirs)
        {
            var off = new Vector3(dir.x * d, dir.y * d, 0f);
            for (int i = 0; i < src.Count; i++)
            {
                var v = src[i];
                v.position += off;
                Color32 c = effectColor;
                // Fade with the text's own alpha, so the outline fades in and out with the line.
                c.a = (byte)Mathf.Clamp(alpha * (v.color.a / 255f) * 255f, 0f, 255f);
                v.color = c;
                outVerts.Add(v);
            }
        }
    }
}
