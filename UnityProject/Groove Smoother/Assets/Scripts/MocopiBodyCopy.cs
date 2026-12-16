using UnityEngine;

public class MocopiBodyCopy : MonoBehaviour
{
    public Animator sourceAnimator; // Racer_MocopiSource の Animator
    private Animator targetAnimator;

    // 両腕（Shoulder〜Hand）はQuest 2のIKに任せるためコピー対象から外す
    private static readonly HumanBodyBones[] bodyBones = {
        HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest,
        HumanBodyBones.Neck, HumanBodyBones.Head,
        HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
        HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        // コピー対象のボーン配列に以下2つを追加
        HumanBodyBones.LeftShoulder, HumanBodyBones.RightShoulder,
    };

    void Awake() => targetAnimator = GetComponent<Animator>();

    void LateUpdate()
    {
        if (sourceAnimator == null || targetAnimator == null) return;

        // 腰の高さ（Y）だけ同期
        Transform srcHips = sourceAnimator.GetBoneTransform(HumanBodyBones.Hips);
        Transform dstHips = targetAnimator.GetBoneTransform(HumanBodyBones.Hips);
        if (srcHips != null && dstHips != null)
        {
            dstHips.localPosition = new Vector3(dstHips.localPosition.x, srcHips.localPosition.y, dstHips.localPosition.z);
        }

        // 下半身・体幹・頭の回転をコピー
        foreach (var bone in bodyBones)
        {
            Transform src = sourceAnimator.GetBoneTransform(bone);
            Transform dst = targetAnimator.GetBoneTransform(bone);
            if (src != null && dst != null) dst.localRotation = src.localRotation;
        }
    }
}