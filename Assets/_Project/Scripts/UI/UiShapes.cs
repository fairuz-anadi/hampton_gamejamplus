using UnityEngine;

/// <summary>
/// Shapes for UI made in code, so panels don't need art files: a rounded rectangle as a 9-sliced sprite (stretch it
/// to any size and the corners stay round) and a soft-edged circle (portrait frames, masks). Made once, then shared.
/// Owner: Samprity.
/// </summary>
public static class UiShapes
{
    static Sprite rounded, roundedSoft, circle;

    /// <summary>A white rounded rectangle, 16 px corners, crisp edge. Use Image.type = Sliced.</summary>
    public static Sprite Rounded => rounded != null ? rounded : (rounded = MakeRounded("UiRounded", 16, 1.2f));

    /// <summary>The same with a wide soft edge, for drop shadows.</summary>
    public static Sprite RoundedSoft => roundedSoft != null ? roundedSoft : (roundedSoft = MakeRounded("UiRoundedSoft", 24, 14f));

    /// <summary>A white filled circle with an anti-aliased edge.</summary>
    public static Sprite Circle => circle != null ? circle : (circle = MakeCircle("UiCircle", 128));

    /// <summary>An Image showing a rounded panel, sliced so it can be any size.</summary>
    public static UnityEngine.UI.Image Panel(RectTransform parent, string name, Color color, bool soft = false)
    {
        var img = new GameObject(name, typeof(RectTransform), typeof(UnityEngine.UI.Image)).GetComponent<UnityEngine.UI.Image>();
        img.transform.SetParent(parent, false);
        img.sprite = soft ? RoundedSoft : Rounded;
        img.type = UnityEngine.UI.Image.Type.Sliced;
        img.color = color;
        img.raycastTarget = false;
        return img;
    }

    static Sprite MakeRounded(string name, int radius, float feather)
    {
        int size = radius * 2 + 4;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = name };
        float c = size * 0.5f, inner = c - radius;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            // Distance outside a rounded box whose straight part spans the middle.
            float dx = Mathf.Max(Mathf.Abs(x + 0.5f - c) - inner, 0f), dy = Mathf.Max(Mathf.Abs(y + 0.5f - c) - inner, 0f);
            float d = Mathf.Sqrt(dx * dx + dy * dy) - (radius - feather);
            float a = 1f - Mathf.Clamp01(d / feather);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
        }
        tex.Apply();
        float b = radius + 1;
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(b, b, b, b));
    }

    static Sprite MakeCircle(string name, int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = name };
        float c = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(c, c));
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(c - d)));
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }
}
