using UnityEngine;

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

    // ↓ VRMapクラスの外（ここ）に定義する
    [Header("Mocopi Integration")]
    public Transform avatarHeadBone;   // mixamorig6:Head
    public Transform leftFootBone;     // mixamorig6:LeftFoot
    public Transform rightFootBone;    // mixamorig6:RightFoot
    public float footOffset = 0.08f;   // 足首ボーンから足裏までの高さ（約8cm）

    void LateUpdate()
    {
        // 1. XZ方向のドリフト補正（HMDの水平位置にアバターの頭を合わせる）
        if (head.vrTarget != null && avatarHeadBone != null)
        {
            Vector3 diff = head.vrTarget.position - avatarHeadBone.position;
            diff.y = 0f;
            transform.position += diff;
        }

        // 2. Y方向（高さ）の床接地補正（低い方の足裏をY=0に合わせる）
        /*if (leftFootBone != null && rightFootBone != null)
        {
            float lowestFootY = Mathf.Min(leftFootBone.position.y, rightFootBone.position.y);
            float heightDiff = (0f + footOffset) - lowestFootY;
            transform.position += new Vector3(0f, heightDiff, 0f);
        }*/

        // 3. 両腕のIKターゲット同期
        leftHand.Sync();
        rightHand.Sync();
    }
}