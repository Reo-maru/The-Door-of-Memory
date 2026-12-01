using UnityEngine;
using UnityEngine.XR;

namespace MemoryDoor.Demo2
{
    [DisallowMultipleComponent]
    public sealed class Demo2DoorAlignment : MonoBehaviour
    {
        [Tooltip("OVRCameraRig の TrackingSpace または XR Origin の Camera Offset")] public Transform trackingSpace;
        public Transform virtualHinge;
        public Transform virtualLatch;
        public TrackedDoorPortal portal;
        [SerializeField] private string status;
        private Vector3 physicalHinge;
        private bool awaitingLatch, stickWasPressed;

        private void Update()
        {
            var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            right.TryGetFeatureValue(CommonUsages.primary2DAxisClick, out bool stickPressed);
            if (portal != null && !portal.IsDesktopMode && !portal.IsInsideMemory &&
                right.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked)
            {
                right.TryGetFeatureValue(CommonUsages.triggerButton, out bool trigger);
                if (stickPressed && !stickWasPressed)
                {
                    if (trigger && portal.IsAdjustingDoor) portal.FlipAdjustmentHinge();
                    else portal.ToggleStickAlignment(trigger);
                }
                if (portal.IsAdjustingDoor && !stickPressed &&
                    right.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 axis))
                {
                    right.TryGetFeatureValue(CommonUsages.gripButton, out bool grip);
                    portal.AdjustWithStick(axis, grip, trigger, Time.unscaledDeltaTime);
                }
            }
            if (portal == null && stickPressed && !stickWasPressed) Sample(right);
            stickWasPressed = stickPressed;
        }

        private void Sample(InputDevice controller)
        {
            if (!trackingSpace || !virtualHinge || !virtualLatch || trackingSpace.IsChildOf(transform) ||
                !virtualHinge.IsChildOf(transform) || !virtualLatch.IsChildOf(transform))
            {
                status = "ドアの親、蝶番、ラッチ、Tracking Space の指定を確認してください";
                return;
            }
            Vector3 position;
            bool tracked;
            if (!controller.TryGetFeatureValue(CommonUsages.isTracked, out tracked) || !tracked ||
                !controller.TryGetFeatureValue(CommonUsages.devicePosition, out position)) return;
            var world = trackingSpace.TransformPoint(position);
            if (!awaitingLatch)
            {
                physicalHinge = world;
                awaitingLatch = true;
                status = "同じ高さの実物のラッチに合わせて右スティックを押し込んでください";
                return;
            }
            var from = Vector3.ProjectOnPlane(virtualLatch.position - virtualHinge.position, Vector3.up);
            var to = Vector3.ProjectOnPlane(world - physicalHinge, Vector3.up);
            if (from.magnitude < 0.1f || to.magnitude < 0.1f) { status = "蝶番とラッチを離して指定してください"; return; }
            transform.RotateAround(virtualHinge.position, Vector3.up, Vector3.SignedAngle(from, to, Vector3.up));
            transform.position += physicalHinge - virtualHinge.position;
            status = "位置合わせ完了。右スティックを押し込むと位置を取り直します";
            awaitingLatch = false;
        }
    }
}
