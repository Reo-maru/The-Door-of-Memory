using UnityEngine;
using UnityEngine.XR;
using System.Collections.Generic;

public class QuestSimpleMove : MonoBehaviour
{
    [Header("VRカメラ")]
    public Transform cameraTransform;

    [Header("移動速度")]
    public float moveSpeed = 2.0f;

    [Header("回転速度")]
    public float turnSpeed = 60.0f;

    private InputDevice leftController;
    private InputDevice rightController;

    void Start()
    {
        if (cameraTransform == null && Camera.main != null)
        {
            cameraTransform = Camera.main.transform;
        }

        FindControllers();
    }

    void Update()
    {
        if (!leftController.isValid || !rightController.isValid)
        {
            FindControllers();
        }

        Vector2 moveAxis = Vector2.zero;
        Vector2 turnAxis = Vector2.zero;

        if (leftController.isValid)
        {
            leftController.TryGetFeatureValue(CommonUsages.primary2DAxis, out moveAxis);
        }

        if (rightController.isValid)
        {
            rightController.TryGetFeatureValue(CommonUsages.primary2DAxis, out turnAxis);
        }

        // Unity Editor確認用
        if (Input.GetKey(KeyCode.W)) moveAxis.y += 1;
        if (Input.GetKey(KeyCode.S)) moveAxis.y -= 1;
        if (Input.GetKey(KeyCode.A)) moveAxis.x -= 1;
        if (Input.GetKey(KeyCode.D)) moveAxis.x += 1;

        if (Input.GetKey(KeyCode.Q)) turnAxis.x -= 1;
        if (Input.GetKey(KeyCode.E)) turnAxis.x += 1;

        Move(moveAxis);
        Turn(turnAxis);
    }

    void FindControllers()
    {
        List<InputDevice> leftDevices = new List<InputDevice>();
        List<InputDevice> rightDevices = new List<InputDevice>();

        InputDevices.GetDevicesAtXRNode(XRNode.LeftHand, leftDevices);
        InputDevices.GetDevicesAtXRNode(XRNode.RightHand, rightDevices);

        if (leftDevices.Count > 0)
        {
            leftController = leftDevices[0];
            Debug.Log("左コントローラー認識：" + leftController.name);
        }

        if (rightDevices.Count > 0)
        {
            rightController = rightDevices[0];
            Debug.Log("右コントローラー認識：" + rightController.name);
        }
    }

    void Move(Vector2 axis)
    {
        if (cameraTransform == null) return;
        if (axis.sqrMagnitude < 0.01f) return;

        Vector3 forward = cameraTransform.forward;
        Vector3 right = cameraTransform.right;

        forward.y = 0;
        right.y = 0;

        forward.Normalize();
        right.Normalize();

        Vector3 direction = forward * axis.y + right * axis.x;

        transform.position += direction * moveSpeed * Time.deltaTime;
    }

    void Turn(Vector2 axis)
    {
        if (Mathf.Abs(axis.x) < 0.1f) return;

        transform.Rotate(0, axis.x * turnSpeed * Time.deltaTime, 0);
    }
}