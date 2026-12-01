using UnityEngine;

/// <summary>ドアの計算のみ。T265の移動量は体験者の位置として使用しない。</summary>
public static class DoorPoseMath
{
    public static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    public static bool TryUnityRotation(float x, float y, float z, float w, out Quaternion rotation)
    {
        rotation = Quaternion.identity;
        if (!Finite(x) || !Finite(y) || !Finite(z) || !Finite(w)) return false;
        float norm = x * x + y * y + z * z + w * w;
        if (norm < .5f || norm > 1.5f) return false;
        // RealSense (+X右,+Y上,-Z前)からUnityへのZ反転。軸性ベクトルも変換する。
        float inverse = 1f / Mathf.Sqrt(norm);
        rotation = new Quaternion(-x * inverse, -y * inverse, z * inverse, w * inverse);
        return true;
    }

    public static float TwistDegrees(Quaternion closed, Quaternion current, Vector3 sensorAxis)
    {
        Quaternion relative = Quaternion.Inverse(closed) * current;
        float projection = Vector3.Dot(new Vector3(relative.x, relative.y, relative.z), sensorAxis.normalized);
        return Mathf.DeltaAngle(0, 2 * Mathf.Atan2(projection, relative.w) * Mathf.Rad2Deg);
    }

    public static Vector3 DoorLocalPoint(Vector3 headTrackingPosition, Vector3 frameTrackingPosition, Quaternion frameTrackingRotation)
        => Quaternion.Inverse(frameTrackingRotation) * (headTrackingPosition - frameTrackingPosition);

    // The T265 world Y axis follows gravity. Right-multiplying by the inverse
    // closed pose cancels the orientation of the sensor mount on the leaf.
    public static float GravityTwistDegrees(Quaternion closed, Quaternion current)
    {
        var inverseClosed = new Quaternion(-closed.x, -closed.y, -closed.z, closed.w);
        var delta = current * inverseClosed;
        return Mathf.DeltaAngle(0, 2 * Mathf.Atan2(delta.y, delta.w) * Mathf.Rad2Deg);
    }
}

/// <summary>固定したドア座標内の頭の位置を使用。負Z=現実側、正Z=街側。</summary>
public sealed class DoorCrossingDetector
{
    private bool hasSample;
    private Vector3 previous;
    private int stableSide;
    private int pendingSide;
    private double lastSwitch = double.NegativeInfinity;
    private double lastSample;

    public void Reset() { hasSample = false; stableSide = pendingSide = 0; }

    // +1=入場、-1=帰還、0=なし。面の交点と、両側の距離をそれぞれ確認する。
    public int Sample(Vector3 point, bool gateOpen, double now, float halfWidth, float height,
        float deadZone = .12f, float cooldown = 1f, float maximumStep = .4f, int expectedDirection = 0)
    {
        if (!DoorPoseMath.Finite(point.x) || !DoorPoseMath.Finite(point.y) || !DoorPoseMath.Finite(point.z))
        { Reset(); return 0; }
        int side = point.z > deadZone ? 1 : point.z < -deadZone ? -1 : 0;
        double elapsed = now - lastSample;
        lastSample = now;
        // 短い描画停止中の歩行は許すが、大きな再ローカライズは通過にしない。
        float allowedStep = Mathf.Max(maximumStep, Mathf.Min(.8f, 3f * (float)elapsed));
        if (!hasSample || elapsed < 0 || elapsed > .5 || Vector3.Distance(point, previous) > allowedStep)
        {
            hasSample = true; previous = point; stableSide = side; pendingSide = 0;
            return 0;
        }
        if (!gateOpen) pendingSide = 0;
        bool crossed = (previous.z <= 0 && point.z > 0) || (previous.z >= 0 && point.z < 0);
        if (crossed)
        {
            float fraction = -previous.z / (point.z - previous.z);
            Vector3 intersection = Vector3.Lerp(previous, point, fraction);
            int toward = point.z > 0 ? 1 : -1;
            pendingSide = gateOpen && stableSide == -toward &&
                Mathf.Abs(intersection.x) <= halfWidth && intersection.y >= 0 && intersection.y <= height
                ? toward : 0;
        }
        previous = point;
        if (side == 0) return 0;
        bool valid = gateOpen && pendingSide == side && stableSide == -side &&
            Mathf.Abs(point.x) <= halfWidth && point.y >= 0 && point.y <= height;
        stableSide = side;
        pendingSide = 0;
        // Coming back to the starting side after a missed entry is not a world switch.
        if (!valid || (expectedDirection != 0 && side != expectedDirection) || now - lastSwitch < cooldown) return 0;
        lastSwitch = now;
        return side;
    }
}
