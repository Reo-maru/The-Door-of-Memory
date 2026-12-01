using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Poses the XR Hands sample mesh in the tracked controller's grip space.</summary>
public sealed class MemoryControllerHandModel : MonoBehaviour
{
    const string ResourceFolder = "MemoryDoorHands/";
    static readonly string[] FingerNames = { "Thumb", "Index", "Middle", "Ring", "Little" };
    static readonly string[] FingerJoints = { "Proximal", "Intermediate", "Distal", "Tip" };
    static readonly string[] ThumbJoints = { "Metacarpal", "Proximal", "Distal", "Tip" };

    // Additional degrees of flexion on top of the model's naturally curved rest pose.
    static readonly Vector3[] RelaxedAngles = {
        new Vector3(8, 5, 4), new Vector3(4, 5, 3), new Vector3(25, 32, 12),
        new Vector3(30, 35, 13), new Vector3(32, 38, 15)
    };
    static readonly Vector3[] PressedAngles = {
        new Vector3(28, 18, 12), new Vector3(39, 42, 15), new Vector3(47, 55, 19),
        new Vector3(49, 57, 20), new Vector3(50, 59, 22)
    };

    struct Hinge
    {
        public Transform joint;
        public Quaternion bindRotation;
        public Vector3 localAxis;
    }

    readonly Hinge[] hinges = new Hinge[15];
    bool bound;
    float lastGrip = -1f, lastTrigger = -1f;
    bool lastThumbTouch;

    public static MemoryControllerHandModel Create(Transform parent, bool left)
    {
        var prefab = Resources.Load<GameObject>(ResourceFolder + (left ? "LeftHand" : "RightHand"));
        var material = Resources.Load<Material>(ResourceFolder + "ControllerHand");
        if (!prefab || !material)
        {
            Debug.LogError("コントローラーの手モデルまたはマテリアルを読み込めません。");
            return null;
        }

        // Prepare at the origin so bind-pose measurements retain millimetre precision
        // even when the caller is currently flying over a distant Cesium tile.
        var root = new GameObject(left ? "Left controller hand" : "Right controller hand");
        root.layer = MemoryControllerHands.HandLayer;
        var hand = root.AddComponent<MemoryControllerHandModel>();
        var model = Instantiate(prefab, root.transform, false);
        if (model.TryGetComponent<Animator>(out var animator)) animator.enabled = false;
        if (!hand.Bind(model, left, material))
        {
            root.SetActive(false);
            Destroy(root);
            Debug.LogError("手モデルのスキンまたは指のボーンが見つかりません。");
            return null;
        }
        root.transform.SetParent(parent, false);
        hand.SetFingers(0f, 0f, false);
        return hand;
    }

    bool Bind(GameObject model, bool left, Material material)
    {
        string prefix = left ? "L_" : "R_";
        var bones = new Dictionary<string, Transform>();
        foreach (var node in model.GetComponentsInChildren<Transform>(true))
        {
            node.gameObject.layer = MemoryControllerHands.HandLayer;
            bones[node.name] = node;
        }
        var skin = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
        if (!skin || !bones.TryGetValue(prefix + "Wrist", out var wrist) ||
            !bones.TryGetValue(prefix + "Palm", out var palm) ||
            !bones.TryGetValue(prefix + "IndexProximal", out var index) ||
            !bones.TryGetValue(prefix + "MiddleProximal", out var middle) ||
            !bones.TryGetValue(prefix + "LittleProximal", out var little)) return false;

        // Unity's OpenXR grip points +Z from little finger to thumb. The back of
        // the right palm faces +X; the left is mirrored. Use landmarks from each FBX.
        Vector3 towardWrist = (wrist.position - middle.position).normalized;
        Vector3 towardIndex = Vector3.ProjectOnPlane(index.position - little.position, towardWrist);
        var landmarks = Quaternion.LookRotation(towardIndex, towardWrist);
        model.transform.rotation = Quaternion.Inverse(landmarks) * model.transform.rotation;
        Vector3 palmInward = left ? Vector3.right : Vector3.left;
        model.transform.position -= palm.position + palmInward * 0.018f;

        for (int finger = 0; finger < FingerNames.Length; finger++)
        {
            var suffixes = finger == 0 ? ThumbJoints : FingerJoints;
            Vector3 inward = finger == 0 ? (palmInward + Vector3.back * 0.85f).normalized : palmInward;
            for (int segment = 0; segment < 3; segment++)
            {
                string stem = prefix + FingerNames[finger];
                if (!bones.TryGetValue(stem + suffixes[segment], out var bone) ||
                    !bones.TryGetValue(stem + suffixes[segment + 1], out var next)) return false;
                Vector3 axis = Vector3.Cross(next.position - bone.position, inward).normalized;
                hinges[3 * finger + segment] = new Hinge {
                    joint = bone, bindRotation = bone.localRotation, localAxis = bone.InverseTransformDirection(axis)
                };
            }
        }

        skin.sharedMaterial = material;
        skin.shadowCastingMode = ShadowCastingMode.Off;
        skin.receiveShadows = false;
        skin.allowOcclusionWhenDynamic = false;
        skin.updateWhenOffscreen = true;
        // The Touch grip pose can change in onBeforeRender, after normal skinning updates.
        skin.forceMatrixRecalculationPerRender = true;
        bound = true;
        return true;
    }

    public void SetFingers(float grip, float trigger, bool thumbTouch)
    {
        if (!bound) return;
        if (Mathf.Abs(grip - lastGrip) < 0.002f && Mathf.Abs(trigger - lastTrigger) < 0.002f &&
            thumbTouch == lastThumbTouch) return;
        lastGrip = grip;
        lastTrigger = trigger;
        lastThumbTouch = thumbTouch;
        for (int finger = 0; finger < FingerNames.Length; finger++)
        {
            float input = finger == 0 ? (thumbTouch ? 1f : 0f) : finger == 1 ? trigger : grip;
            Vector3 angles = Vector3.Lerp(RelaxedAngles[finger], PressedAngles[finger], input);
            for (int segment = 0; segment < 3; segment++)
            {
                var hinge = hinges[3 * finger + segment];
                hinge.joint.localRotation = hinge.bindRotation * Quaternion.AngleAxis(angles[segment], hinge.localAxis);
            }
        }
    }
}
