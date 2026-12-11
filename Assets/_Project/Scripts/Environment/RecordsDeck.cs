using UnityEngine;

/// <summary>The playable starboard cabin bay above the crew quarters.</summary>
public sealed class RecordsDeck : MonoBehaviour
{
    public const string Room = "Records";
    public const string ViewLayer = "RecordsDeck";
    public const float Floor = 3.7f;
    public const float Stern = 48f, Bow = 56f;
    public const float PortWall = 0.84f, StarboardWall = 6.48f;
    public const float StairX = 1.85f, StairWidth = 1.72f, StairStart = 42.3f, StairEnd = 50.75f;
    public const float OpeningStart = 44.85f, OpeningLeft = 0.88f, OpeningRight = 2.82f;
    public const float Ceiling = 6.4f;

    public static RecordsDeck Instance { get; private set; }
    public Vector3 StairFoot => transform.TransformPoint(new Vector3(StairX, 0.05f, StairStart - 0.35f));
    public Vector3 Landing => transform.TransformPoint(new Vector3(StairX, Floor, StairEnd + 0.6f));
    public Vector3 Office => transform.TransformPoint(new Vector3(3.65f, Floor, 53.25f));

    void OnEnable() => Instance = this;
    void OnDisable() { if (Instance == this) Instance = null; }

    public bool Upstairs(Vector3 world)
    {
        var p = transform.InverseTransformPoint(world);
        return p.y >= Floor - 0.28f && p.y < Ceiling && p.z >= Stern && p.z <= Bow
            && p.x >= PortWall && p.x <= StarboardWall;
    }

    public bool OnFlight(Vector3 world)
    {
        var p = transform.InverseTransformPoint(world);
        return p.y > 0.3f && p.y < Floor && p.z >= StairStart && p.z <= StairEnd
            && p.x >= OpeningLeft && p.x <= OpeningRight;
    }

    public bool AtUpperStairs(Vector3 world)
    {
        var p = transform.InverseTransformPoint(world);
        return p.y > 1.9f && p.z >= OpeningStart && p.z <= StairEnd
            && p.x >= OpeningLeft && p.x <= OpeningRight;
    }
}
