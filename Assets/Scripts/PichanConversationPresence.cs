using UnityEngine;

/// <summary>実物ドア側の案内役が、会話できる位置の体験者へゆっくり向き直る。</summary>
[DefaultExecutionOrder(230)]
public sealed class PichanConversationPresence : MonoBehaviour
{
    public DoorNavigatorController navigator;
    [Range(0, 90)] public float maximumTurn = 55;
    [Range(10, 180)] public float turnDegreesPerSecond = 65;
    private Quaternion restRotation;
    private bool initialized;

    private void Start()
    {
        if (navigator == null || navigator.modelSlot == null) { enabled = false; return; }
        restRotation = navigator.modelSlot.localRotation;
        initialized = true;
    }

    public Quaternion FacingRotation(Vector3 viewerPosition)
    {
        var slot = navigator.modelSlot;
        Vector3 direction = slot.parent.InverseTransformDirection(viewerPosition - slot.position);
        direction.y = 0;
        if (direction.sqrMagnitude < .04f) return restRotation;
        float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
        float restYaw = restRotation.eulerAngles.y;
        float turn = Mathf.Clamp(Mathf.DeltaAngle(restYaw, yaw), -maximumTurn, maximumTurn);
        return Quaternion.Euler(0, restYaw + turn, 0);
    }

    private void LateUpdate()
    {
        if (!initialized || navigator.portal == null || navigator.portal.IsInsideMemory) return;
        var portal = navigator.portal;
        Quaternion target = !portal.IsDesktopMode && portal.CanConverse && portal.DoorPositionCalibrated ?
            FacingRotation(portal.headCamera.transform.position) : restRotation;
        navigator.modelSlot.localRotation = Quaternion.RotateTowards(navigator.modelSlot.localRotation,
            target, turnDegreesPerSecond * Time.unscaledDeltaTime);
    }

    private void OnDisable()
    {
        if (initialized && navigator != null && navigator.modelSlot != null)
            navigator.modelSlot.localRotation = restRotation;
    }
}
