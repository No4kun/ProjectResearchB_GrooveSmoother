using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;
using TMPro; // TextMeshProを使っている場合（通常のTextなら UnityEngine.UI.Text に変更）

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
        public Transform ikHint; // ★追加：左右それぞれの肘ガイド(Hint)
        public Vector3 positionOffset;
        public Vector3 rotationOffset;

        [Header("Signal Processing")]
        public bool useEnhancer = true;
        public MotionEnhancer enhancer = new MotionEnhancer();

        [HideInInspector] public Vector3 lastRawPos;
        [HideInInspector] public Vector3 lastOutPos;
        [HideInInspector] public float lastRawSpeed;
        [HideInInspector] public float lastOutSpeed;

        private readonly Queue<PoseSample> buffer = new Queue<PoseSample>();

        public void Sync(bool enableCorrection, float sharpnessGain, float delaySeconds,
                         Transform torsoBottom, Transform torsoTop, float torsoRadius)
        {
            if (vrTarget == null || ikTarget == null) return;

            Vector3 rawPos = vrTarget.TransformPoint(positionOffset);
            Quaternion currentRot = vrTarget.rotation * Quaternion.Euler(rotationOffset);
            Vector3 processedPos = rawPos;

            // --- 1. 信号処理（MotionEnhancer） ---
            if (enableCorrection && useEnhancer && enhancer != null)
            {
                enhancer.sharpnessGain = sharpnessGain;
                // ※MotionEnhancer.csの実際のメソッド名・引数に合わせてください
                processedPos = enhancer.Process(rawPos, Time.deltaTime);
            }

            // 速度ログ用（必要に応じて更新）
            float dt = Mathf.Max(Time.deltaTime, 0.0001f);
            lastRawSpeed = (rawPos - lastRawPos).magnitude / dt;
            lastOutSpeed = (processedPos - lastOutPos).magnitude / dt;
            lastRawPos = rawPos;
            lastOutPos = processedPos;

            Vector3 finalPos = processedPos;
            Quaternion finalRot = currentRot;

            // --- 2. 遅延バッファ（mocopiとの時間同期） ---
            if (delaySeconds > 0.001f)
            {
                float now = Time.time;
                buffer.Enqueue(new PoseSample { time = now, position = processedPos, rotation = currentRot });
                float targetTime = now - delaySeconds;

                while (buffer.Count > 1 && buffer.Peek().time < targetTime)
                {
                    PoseSample oldest = buffer.Dequeue();
                    PoseSample next = buffer.Peek();
                    if (next.time >= targetTime)
                    {
                        float t = Mathf.InverseLerp(oldest.time, next.time, targetTime);
                        finalPos = Vector3.Lerp(oldest.position, next.position, t);
                        finalRot = Quaternion.Slerp(oldest.rotation, next.rotation, t);
                        break;
                    }
                }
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

            // --- 3. 胴体クランプ（貫通防止） ---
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

            float t = Mathf.Clamp01(Vector3.Dot(point - segStart, seg) / segLenSq);
            Vector3 closest = segStart + seg * t;
            Vector3 diff = point - closest;
            float dist = diff.magnitude;

            if (dist < radius)
            {
                Vector3 pushDir = (dist > 0.0001f) ? (diff / dist) : fallbackDir.normalized;
                return closest + pushDir * radius;
            }
            return point;
        }
    }

    [Header("Signal Processing & UI")]
    public bool enableCorrection = true;
    [Range(0f, 0.2f)] public float currentSharpnessGain = 0.03f;
    public float gainStep = 0.01f;
    public GameObject statusIndicator;
    public TMP_Text statusText; // 通常のTextなら public Text statusText; に変更
    public Slider gainSlider;

    public VRMap head;
    public VRMap leftHand;
    public VRMap rightHand;

    [Header("Mocopi Integration")]
    public Transform avatarHeadBone;
    [Range(0f, 200f)] public float handDelayMs = 70f;
    public Transform torsoBottomBone;
    public Transform torsoTopBone;
    [Range(0f, 0.35f)] public float torsoRadius = 0.16f;
    
    [Header("Mocopi Shoulder & Elbow Hint Sync")]
    public Animator mocopiSourceAnimator;     // Racer_MocopiSource の Animator
    [Range(0f, 0.5f)]
    public float hintPushOut = 0.25f;         // IK裏返り防止のため肘方向へ少し押し出す距離(m)
    public float hintSmoothSpeed = 25f;       // 腕を伸ばし切った際のガタつき防止用スムージング

    private Animator targetAnimator;

    private bool wasMenuPressed, wasLeftXPressed, wasRightAPressed, wasRightBPressed;

    void Start()
    {
        UpdateUI();
    }

    void LateUpdate()
    {
        HandleControllerInput();

        // XZ方向のドリフト補正
        if (head.vrTarget != null && avatarHeadBone != null)
        {
            Vector3 diff = head.vrTarget.position - avatarHeadBone.position;
            diff.y = 0f;
            transform.position += diff;
        }

        // 両腕の同期（信号処理 → 遅延バッファ → 胴体クランプ）
        float delaySec = handDelayMs * 0.001f;
        leftHand.Sync(enableCorrection, currentSharpnessGain, delaySec, torsoBottomBone, torsoTopBone, torsoRadius);
        rightHand.Sync(enableCorrection, currentSharpnessGain, delaySec, torsoBottomBone, torsoTopBone, torsoRadius);
        
        // mocopiの肘位置をRacer側の座標系へ写像し、IKのHint(肘ガイド)に適用
        SyncElbowHint(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, leftHand);
        SyncElbowHint(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, rightHand);
    }

    private void HandleControllerInput()
    {
        InputDevice leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        InputDevice rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);

        // 左メニューボタン：正面合わせ
        leftDevice.TryGetFeatureValue(CommonUsages.menuButton, out bool menuPressed);
        if (menuPressed && !wasMenuPressed)
        {
            AlignAvatarYawToHMD();
        }
        wasMenuPressed = menuPressed;

        // 左Xボタン：補正ON/OFF切り替え（※Yボタンにしたい場合は secondaryButton に変更）
        leftDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool leftXPressed);
        if (leftXPressed && !wasLeftXPressed)
        {
            enableCorrection = !enableCorrection;
            if (enableCorrection)
            {
                leftHand.enhancer.Reset();
                rightHand.enhancer.Reset();
            }
            UpdateUI();
        }
        wasLeftXPressed = leftXPressed;

        // 右Bボタン：ゲイン増加
        rightDevice.TryGetFeatureValue(CommonUsages.secondaryButton, out bool rightBPressed);
        if (rightBPressed && !wasRightBPressed)
        {
            float maxGain = (gainSlider != null) ? gainSlider.maxValue : 0.2f;
            currentSharpnessGain = Mathf.Clamp(currentSharpnessGain + gainStep, 0f, maxGain);
            UpdateUI();
        }
        wasRightBPressed = rightBPressed;

        // 右Aボタン：ゲイン減少
        rightDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool rightAPressed);
        if (rightAPressed && !wasRightAPressed)
        {
            float minGain = (gainSlider != null) ? gainSlider.minValue : 0f;
            currentSharpnessGain = Mathf.Clamp(currentSharpnessGain - gainStep, minGain, 0.2f);
            UpdateUI();
        }
        wasRightAPressed = rightAPressed;
    }

    private void UpdateUI()
    {
        if (statusText != null)
        {
            statusText.text = $"Correction: {(enableCorrection ? "ON" : "OFF")}\nGain: {currentSharpnessGain:F2}";
        }
        if (gainSlider != null)
        {
            gainSlider.value = currentSharpnessGain;
        }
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
    
    private void SyncElbowHint(HumanBodyBones upperArmBone, HumanBodyBones lowerArmBone, VRMap handMap)
    {
        if (mocopiSourceAnimator == null || targetAnimator == null) return;
        if (handMap.ikHint == null || handMap.ikTarget == null) return;

        // 基準となる胸ボーンを取得（UpperChest -> Chest -> Hips の順でフォールバック）
        Transform srcRef = GetCommonReferenceBone(mocopiSourceAnimator, targetAnimator, out Transform dstRef);
        Transform srcElbow = mocopiSourceAnimator.GetBoneTransform(lowerArmBone);
        Transform dstUpperArm = targetAnimator.GetBoneTransform(upperArmBone);

        if (srcRef == null || dstRef == null || srcElbow == null || dstUpperArm == null) return;

        // mocopi側の胸基準ローカル座標で肘の位置を取り、Racer側のワールド座標へ変換
        Vector3 localElbow = srcRef.InverseTransformPoint(srcElbow.position);
        Vector3 mappedElbow = dstRef.TransformPoint(localElbow);

        // 肘ピッタリだと腕を伸ばした際にIKが逆折れしやすいため、
        // 「肩と手首の中点 -> 肘」の方向へ hintPushOut だけ外側へ押し出す
        Vector3 midPoint = (dstUpperArm.position + handMap.ikTarget.position) * 0.5f;
        Vector3 bendDir = mappedElbow - midPoint;

        Vector3 targetHintPos = (bendDir.sqrMagnitude > 0.0004f)
            ? mappedElbow + bendDir.normalized * hintPushOut
            : mappedElbow;

        // 急なフリップを抑えるため軽くスムージングして適用
        float t = 1f - Mathf.Exp(-hintSmoothSpeed * Time.deltaTime);
        handMap.ikHint.position = Vector3.Lerp(handMap.ikHint.position, targetHintPos, t);
    }

    private Transform GetCommonReferenceBone(Animator srcAnim, Animator dstAnim, out Transform dstBone)
    {
        HumanBodyBones[] candidates = { HumanBodyBones.UpperChest, HumanBodyBones.Chest, HumanBodyBones.Spine, HumanBodyBones.Hips };
        foreach (var bone in candidates)
        {
            Transform s = srcAnim.GetBoneTransform(bone);
            Transform d = dstAnim.GetBoneTransform(bone);
            if (s != null && d != null)
            {
                dstBone = d;
                return s;
            }
        }
        dstBone = null;
        return null;
    }
}