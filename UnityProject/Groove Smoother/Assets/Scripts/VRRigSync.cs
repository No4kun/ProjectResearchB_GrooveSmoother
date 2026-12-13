using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

public class VRRigSync : MonoBehaviour
{
    private struct PoseSample
    {
        public float time;
        public Vector3 position;
        public Quaternion rotation;
    }

    [System.Serializable]
    public class VRMap
    {
        public Transform vrTarget;
        public Transform ikTarget;
        public Vector3 positionOffset;
        public Vector3 rotationOffset;

        // 案2-A：遅延バッファ用キュー
        private readonly Queue<PoseSample> buffer = new Queue<PoseSample>();

        public void Sync(float delaySeconds, Transform torsoBottom, Transform torsoTop, float torsoRadius)
        {
            if (vrTarget == null || ikTarget == null) return;

            // 現在のターゲット姿勢を計算
            Vector3 currentPos = vrTarget.TransformPoint(positionOffset);
            Quaternion currentRot = vrTarget.rotation * Quaternion.Euler(rotationOffset);

            Vector3 finalPos = currentPos;
            Quaternion finalRot = currentRot;

            // --- 案2-A：遅延バッファ（Delay Line） ---
            if (delaySeconds > 0.001f)
            {
                float now = Time.time;
                buffer.Enqueue(new PoseSample { time = now, position = currentPos, rotation = currentRot });

                float targetTime = now - delaySeconds;

                // targetTimeより古いサンプルを間引き、直前の1件を保持
                while (buffer.Count > 1 && buffer.Peek().time < targetTime)
                {
                    PoseSample oldest = buffer.Dequeue();
                    PoseSample next = buffer.Peek();

                    // oldest と next の間に targetTime がある場合は補間して滑らかにする
                    if (next.time >= targetTime)
                    {
                        float t = Mathf.InverseLerp(oldest.time, next.time, targetTime);
                        finalPos = Vector3.Lerp(oldest.position, next.position, t);
                        finalRot = Quaternion.Slerp(oldest.rotation, next.rotation, t);
                        break;
                    }
                }

                // バッファが溜まりきる前（起動直後）は最古のサンプルを使用
                if (buffer.Count == 1)
                {
                    PoseSample s = buffer.Peek();
                    finalPos = s.position;
                    finalRot = s.rotation;
                }
            }
            else
            {
                buffer.Clear();
            }

            // --- 案1-A：胴体（カプセル）への侵入禁止クランプ ---
            if (torsoBottom != null && torsoTop != null && torsoRadius > 0f)
            {
                finalPos = ClampOutsideTorso(finalPos, torsoBottom.position, torsoTop.position, torsoRadius, torsoTop.forward);
            }

            ikTarget.position = finalPos;
            ikTarget.rotation = finalRot;
        }

        private Vector3 ClampOutsideTorso(Vector3 point, Vector3 segStart, Vector3 segEnd, float radius, Vector3 fallbackDir)
        {
            Vector3 seg = segEnd - segStart;
            float segLenSq = seg.sqrMagnitude;
            if (segLenSq < 0.0001f) return point;

            // 胴体の中心軸（Hips〜Spine2）上の最近接点を求める
            float t = Mathf.Clamp01(Vector3.Dot(point - segStart, seg) / segLenSq);
            Vector3 closest = segStart + seg * t;

            Vector3 diff = point - closest;
            float dist = diff.magnitude;

            // 半径より内側に入っていたら表面まで押し出す
            if (dist < radius)
            {
                Vector3 pushDir = (dist > 0.0001f) ? (diff / dist) : fallbackDir.normalized;
                return closest + pushDir * radius;
            }
            return point;
        }
    }

    public VRMap head;
    public VRMap leftHand;
    public VRMap rightHand;

    [Header("Mocopi Integration")]
    public Transform avatarHeadBone;   // mixamorig6:Head

    [Header("2-A: Delay Sync (ms)")]
    [Range(0f, 200f)]
    public float handDelayMs = 70f;    // mocopiとの遅延差（初期値70ms）

    [Header("1-A: Torso Clamp")]
    public Transform torsoBottomBone;  // mixamorig6:Hips
    public Transform torsoTopBone;     // mixamorig6:Spine2
    [Range(0f, 0.35f)]
    public float torsoRadius = 0.16f;  // 胴体の侵入禁止半径（初期値16cm）

    private bool wasButtonPressed = false;

    void LateUpdate()
    {
        // 0. 左メニューボタンで正面合わせ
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

        // 2. 両腕のIKターゲット同期（遅延バッファ＋胴体クランプ適用）
        float delaySec = handDelayMs * 0.001f;
        leftHand.Sync(delaySec, torsoBottomBone, torsoTopBone, torsoRadius);
        rightHand.Sync(delaySec, torsoBottomBone, torsoTopBone, torsoRadius);
    }

    public void AlignAvatarYawToHMD()
    {
        if (head.vrTarget == null) return;
        Animator anim = GetComponent<Animator>();
        if (anim == null) return;

        Transform leftHip = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
        Transform rightHip = anim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
        if (leftHip == null || rightHip == null) return;

        Vector3 hmdForward = head.vrTarget.forward;
        hmdForward.y = 0f;
        if (hmdForward.sqrMagnitude < 0.001f) return;

        Vector3 rightDir = rightHip.position - leftHip.position;
        rightDir.y = 0f;
        if (rightDir.sqrMagnitude < 0.001f) return;

        Vector3 avatarForward = Vector3.Cross(rightDir, Vector3.up);
        float yawDiff = Vector3.SignedAngle(avatarForward, hmdForward, Vector3.up);
        transform.Rotate(0f, yawDiff, 0f, Space.World);
    }
}