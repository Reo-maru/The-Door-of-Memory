using UnityEngine;
using UnityEngine.XR;

/// <summary>Draws hands at the Quest Touch grip poses in the headset's tracking space.</summary>
[DisallowMultipleComponent]
public sealed class MemoryControllerHands : MonoBehaviour
{
    public const int HandLayer = 30;
    public const int HandMask = 1 << HandLayer;
    public TrackedDoorPortal portal;
    [InspectorName("気球搭乗中は実物の手すり用に左手を空ける")]
    public bool freeLeftHandOnRide = true;

    private MemoryControllerHandModel leftHand;
    private MemoryControllerHandModel rightHand;

    private void OnEnable() => Application.onBeforeRender += RefreshHands;

    private void Start()
    {
        if (portal == null || portal.IsDesktopMode) return;
        // Import and bind once, before the first tracked frame rather than in the render callback.
        leftHand = MemoryControllerHandModel.Create(transform, true);
        rightHand = MemoryControllerHandModel.Create(transform, false);
        Hide(leftHand);
        Hide(rightHand);
    }

    private void LateUpdate() => RefreshHands();

    [BeforeRenderOrder(100)]
    private void RefreshHands()
    {
        if (portal == null || !portal.CanTrackVisitorHands)
        {
            Hide(leftHand);
            Hide(rightHand);
            return;
        }
        ReadController(true);
        ReadController(false);
    }

    private void ReadController(bool left)
    {
        var device = InputDevices.GetDeviceAtXRNode(left ? XRNode.LeftHand : XRNode.RightHand);
        const InputTrackingState poseFlags = InputTrackingState.Position | InputTrackingState.Rotation;
        if (!device.isValid || (device.characteristics & InputDeviceCharacteristics.Controller) == 0 ||
            !device.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked ||
            (device.TryGetFeatureValue(CommonUsages.trackingState, out var state) && (state & poseFlags) != poseFlags) ||
            !device.TryGetFeatureValue(CommonUsages.devicePosition, out var position) ||
            !device.TryGetFeatureValue(CommonUsages.deviceRotation, out var rotation))
        {
            ApplyHand(left, false, default, 0f, 0f, false);
            return;
        }
        float grip = ReadPull(device, CommonUsages.grip, CommonUsages.gripButton);
        float trigger = ReadPull(device, CommonUsages.trigger, CommonUsages.triggerButton);
        bool thumbTouch = Pressed(device, CommonUsages.primary2DAxisTouch) || Pressed(device, CommonUsages.primaryTouch) ||
            Pressed(device, CommonUsages.secondaryTouch) || Pressed(device, CommonUsages.thumbrest) ||
            Pressed(device, CommonUsages.primaryButton) || Pressed(device, CommonUsages.secondaryButton);
        ApplyHand(left, true, new Pose(position, rotation), grip, trigger, thumbTouch);
    }

    private static bool Pressed(InputDevice device, InputFeatureUsage<bool> usage) =>
        device.TryGetFeatureValue(usage, out bool value) && value;

    private static float ReadPull(InputDevice device, InputFeatureUsage<float> analog, InputFeatureUsage<bool> button)
    {
        if (device.TryGetFeatureValue(analog, out float value) && float.IsFinite(value)) return Mathf.Clamp01(value);
        return Pressed(device, button) ? 1f : 0f;
    }

    internal void ApplyHand(bool left, bool tracked, Pose localPose, float grip, float trigger, bool thumbTouch)
    {
        var hand = left ? leftHand : rightHand;
        if (hand == null) return;
        float rotationLength = Quaternion.Dot(localPose.rotation, localPose.rotation);
        if (!tracked || portal == null || portal.IsDesktopMode || (left && LeftControllerIsReserved()) ||
            !float.IsFinite(localPose.position.sqrMagnitude) || !float.IsFinite(rotationLength) || rotationLength < .01f)
        {
            Hide(hand);
            return;
        }
        hand.transform.SetLocalPositionAndRotation(localPose.position, localPose.rotation.normalized);
        hand.SetFingers(grip, trigger, thumbTouch);
        if (!hand.gameObject.activeSelf) hand.gameObject.SetActive(true);
    }

    private bool LeftControllerIsReserved()
    {
        if (portal.door != null && portal.door.UsesQuestController) return true;
        return freeLeftHandOnRide && portal.BalloonRide != null && portal.BalloonRide.IsBoarded;
    }

    private static void Hide(MemoryControllerHandModel hand)
    {
        if (hand != null && hand.gameObject.activeSelf) hand.gameObject.SetActive(false);
    }

    private void OnDisable()
    {
        Application.onBeforeRender -= RefreshHands;
        Hide(leftHand);
        Hide(rightHand);
    }

    private void OnDestroy()
    {
        if (leftHand != null) Destroy(leftHand.gameObject);
        if (rightHand != null) Destroy(rightHand.gameObject);
    }
}
