using System;
using UnityEngine;

/// <summary>Measured frame and entrance, in metres. The basket origin is the centre of the floor surface.</summary>
[Serializable]
public sealed class BalloonBasketLayout
{
    [InspectorName("フレームの幅 (m)"), Min(.5f)] public float width = 3f;
    [InspectorName("フレームの奥行き (m)"), Min(.5f)] public float depth = 3f;
    [InspectorName("幅・奥行きを内寸で指定")] public bool measuredInside;
    [InspectorName("手すり角材の太さ (m)"), Range(.01f, .10f)] public float railSection = .04f;
    [InspectorName("床から手すり上端まで (m)"), Min(.3f)] public float railHeight = 1f;
    [InspectorName("入口の左右位置 (m)"), Tooltip("外から中を見て、手前の辺の中央からドアの中心まで。右がプラス。")]
    public float openingOffset;
    [InspectorName("ドアから手前の辺まで (m)"), Tooltip("ドアの床面中央から、囲いの入口まで。街側がプラス。")]
    public float distanceFromDoor;
    [InspectorName("ドアに対する囲いの角度 (°)"), Range(-180f, 180f)]
    public float yawFromDoor;

    public float RailThickness => Mathf.Clamp(railSection, .01f, .10f);
    public float Width => Mathf.Max(.5f, width) + (measuredInside ? 2f * RailThickness : 0f);
    public float Depth => Mathf.Max(.5f, depth) + (measuredInside ? 2f * RailThickness : 0f);
    public float RailHeight => Mathf.Max(.3f, railHeight);

    public float OpeningWidth(float doorWidth) => Mathf.Clamp(doorWidth, .3f, Width - 2f * RailThickness);

    public float OpeningCenter(float doorWidth)
    {
        float limit = (Width - OpeningWidth(doorWidth)) * .5f - RailThickness;
        return Mathf.Clamp(openingOffset, -Mathf.Max(0f, limit), Mathf.Max(0f, limit));
    }

    public Pose PoseFromDoor(Transform door, float doorWidth, bool reverseDoor = false)
    {
        Vector3 forward = Vector3.ProjectOnPlane(reverseDoor ? -door.forward : door.forward, Vector3.up).normalized;
        if (forward.sqrMagnitude < .001f) forward = Vector3.forward;
        Quaternion heading = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(0, yawFromDoor, 0);
        Vector3 entrance = door.position + forward * distanceFromDoor;
        Vector3 centre = entrance + heading * new Vector3(-OpeningCenter(doorWidth), 0, Depth * .5f);
        return new Pose(centre, heading);
    }
}
