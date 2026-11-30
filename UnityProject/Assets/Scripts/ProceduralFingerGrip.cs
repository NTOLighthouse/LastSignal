using System.Collections.Generic;
using UnityEngine;

namespace LastSignal
{
    public enum HandPose
    {
        Idle = 0,
        PlugPinch = 1,
        RadioKnob = 2,
        LetterPinch = 3,
        PencilWrite = 4,
        Book = 5,
        Headphones = 6
    }

    /// <summary>
    /// Clean preset-based finger pose controller running in LateUpdate strictly AFTER 2-bone IK.
    /// - Captures restLocalRot ONCE in Awake/Start and NEVER accumulates rotation or alters localPosition/localScale.
    /// - Auto-verifies inward curl axis sign per finger once from straight rest pose.
    /// - Smoothly Lerps each phalanx to the target HandPose angles (Idle, PlugPinch, RadioKnob, LetterPinch, PencilWrite).
    /// Do NOT use for the callsign logbook (keep book hands on Idle pose).
    /// </summary>
    [DefaultExecutionOrder(30)]
    public sealed class ProceduralFingerGrip : MonoBehaviour
    {
        [System.Serializable]
        public sealed class FingerChain
        {
            public string fingerName;
            public bool isThumb;
            public Transform[] phalanges;
            [HideInInspector] public Quaternion[] restLocalRots;
            [HideInInspector] public float[] phalanxLengths;
            [HideInInspector] public float[] currentAngles;
            [HideInInspector] public Vector3[] verifiedAxes;
            [HideInInspector] public bool[] axisVerified;
        }

        [System.Serializable]
        public struct FingerGripProfile
        {
            [Range(0f, 1f)] public float thumb;
            [Range(0f, 1f)] public float index;
            [Range(0f, 1f)] public float middle;
            [Range(0f, 1f)] public float ring;
            [Range(0f, 1f)] public float pinky;
            [Range(0.2f, 1.4f)] public float proximalScale;
            [Range(0.2f, 1.4f)] public float intermediateScale;
            [Range(0.2f, 1.4f)] public float distalScale;
            [Tooltip("Доп. оппозиция (приведение) основания большого пальца к указательному.")]
            [Range(0f, 1f)] public float thumbOpposition;

            public FingerGripProfile(
                float thumb, float index, float middle, float ring, float pinky,
                float proximalScale = 1.0f, float intermediateScale = 1.0f, float distalScale = 0.78f,
                float thumbOpposition = 0.35f)
            {
                this.thumb = thumb;
                this.index = index;
                this.middle = middle;
                this.ring = ring;
                this.pinky = pinky;
                this.proximalScale = proximalScale;
                this.intermediateScale = intermediateScale;
                this.distalScale = distalScale;
                this.thumbOpposition = thumbOpposition;
            }

            public float GetFingerWeight(int fingerIdx)
            {
                switch (fingerIdx)
                {
                    case 0: return thumb;
                    case 1: return index;
                    case 2: return middle;
                    case 3: return ring;
                    default: return pinky;
                }
            }

            public float GetPhalanxScale(int phalanx, bool isPinchFinger)
            {
                if (phalanx == 0) return proximalScale > 0.01f ? proximalScale : 1f;
                if (phalanx == 1) return intermediateScale > 0.01f ? intermediateScale : 1f;
                float d = distalScale > 0.01f ? distalScale : 0.78f;
                // На щипках кончик пальца мягче (подушечка, а не крючок), а прибранные пальцы сгибаются плотнее
                return isPinchFinger ? d : Mathf.Lerp(d, 0.92f, 0.5f);
            }
        }

        [Header("Кисть и пальцы")]
        public Transform handBone;
        public bool isLeftHand = false;
        public List<FingerChain> fingers = new List<FingerChain>();

        [Header("Базовые оси сгибания (знак авто-проверяется внутрь ладони)")]
        public Vector3 fingerCurlAxis = Vector3.left;
        public Vector3 thumbCurlAxis = Vector3.left;

        [Header("Параметры плавности смены позы (живой тактильный темп)")]
        [HideInInspector] [Range(2f, 25f)] public float poseBlendSpeed = 7f; // legacy (не используется)

        [Header("Резкость пальцев")]
        [Tooltip("Скорость интерполяции пальцев к позе (выше = резче). 14-18 — собранно и естественно.")]
        [Range(2f, 60f)] public float fingerBlendSpeed = 16f;

        [Header("Живое дыхание пальцев в покое")]
        [Range(0f, 3f)] public float idleBreathAngleDeg = 1.1f;
        [Range(0.2f, 3f)] public float idleBreathSpeed = 1.15f;

        [Header("Анатомические профили всех 5 пальцев (0 = разогнут, 1 = согнут)")]
        public FingerGripProfile idleProfile = new FingerGripProfile(0.14f, 0.16f, 0.22f, 0.28f, 0.34f, 0.95f, 1.0f, 0.80f, 0.25f);
        public FingerGripProfile plugProfile = new FingerGripProfile(0.30f, 0.34f, 0.52f, 0.82f, 0.88f, 1.06f, 1.0f, 0.62f, 0.55f);
        public FingerGripProfile radioKnobProfile = new FingerGripProfile(0.44f, 0.50f, 0.78f, 0.86f, 0.90f, 1.06f, 1.0f, 0.60f, 0.65f);
        public FingerGripProfile pencilProfile = new FingerGripProfile(0.50f, 0.56f, 0.62f, 0.84f, 0.88f, 1.05f, 1.0f, 0.60f, 0.70f);
        public FingerGripProfile bookProfile = new FingerGripProfile(0.12f, 0.15f, 0.18f, 0.22f, 0.26f, 0.92f, 0.98f, 0.76f, 0.20f);
        public FingerGripProfile letterProfile = new FingerGripProfile(0.36f, 0.40f, 0.45f, 0.65f, 0.72f, 1.04f, 1.0f, 0.64f, 0.50f);
        public FingerGripProfile headphonesProfile = new FingerGripProfile(0.38f, 0.48f, 0.52f, 0.54f, 0.50f, 0.98f, 1.0f, 0.82f, 0.45f);

        [Header("Пресеты хватов (HandGripPreset). Пусто = процедурные профили выше")]
        public HandGripPreset idlePreset;
        public HandGripPreset pencilPreset;
        public HandGripPreset plugPreset;
        public HandGripPreset radioKnobPreset;
        public HandGripPreset bookPreset;
        public HandGripPreset letterPreset;
        public HandGripPreset headphonesPreset;

        private readonly List<Transform> _allBones = new List<Transform>();
        private readonly Dictionary<Transform, Quaternion> _boneRest = new Dictionary<Transform, Quaternion>();
        private readonly Dictionary<Transform, Quaternion> _boneCur = new Dictionary<Transform, Quaternion>();
        private bool _boneCacheBuilt;
        private bool _presetDirty;

        private HandPose _currentPose = HandPose.Idle;
        private bool _restCaptured;

        public HandPose CurrentPose => _currentPose;
        public bool IsGripping => _currentPose != HandPose.Idle && _currentPose != HandPose.Book && _currentPose != HandPose.Headphones;

        /// <summary>Пресет для текущей позы (null = процедурный фоллбэк).</summary>
        public HandGripPreset ActivePreset => GetPreset(_currentPose);

        public HandGripPreset GetPreset(HandPose pose)
        {
            switch (pose)
            {
                case HandPose.Idle: return idlePreset;
                case HandPose.PencilWrite: return pencilPreset;
                case HandPose.PlugPinch: return plugPreset;
                case HandPose.RadioKnob: return radioKnobPreset;
                case HandPose.Book: return bookPreset;
                case HandPose.LetterPinch: return letterPreset;
                case HandPose.Headphones: return headphonesPreset;
                default: return null;
            }
        }

        private bool HasAnyPreset()
        {
            return idlePreset != null || pencilPreset != null || plugPreset != null || radioKnobPreset != null
                || bookPreset != null || letterPreset != null || headphonesPreset != null;
        }

        private void BuildBoneCache()
        {
            if (_boneCacheBuilt || handBone == null) return;
            HandBoneUtil.Collect(handBone, _allBones);
            _boneRest.Clear();
            for (int i = 0; i < _allBones.Count; i++)
            {
                _boneRest[_allBones[i]] = _allBones[i].localRotation;
            }
            _boneCacheBuilt = true;
        }

        /// <summary>true = пресеты управляют костями в этом кадре (легаси-логику пропустить).</summary>
        private bool ApplyPresetBlend(HandGripPreset preset, float dt)
        {
            BuildBoneCache();
            if (!_boneCacheBuilt) return false;

            float t = 1f - Mathf.Exp(-Mathf.Max(0.1f, fingerBlendSpeed) * dt);

            if (!_presetDirty)
            {
                _boneCur.Clear();
                for (int i = 0; i < _allBones.Count; i++) _boneCur[_allBones[i]] = _allBones[i].localRotation;
                for (int f = 0; f < fingers.Count; f++)
                {
                    FingerChain chain = fingers[f];
                    if (chain == null || chain.currentAngles == null) continue;
                    for (int p = 0; p < chain.currentAngles.Length; p++) chain.currentAngles[p] = 0f;
                }
                _presetDirty = true;
            }

            bool converged = true;
            for (int i = 0; i < _allBones.Count; i++)
            {
                Transform bone = _allBones[i];
                if (bone == null) continue;
                // Запястьем управляет IK; пресет задаёт его только через handRotationOffsetEuler
                if (bone == handBone) continue;

                Quaternion target = _boneRest[bone];
                Vector3 e;
                if (preset != null && preset.TryGetEuler(HandBoneUtil.GetKey(handBone, bone), out e))
                {
                    target = Quaternion.Euler(e);
                }

                Quaternion cur = _boneCur.TryGetValue(bone, out Quaternion c0) ? c0 : bone.localRotation;
                cur = Quaternion.Slerp(cur, target, t);
                if (Quaternion.Angle(cur, target) > 0.15f) converged = false;
                _boneCur[bone] = cur;
                bone.localRotation = cur;
            }

            if (preset == null && converged)
            {
                for (int i = 0; i < _allBones.Count; i++)
                {
                    if (_allBones[i] != null && _allBones[i] != handBone) _allBones[i].localRotation = _boneRest[_allBones[i]];
                }
                _presetDirty = false;
                return false;
            }
            return true;
        }

        private void Awake()
        {
            EnsureFingersInitialized();
            CaptureRestPosesOnce();
            ResetAnglesImmediate();
        }

        private void Start()
        {
            EnsureFingersInitialized();
            CaptureRestPosesOnce();
            ResetAnglesImmediate();
        }

        public void SetPose(HandPose pose)
        {
            if (_currentPose == pose) return;
            EnsureFingersInitialized();
            CaptureRestPosesOnce();
            _currentPose = pose;
        }

        // Backwards-compatible convenience wrappers
        public void StartGrip(GameObject targetObject) => SetPose(HandPose.PlugPinch);
        public void StartPencilPresetGrip() => SetPose(HandPose.PencilWrite);
        public void ReleaseGrip() => SetPose(HandPose.Idle);

        public void ResetAnglesImmediate()
        {
            _currentPose = HandPose.Idle;
            if (_presetDirty && _boneCacheBuilt)
            {
                for (int i = 0; i < _allBones.Count; i++)
                {
                    if (_allBones[i] != null && _allBones[i] != handBone) _allBones[i].localRotation = _boneRest[_allBones[i]];
                }
            }
            _presetDirty = false;
            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain chain = fingers[f];
                if (chain == null || chain.phalanges == null || chain.currentAngles == null) continue;
                for (int p = 0; p < chain.currentAngles.Length; p++)
                {
                    chain.currentAngles[p] = 0f;
                    if (_restCaptured && chain.restLocalRots != null && p < chain.restLocalRots.Length && chain.phalanges[p] != null)
                    {
                        chain.phalanges[p].localRotation = chain.restLocalRots[p];
                    }
                }
            }
        }

        public void AutoPopulateFromHand()
        {
            if (handBone == null)
            {
                SimpleHandIK ik = GetComponent<SimpleHandIK>();
                if (ik != null)
                {
                    handBone = ik.hand;
                    isLeftHand = ik.isLeftHand;
                }
            }

            if (handBone == null) return;

            fingers.Clear();
            string suffix = isLeftHand ? ".L" : ".R";

            Transform t1 = handBone.Find("Daumen1" + suffix);
            Transform t2 = t1 != null ? t1.Find("Daumen2" + suffix) : null;
            Transform t3 = t2 != null ? t2.Find("Daumen3" + suffix) : null;
            AddFingerChain("Thumb", true, t1, t2, t3);

            string[] prefixes = { "Z_Finger", "M_Finger", "R_Finger", "K_Finger" };
            string[] labels = { "Index", "Middle", "Ring", "Pinky" };
            for (int i = 0; i < prefixes.Length; i++)
            {
                Transform f1 = handBone.Find(prefixes[i] + "1" + suffix);
                Transform f2 = f1 != null ? f1.Find(prefixes[i] + "2" + suffix) : null;
                Transform f3 = f2 != null ? f2.Find(prefixes[i] + "3" + suffix) : null;
                Transform f4 = f3 != null ? f3.Find(prefixes[i] + "4" + suffix) : null;
                AddFingerChain(labels[i], false, f2, f3, f4);
            }

            EnsureRuntimeArrays();
        }

        private void AddFingerChain(string label, bool isThumb, Transform b0, Transform b1, Transform b2)
        {
            var list = new List<Transform>(3);
            if (b0 != null) list.Add(b0);
            if (b1 != null) list.Add(b1);
            if (b2 != null) list.Add(b2);
            if (list.Count == 0) return;

            fingers.Add(new FingerChain
            {
                fingerName = label,
                isThumb = isThumb,
                phalanges = list.ToArray()
            });
        }

        private void EnsureFingersInitialized()
        {
            if (fingers == null || fingers.Count == 0)
            {
                AutoPopulateFromHand();
            }
            else
            {
                EnsureRuntimeArrays();
            }
        }

        private void EnsureRuntimeArrays()
        {
            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain chain = fingers[f];
                if (chain == null || chain.phalanges == null) continue;
                int count = chain.phalanges.Length;

                if (chain.currentAngles == null || chain.currentAngles.Length != count)
                    chain.currentAngles = new float[count];
                if (chain.restLocalRots == null || chain.restLocalRots.Length != count)
                    chain.restLocalRots = new Quaternion[count];
                if (chain.verifiedAxes == null || chain.verifiedAxes.Length != count)
                    chain.verifiedAxes = new Vector3[count];
                if (chain.axisVerified == null || chain.axisVerified.Length != count)
                    chain.axisVerified = new bool[count];

                if (chain.phalanxLengths == null || chain.phalanxLengths.Length != count)
                {
                    chain.phalanxLengths = new float[count];
                    for (int p = 0; p < count; p++)
                    {
                        float len = 0.022f;
                        if (chain.phalanges[p] != null && p + 1 < count && chain.phalanges[p + 1] != null)
                        {
                            len = Vector3.Distance(chain.phalanges[p].position, chain.phalanges[p + 1].position);
                        }
                        chain.phalanxLengths[p] = len < 0.005f ? 0.022f : len;
                    }
                }
            }
        }

        private void CaptureRestPosesOnce()
        {
            if (_restCaptured) return;
            EnsureRuntimeArrays();

            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain chain = fingers[f];
                if (chain == null || chain.phalanges == null) continue;
                for (int p = 0; p < chain.phalanges.Length; p++)
                {
                    Transform bone = chain.phalanges[p];
                    if (bone != null)
                    {
                        chain.restLocalRots[p] = bone.localRotation;
                    }
                    chain.axisVerified[p] = false;
                }
            }

            _restCaptured = true;
        }

        private void LateUpdate()
        {
            if (HandPoseAuthoringTool.EditModeActive) return; // ручная настройка: не перезаписываем кисть и пальцы
            if (fingers == null || fingers.Count == 0) return;
            if (!_restCaptured) CaptureRestPosesOnce();

            if (HasAnyPreset() || _presetDirty)
            {
                float pdt = Time.unscaledDeltaTime;
                if (ApplyPresetBlend(ActivePreset, pdt)) return;
            }

            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f) dt = Time.deltaTime;
            float lerpT = 1f - Mathf.Exp(-Mathf.Max(1f, fingerBlendSpeed) * dt);
            Vector3 defaultFingerAxis = fingerCurlAxis.sqrMagnitude > 1e-5f ? fingerCurlAxis.normalized : Vector3.left;
            Vector3 palmCenter = ComputePalmCenterWorld();
            Vector3 indexTipWorld = ComputeIndexTipWorld();
            float idleBreath = (_currentPose == HandPose.Idle && idleBreathAngleDeg > 0.001f)
                ? Mathf.Sin(Time.unscaledTime * idleBreathSpeed + (isLeftHand ? 0f : 1.2f)) * idleBreathAngleDeg
                : 0f;

            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain chain = fingers[f];
                if (chain == null || chain.phalanges == null) continue;

                Transform tipBone = chain.phalanges[chain.phalanges.Length - 1];
                float tipLen = (chain.phalanxLengths != null && chain.phalanxLengths.Length > 0)
                    ? chain.phalanxLengths[chain.phalanxLengths.Length - 1]
                    : 0.022f;

                for (int p = 0; p < chain.phalanges.Length; p++)
                {
                    Transform bone = chain.phalanges[p];
                    if (bone == null) continue;

                    Quaternion restRot = chain.restLocalRots[p];
                    Transform childBone = (p + 1 < chain.phalanges.Length) ? chain.phalanges[p + 1] : null;
                    float len = (chain.phalanxLengths != null && p < chain.phalanxLengths.Length) ? chain.phalanxLengths[p] : 0.022f;

                    if (!chain.axisVerified[p])
                    {
                        if (chain.isThumb)
                        {
                            // For thumb: test all 6 local axes (±X, ±Y, ±Z) at +20 deg and pick the one
                            // that moves ThumbTip closest to IndexTip (clean opposition pinch, never outward/down!)
                            chain.verifiedAxes[p] = VerifyThumbAxisTowardIndex(bone, restRot, tipBone, tipLen, indexTipWorld);
                        }
                        else
                        {
                            // For 4 fingers: verify inward curl axis once on proximal phalanx (p == 0)
                            chain.verifiedAxes[p] = (p == 0)
                                ? VerifyInwardAxis(bone, childBone, restRot, defaultFingerAxis, len, palmCenter)
                                : chain.verifiedAxes[0];
                        }
                        chain.axisVerified[p] = true;
                    }

                    float maxAllowed = chain.isThumb ? 28f : 72f;
                    float targetAngle = GetPoseAngle(_currentPose, chain, p) + (chain.isThumb ? idleBreath * 0.4f : idleBreath);
                    targetAngle = Mathf.Clamp(targetAngle, 0f, maxAllowed);
                    float cur = Mathf.Lerp(chain.currentAngles[p], targetAngle, lerpT);
                    cur = Mathf.Clamp(cur, 0f, maxAllowed);
                    chain.currentAngles[p] = cur;

                    // ONLY modify localRotation strictly from captured restRot (NEVER localPosition or localScale!)
                    bone.localRotation = cur > 0.01f
                        ? restRot * Quaternion.AngleAxis(cur, chain.verifiedAxes[p])
                        : restRot;
                }
            }
        }

        private FingerGripProfile GetProfile(HandPose pose)
        {
            switch (pose)
            {
                case HandPose.PlugPinch: return plugProfile;
                case HandPose.RadioKnob: return radioKnobProfile;
                case HandPose.PencilWrite: return pencilProfile;
                case HandPose.Book: return bookProfile;
                case HandPose.LetterPinch: return letterProfile;
                case HandPose.Headphones: return headphonesProfile;
                default: return idleProfile;
            }
        }

        private static int FingerIndex(FingerChain chain)
        {
            if (chain.isThumb) return 0;
            switch (chain.fingerName)
            {
                case "Index": return 1;
                case "Middle": return 2;
                case "Ring": return 3;
                default: return 4;
            }
        }

        private float GetPoseAngle(HandPose pose, FingerChain chain, int phalanx)
        {
            if (chain == null) return 0f;
            FingerGripProfile profile = GetProfile(pose);
            int idx = FingerIndex(chain);
            float k = Mathf.Clamp01(profile.GetFingerWeight(idx));

            if (chain.isThumb)
            {
                float baseOpp = Mathf.Lerp(0.28f, 0.62f, Mathf.Clamp01(profile.thumbOpposition));
                float scale = phalanx == 0 ? baseOpp : (phalanx == 1 ? 1.0f : 0.82f);
                return k * 28f * scale;
            }

            bool isPinchPose = pose == HandPose.PlugPinch || pose == HandPose.RadioKnob || pose == HandPose.PencilWrite || pose == HandPose.LetterPinch;
            bool isPinchFinger = isPinchPose && (idx == 1 || (idx == 2 && (pose == HandPose.PencilWrite || pose == HandPose.PlugPinch)));
            float phalanxScale = profile.GetPhalanxScale(phalanx, isPinchFinger);
            return k * 70f * phalanxScale;
        }
        private Vector3 ComputeIndexTipWorld()
        {
            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain ch = fingers[f];
                if (ch != null && ch.fingerName == "Index" && ch.phalanges != null && ch.phalanges.Length > 0)
                {
                    Transform tip = ch.phalanges[ch.phalanges.Length - 1];
                    if (tip != null)
                    {
                        return tip.position + tip.up * 0.022f;
                    }
                }
            }
            return ComputePalmCenterWorld();
        }

        private static readonly Vector3[] AllSixLocalAxes =
        {
            Vector3.right, Vector3.left,
            Vector3.up, Vector3.down,
            Vector3.forward, Vector3.back
        };

        private static Vector3 VerifyThumbAxisTowardIndex(
            Transform bone,
            Quaternion restRot,
            Transform thumbTipBone,
            float thumbTipLen,
            Vector3 indexTipWorld)
        {
            Vector3 bestAxis = Vector3.right;
            float bestDist = float.MaxValue;

            for (int i = 0; i < AllSixLocalAxes.Length; i++)
            {
                Vector3 candidate = AllSixLocalAxes[i];
                bone.localRotation = restRot * Quaternion.AngleAxis(20f, candidate);
                Vector3 tipPos = thumbTipBone != null
                    ? (thumbTipBone.position + thumbTipBone.up * thumbTipLen)
                    : (bone.position + bone.up * thumbTipLen);
                float d = Vector3.Distance(tipPos, indexTipWorld);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestAxis = candidate;
                }
            }

            bone.localRotation = restRot;
            return bestAxis;
        }

        private Vector3 ComputePalmCenterWorld()
        {
            if (handBone != null)
            {
                return handBone.position + handBone.up * 0.055f - handBone.forward * 0.055f;
            }
            return transform.position;
        }

        private static Vector3 GetTipWorldPosition(Transform bone, Transform childBone, float phalanxLen)
        {
            return childBone != null ? childBone.position : (bone.position + bone.up * phalanxLen);
        }

        private static Vector3 VerifyInwardAxis(
            Transform bone,
            Transform childBone,
            Quaternion restRot,
            Vector3 candidateAxis,
            float phalanxLen,
            Vector3 inwardRefPoint)
        {
            bone.localRotation = restRot * Quaternion.AngleAxis(15f, candidateAxis);
            float distPlus = Vector3.Distance(GetTipWorldPosition(bone, childBone, phalanxLen), inwardRefPoint);

            bone.localRotation = restRot * Quaternion.AngleAxis(-15f, candidateAxis);
            float distMinus = Vector3.Distance(GetTipWorldPosition(bone, childBone, phalanxLen), inwardRefPoint);

            bone.localRotation = restRot;
            return distPlus <= distMinus ? candidateAxis : -candidateAxis;
        }

        private bool AllAnglesZero()
        {
            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain chain = fingers[f];
                if (chain == null || chain.currentAngles == null) continue;
                for (int p = 0; p < chain.currentAngles.Length; p++)
                {
                    if (chain.currentAngles[p] > 0.01f) return false;
                }
            }
            return true;
        }
    }
}

