using CesiumForUnity;
using UnityEngine;
using UnityEngine.XR;

[DefaultExecutionOrder(80), DisallowMultipleComponent, RequireComponent(typeof(TrackedDoorPortal))]
public sealed class MemoryBalloonRide : MonoBehaviour
{
    public GameObject balloonModel;
    [InspectorName("実物のアルミフレーム")] public BalloonBasketLayout basket = new BalloonBasketLayout();
    [Min(1)] public float horizontalSpeed = 7f;
    [Min(.5f)] public float verticalSpeed = 4f;
    [Min(2)] public float maxAltitude = 120f;
    [Min(5)] public float flightRadius = 180f;
    public bool IsBoarded { get; private set; }
    public bool InFlight { get; private set; }
    public float Altitude => IsBoarded ? launchAltitude + offset.y : 0f;
    public Transform ReturnDoorMarker => IsBoarded ? (portal.IsDesktopMode ? desktopExit : portal.returnMarker) : null;
    public string HorizontalFlightHint { get; private set; }

    TrackedDoorPortal portal;
    Transform launch, deck, body, eye, desktopExit;
    CesiumGlobeAnchor launchAnchor, bodyAnchor, cityAnchor;
    BalloonRideVisuals visuals;
    MemoryBalloonClearance clearance;
    Vector3 bodyAtLaunch, cityAtLaunch, offset, velocity;
    Quaternion bodyOrientation, cityOrientation;
    bool returnWasPressed;
    bool altitudeMode;
    float launchAltitude;

    internal void Board(TrackedDoorPortal owner)
    {
        if (IsBoarded || !isActiveAndEnabled) return;
        portal = owner;
        launchAltitude = owner.mover.ArrivalBalloonHeight;
        var city = portal.cityCamera.transform;
        eye = portal.IsDesktopMode ? city : portal.headCamera.transform;
        body = portal.IsDesktopMode ? city : portal.xrOrigin;
        var geo = body.GetComponentInParent<CesiumGeoreference>();
        if (!launch)
        {
            launch = new GameObject("Balloon launch reference").transform;
            launch.SetParent(geo ? geo.transform : body.parent, false);
            deck = new GameObject("Balloon ride deck").transform;
            deck.SetParent(launch, false);
            if (geo) launchAnchor = launch.gameObject.AddComponent<CesiumGlobeAnchor>();
        }
        launch.gameObject.SetActive(true);
        Pose basketPose;
        if (portal.IsDesktopMode)
        {
            Vector3 forward = Vector3.ProjectOnPlane(city.forward, Vector3.up);
            Quaternion heading = forward.sqrMagnitude > .001f ? Quaternion.LookRotation(forward) : Quaternion.identity;
            basketPose = new Pose(city.position - Vector3.up * (float)portal.mover.heightOffset, heading);
        }
        else
        {
            // The calibrated doorway moves with the tracking space. A visitor may enter off-centre or looking sideways.
            basketPose = basket.PoseFromDoor(portal.doorFrame, portal.doorWidth);
        }
        if (launchAnchor) launchAnchor.adjustOrientationForGlobeWhenMoving = false;
        launch.SetPositionAndRotation(basketPose.position, basketPose.rotation);
        if (launchAnchor) launchAnchor.Sync();
        bodyAnchor=body.GetComponent<CesiumGlobeAnchor>();
        cityAnchor=city.GetComponent<CesiumGlobeAnchor>();
        bodyAtLaunch=launch.InverseTransformPoint(body.position);
        bodyOrientation=Quaternion.Inverse(launch.rotation)*body.rotation;
        cityAtLaunch=launch.InverseTransformPoint(city.position);
        cityOrientation=Quaternion.Inverse(launch.rotation)*city.rotation;
        offset=velocity=Vector3.zero;
        altitudeMode = false;
        deck.localPosition=Vector3.zero;
        if (!visuals) visuals=BalloonRideVisuals.Create(deck, balloonModel, basket, portal.doorWidth);
        else visuals.SetDoorOpening(basket, portal.doorWidth);
        if (portal.IsDesktopMode && portal.returnMarker)
        {
            if (!desktopExit) desktopExit = Instantiate(portal.returnMarker, deck, false);
            // This doorway belongs to the moving virtual basket; PC mode has no tracked room.
            desktopExit.SetLocalPositionAndRotation(
                new Vector3(basket.OpeningCenter(portal.doorWidth), 0f, -basket.Depth * .5f), Quaternion.identity);
            portal.FitReturnMarker(desktopExit, basket.OpeningWidth(portal.doorWidth));
            desktopExit.gameObject.SetActive(true);
        }
        if (visuals) visuals.SetClimb(0);
        clearance=new MemoryBalloonClearance(portal.mover,launch,geo);
        clearance.TryFloor(Vector3.zero,out _);
        InputDevices.GetDeviceAtXRNode(XRNode.RightHand).TryGetFeatureValue(CommonUsages.primary2DAxisClick,out returnWasPressed);
        IsBoarded=true;
    }

    private void LateUpdate()
    {
        if (!IsBoarded || portal.IsDesktopMode) return;
        var right=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        bool pressedReturn = right.TryGetFeatureValue(CommonUsages.primary2DAxisClick,out bool click) && click;
        bool returnNow = pressedReturn && !returnWasPressed;
        returnWasPressed=pressedReturn;
        if (returnNow)
        {
            portal.ReturnToReality();
            return;
        }
        if (!right.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 stick))
        {
            velocity = Vector3.zero;
            stick = Vector2.zero;
        }
        bool triggerHeld = right.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed) && pressed;
        if (!triggerHeld && right.TryGetFeatureValue(CommonUsages.trigger, out float pull))
            triggerHeld = pull >= (altitudeMode ? .40f : .55f);
        ApplyRightControllerInput(stick, triggerHeld, Time.unscaledDeltaTime);
    }

    internal void ApplyRightControllerInput(Vector2 rightStick, bool indexTriggerHeld, float seconds)
    {
        // Don't carry forward momentum into a climb, or continue climbing when steering again.
        if (altitudeMode != indexTriggerHeld) velocity = Vector3.zero;
        altitudeMode = indexTriggerHeld;
        ResolveFlightControls(rightStick, indexTriggerHeld, out Vector2 move, out float climb);
        ApplyFlightInput(move, climb, seconds);
    }

    internal static void ResolveFlightControls(Vector2 rightStick, bool indexTriggerHeld, out Vector2 move, out float climb)
    {
        const float deadZone = .17f;
        move = Vector2.zero;
        climb = 0f;
        if (!float.IsFinite(rightStick.x) || !float.IsFinite(rightStick.y)) return;
        if (indexTriggerHeld)
            climb = Mathf.Sign(rightStick.y) * Mathf.InverseLerp(deadZone, 1f, Mathf.Abs(rightStick.y));
        else
            move = rightStick.normalized * Mathf.InverseLerp(deadZone, 1f, rightStick.magnitude);
    }

    public void ApplyFlightInput(Vector2 move, float climb, float seconds)
    {
        if (!IsBoarded || !portal.IsInsideMemory || portal.mover.IsSearching) return;
        float dt=Mathf.Clamp(seconds,0,.1f);
        if (dt<=0) return;
        move=Vector2.ClampMagnitude(move,1);
        HorizontalFlightHint = null;
        var forward=launch.InverseTransformDirection(eye.forward);
        forward.y=0;
        if (forward.sqrMagnitude<.001f)
            forward=Vector3.Cross(launch.InverseTransformDirection(eye.right),Vector3.up);
        forward.Normalize();
        Vector3 direction=forward*move.y + Vector3.Cross(Vector3.up,forward)*move.x;
        Vector3 targetVelocity=direction*horizontalSpeed+Vector3.up*(Mathf.Clamp(climb,-1,1)*verticalSpeed);
        velocity=Vector3.MoveTowards(velocity,targetVelocity,Mathf.Max(horizontalSpeed,verticalSpeed)*1.6f*dt);
        Vector3 target=offset+velocity*dt;
        var desiredHorizontal = new Vector2(target.x, target.z);
        var horizontal=Vector2.ClampMagnitude(desiredHorizontal,flightRadius);
        if (move.sqrMagnitude > .01f && desiredHorizontal.sqrMagnitude > flightRadius * flightRadius &&
            (horizontal - new Vector2(offset.x, offset.z)).sqrMagnitude < .000001f)
            HorizontalFlightHint = "飛行範囲の端です。別の方向にスティックを倒してください。";
        target.x=horizontal.x;
        target.z=horizontal.y;
        float ceiling = Mathf.Max(0f, maxAltitude - launchAltitude);
        target.y=Mathf.Clamp(target.y,-launchAltitude,ceiling);
        bool moving=target.x!=offset.x || target.z!=offset.z;
        bool known=clearance.TryFloor(target,out float floor);
        if (moving && (!known || floor>target.y+.25f || floor>ceiling))
        {
            if (move.sqrMagnitude > .01f)
                HorizontalFlightHint = !known ? "進行方向の地形を読み込み中です。" :
                    floor > ceiling ? "この方向は建物が高いため、別の方向へ移動してください。" :
                    "進行方向に建物や高い地面があります。上昇するか、別の方向へ移動してください。";
            target.x=offset.x;
            target.z=offset.z;
            velocity.x=velocity.z=0;
            known=clearance.TryFloor(offset,out floor);
        }
        else if (known && moving) target.y=Mathf.Max(target.y,floor);
        // Do not jump vertically if a roof overhang is sampled next to the starting basket.
        // Ascent remains available while a new terrain patch is being streamed.
        if (known && (moving || target.y<offset.y)) target.y=Mathf.Max(target.y,Mathf.Min(floor,offset.y));
        if (!known && target.y<offset.y) target.y=offset.y;
        if (visuals) visuals.SetClimb(Mathf.Clamp((target.y-offset.y)/(dt*verticalSpeed),-1,1));
        if ((target-offset).sqrMagnitude<1e-12f) return;
        offset=target;
        if (offset.sqrMagnitude > 2.25f) InFlight=true;
        deck.localPosition=offset;
        body.position=launch.TransformPoint(bodyAtLaunch+offset);
        if (bodyAnchor) bodyAnchor.Sync();
        // Keep Cesium's loading camera and the operator preview over the same neighbourhood.
        if (!portal.IsDesktopMode)
        {
            portal.cityCamera.transform.position=launch.TransformPoint(cityAtLaunch+offset);
            if (cityAnchor) cityAnchor.Sync();
        }
    }

    internal void Leave()
    {
        if (!IsBoarded) return;
        IsBoarded=InFlight=false;
        HorizontalFlightHint=null;
        if (body && launch)
        {
            body.SetPositionAndRotation(launch.TransformPoint(bodyAtLaunch),launch.rotation*bodyOrientation);
            if (bodyAnchor) bodyAnchor.Sync();
        }
        if (portal && !portal.IsDesktopMode && portal.cityCamera && launch)
        {
            portal.cityCamera.transform.SetPositionAndRotation(launch.TransformPoint(cityAtLaunch),launch.rotation*cityOrientation);
            if (cityAnchor) cityAnchor.Sync();
        }
        if (visuals) visuals.SetClimb(0);
        if (launch) launch.gameObject.SetActive(false);
        offset=velocity=Vector3.zero;
        clearance=null;
    }

    private void OnDisable() => Leave();
    private void OnDestroy() { if (launch) Destroy(launch.gameObject); }
}
