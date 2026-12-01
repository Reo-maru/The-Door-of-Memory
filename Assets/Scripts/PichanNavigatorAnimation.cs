using UnityEngine;

/// <summary>会話時は全身を動かし、街を生成している間は腕を下ろした待機姿勢を表示する。</summary>
public sealed class PichanNavigatorAnimation : MonoBehaviour
{
    public Animator animator;
    private DoorNavigatorVoice voice;
    [System.NonSerialized] public MemoryDoor.Demo2.Demo2Piichan questVoice;
    private static readonly int Speaking = Animator.StringToHash("Speaking");
    private static readonly int Idle = Animator.StringToHash("Base Layer.Idle");
    private DoorConversationSession session;
    private SkinnedMeshRenderer skin;
    private MeshRenderer waitingRenderer;
    private Mesh waitingMesh;

    public void Bind(DoorNavigatorVoice source, DoorConversationSession conversation = null)
    {
        voice = source;
        session = conversation;
        if (session == null || waitingRenderer != null || animator == null || animator.gameObject == gameObject) return;
        skin = animator.GetComponentInChildren<SkinnedMeshRenderer>();
        if (skin == null || skin.sharedMesh == null || animator.runtimeAnimatorController == null) return;

        // The XR origin can be hundreds of kilometres from the destination while tiles load.
        // Bake the authored idle pose once, near zero, using only the prefab's FBX rig.
        var rig = Instantiate(animator, Vector3.zero, Quaternion.identity);
        try
        {
            rig.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            rig.Rebind();
            rig.Play(Idle, 0, 0f);
            rig.Update(0f);
            var bakedSkin = rig.GetComponentInChildren<SkinnedMeshRenderer>();
            waitingMesh = new Mesh { name = "Pichan waiting pose" };
            bakedSkin.BakeMesh(waitingMesh, false);
        }
        finally
        {
            rig.gameObject.SetActive(false);
            Destroy(rig.gameObject);
        }

        var pose = new GameObject("Pichan waiting pose");
        pose.layer = skin.gameObject.layer;
        pose.transform.SetParent(skin.transform, false);
        pose.AddComponent<MeshFilter>().sharedMesh = waitingMesh;
        waitingRenderer = pose.AddComponent<MeshRenderer>();
        waitingRenderer.sharedMaterials = skin.sharedMaterials;
        waitingRenderer.shadowCastingMode = skin.shadowCastingMode;
        waitingRenderer.receiveShadows = skin.receiveShadows;
        waitingRenderer.renderingLayerMask = skin.renderingLayerMask;
        waitingRenderer.enabled = false;
    }

    private void Update()
    {
        bool generating = session != null && session.Current == DoorConversationSession.Step.Loading;
        if (waitingRenderer != null && waitingRenderer.enabled != generating)
        {
            skin.enabled = !generating;
            waitingRenderer.enabled = generating;
        }
        if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null)
            animator.SetBool(Speaking, !generating &&
                ((questVoice != null && questVoice.IsSpeaking) || (voice != null && voice.IsSpeaking)));
    }

    private void OnDisable()
    {
        if (waitingRenderer != null && waitingRenderer.enabled)
        {
            waitingRenderer.enabled = false;
            if (skin != null) skin.enabled = true;
        }
        if (animator != null && animator.isActiveAndEnabled && animator.runtimeAnimatorController != null)
            animator.SetBool(Speaking, false);
    }

    private void OnDestroy()
    {
        if (waitingMesh != null) Destroy(waitingMesh);
    }
}
