using UnityEngine;
using UnityEngine.XR; // 追加

public class VRRigSync : MonoBehaviour
{
    [System.Serializable]
    public class VRMap
    {
        public Transform vrTarget;
        public Transform ikTarget;
        public Vector3 positionOffset;
        public Vector3 rotationOffset;

        public void Sync()
        {
            if (vrTarget == null || ikTarget == null) return;
            ikTarget.position = vrTarget.TransformPoint(positionOffset);
            ikTarget.rotation = vrTarget.rotation * Quaternion.Euler(rotationOffset);
        }
    }

    public VRMap head;
    public VRMap leftHand;
    public VRMap rightHand;

    [Header("Mocopi Integration")]
    public Transform avatarHeadBone;   // mixamorig6:Head
    public Transform leftFootBone;     // mixamorig6:LeftFoot
    public Transform rightFootBone;    // mixamorig6:RightFoot
    public float footOffset = 0.08f;

    private bool wasButtonPressed = false;

    void LateUpdate()
    {
        // 0. 左コントローラーのメニューボタン（またはPCのRキー）でアバターの正面をHMDに揃える
        InputDevice leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        bool isPressed = false;
        leftDevice.TryGetFeatureValue(CommonUsages.menuButton, out isPressed);

        if (isPressed && !wasButtonPressed)
        {
            AlignAvatarYawToHMD();
        }
        wasButtonPressed = isPressed;

        // 1. XZ方向のドリフト補正
        if (head.vrTarget != null && avatarHeadBone != null)
        {
            Vector3 diff = head.vrTarget.position - avatarHeadBone.position;
            diff.y = 0f;
            transform.position += diff;
        }

        // 2. 両腕のIKターゲット同期
        leftHand.Sync();
        rightHand.Sync();
    }

    // アバターの頭（正面）の向きとHMDの向きのY軸差分だけ、アバター本体を回転させる
    public void AlignAvatarYawToHMD()
    {
        if (head.vrTarget == null) return;
        
        Animator anim = GetComponent<Animator>();
        if (anim == null) return;

        Transform leftHip = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        Transform rightHip = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        if (leftHip == null || rightHip == null) return;

        // HMDの水平な正面方向
        Vector3 hmdForward = head.vrTarget.forward;
        hmdForward.y = 0f;
        if (hmdForward.sqrMagnitude < 0.001f) return;

        // 「左脚の付け根 → 右脚の付け根」の水平ベクトルから、外積でアバターの正確な正面を算出
        Vector3 rightDir = rightHip.position - leftHip.position;
        rightDir.y = 0f;
        if (rightDir.sqrMagnitude < 0.001f) return;

        Vector3 avatarForward = Vector3.Cross(rightDir, Vector3.up);

        // HMDの正面とアバターの正面のズレ（Y軸）だけ回転させる
        float yawDiff = Vector3.SignedAngle(avatarForward, hmdForward, Vector3.up);
        transform.Rotate(0f, yawDiff, 0f, Space.World);
    }
}