using UnityEngine;

/// <summary>両眼それぞれの視線と固定枠・可動扉の交差。Shaderにも同じ計算を使用。</summary>
public static class DoorPortalGeometry
{
    public static bool HitsRectangle(Vector3 eye, Vector3 direction, float halfWidth, float height)
    {
        if (Mathf.Abs(direction.z) < .00001f) return false;
        float distance = -eye.z / direction.z;
        Vector3 hit = eye + direction * distance;
        return distance > .0001f && Mathf.Abs(hit.x) <= halfWidth && hit.y >= 0 && hit.y <= height;
    }

    public static Matrix4x4 LeafToFrame(float width, bool hingeOnRight, float angle)
    {
        float hingeX = (hingeOnRight ? 1 : -1) * width * .5f;
        Quaternion rotation = Quaternion.Euler(0, angle, 0);
        return Matrix4x4.TRS(new Vector3(hingeX, 0, 0) + rotation * new Vector3(-hingeX, 0, 0), rotation, Vector3.one);
    }

    public static bool ShowsCity(Vector3 eye, Vector3 direction, float width, float height,
        bool hingeOnRight, float angle, float revealAngle = 2)
    {
        bool throughFrame = HitsRectangle(eye, direction, width * .5f, height);
        bool city = eye.z >= 0 ? !throughFrame : Mathf.Abs(angle) >= revealAngle && throughFrame;
        Matrix4x4 inverseLeaf = LeafToFrame(width, hingeOnRight, angle).inverse;
        bool hitsLeaf = HitsRectangle(inverseLeaf.MultiplyPoint3x4(eye), inverseLeaf.MultiplyVector(direction), width * .5f, height);
        return city && !hitsLeaf;
    }
}
