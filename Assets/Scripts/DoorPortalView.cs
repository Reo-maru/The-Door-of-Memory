using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>XRの両眼で街を直接描画し、開口部以外はアルファ0でパススルーに戻す。</summary>
[DefaultExecutionOrder(150), RequireComponent(typeof(Camera))]
public sealed class DoorPortalView : MonoBehaviour
{
    public const int VisitorMask = (1 << 5) | MemoryControllerHands.HandMask;
    public TrackedDoorPortal portal;
    public Camera guideCamera;
    [Range(0, 10)] public float revealAngle = 2;
    public bool UsesPortal => portal != null && portal.enabled && !portal.IsDesktopMode;
    public bool DrawingAperture { get; private set; }
    public bool ReturnWindowOnly { get; private set; }
    public bool NeedsDoorMask => DrawingAperture;
    public Texture LoadingSafetyFrame { get; set; }
    public bool ShowingSafetyFrame => LoadingSafetyFrame != null && UsesPortal && !portal.CityReady && !portal.IsInsideMemory;
    private Camera view;
    private int originalMask;
    private bool captured;

    private void Awake()
    {
        view = GetComponent<Camera>();
        originalMask = view.cullingMask;
        captured = true;
    }

    private void LateUpdate()
    {
        DrawingAperture = UsesPortal && portal.CanShowPortal;
        ReturnWindowOnly = DrawingAperture && portal.IsInsideMemory && portal.UsingT265Fallback;
        // The film and door aperture both write the final passthrough alpha on the base camera.
        // During the film draw just the hands afterwards, leaving its safety captions visible.
        bool film = ShowingSafetyFrame;
        if (guideCamera != null)
        {
            guideCamera.enabled = view.enabled && (DrawingAperture || film);
            guideCamera.cullingMask = film ? MemoryControllerHands.HandMask : VisitorMask;
        }
        if (!UsesPortal) return;
        bool visible = DrawingAperture;
        // Draw the guide directly on the transparent projection until the city is ready.
        view.cullingMask = visible ? originalMask & ~VisitorMask : film ? 1 << 5 : VisitorMask;
        view.clearFlags = visible ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
        view.backgroundColor = visible ? Color.black : Color.clear;
        view.allowHDR = false;
        // アルファを潰すポスト処理をXR合成経路に通さない。PCの街カメラは従来どおり。
        view.GetUniversalAdditionalCameraData().renderPostProcessing = false;
        if (guideCamera != null)
        {
            guideCamera.fieldOfView = view.fieldOfView;
            guideCamera.nearClipPlane = view.nearClipPlane;
            guideCamera.farClipPlane = view.farClipPlane;
        }
    }

    public void FillProperties(MaterialPropertyBlock properties)
    {
        // Use the same decision for the camera and both eyes, even if the sensor times out during rendering.
        properties.SetFloat("_DoorReady", DrawingAperture ? 1 : 0);
        properties.SetFloat("_DoorReturnOnly", ReturnWindowOnly ? 1 : 0);
        properties.SetMatrix("_DoorWorldToLocal", portal.doorFrame.worldToLocalMatrix);
        properties.SetMatrix("_DoorFrameToLeaf", DoorPortalGeometry.LeafToFrame(portal.doorWidth, portal.hingeOnRight, portal.LeafAngle).inverse);
        properties.SetVector("_DoorSize", new Vector4(portal.doorWidth * .5f, portal.doorHeight, Mathf.Abs(portal.LeafAngle), revealAngle));
    }

    public void FillSafetyProperties(MaterialPropertyBlock properties)
    {
        properties.SetTexture("_SafetyFilm", LoadingSafetyFrame);
        // Eye positions are in tracking space. Taking their difference here avoids
        // the same far-from-origin world coordinates that can distort the room.
        float separation = .064f;
        var head = UnityEngine.XR.InputDevices.GetDeviceAtXRNode(UnityEngine.XR.XRNode.Head);
        if (head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.leftEyePosition, out var left) &&
            head.TryGetFeatureValue(UnityEngine.XR.CommonUsages.rightEyePosition, out var right))
        {
            float measured = Vector3.Distance(left, right);
            if (measured > .04f && measured < .09f) separation = measured;
        }
        properties.SetFloat("_SafetyHalfIPD", separation * .5f);
        properties.SetFloat("_SafetyMonoEye", view.stereoActiveEye == Camera.MonoOrStereoscopicEye.Left ? -1f :
            view.stereoActiveEye == Camera.MonoOrStereoscopicEye.Right ? 1f : 0f);
    }

    private void OnDisable()
    {
        DrawingAperture = false;
        ReturnWindowOnly = false;
        LoadingSafetyFrame = null;
        if (guideCamera != null)
        {
            guideCamera.enabled = false;
            guideCamera.cullingMask = VisitorMask;
        }
        if (captured && view != null) view.cullingMask = originalMask;
    }
}
