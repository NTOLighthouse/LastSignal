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
        BookHold = 5,
        Point = 6
    }

    [System.Flags]
    public enum FingerSet
    {
        None = 0,
        Thumb = 1,
        Index = 2,
        Middle = 4,
        Ring = 8,
        Pinky = 16,
        All = 31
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

        [Header("Кисть и пальцы")]
        public Transform handBone;
        public bool isLeftHand = false;
        public List<FingerChain> fingers = new List<FingerChain>();

        [Header("Базовые оси сгибания (знак авто-проверяется внутрь ладони)")]
        public Vector3 fingerCurlAxis = Vector3.left;
        public Vector3 thumbCurlAxis = Vector3.left;

        [Header("Параметры плавности смены позы (живой тактильный темп)")]
        [Range(2f, 25f)] public float poseBlendSpeed = 7f;

        private HandPose _currentPose = HandPose.Idle;
        private bool _restCaptured;

        [Header("Пальцы по форме предмета")]
        [Tooltip("Зазор между подушечкой и поверхностью предмета (м).")]
        [Range(0f, 0.004f)] public float contactSkin = 0.0008f;
        [Range(0.004f, 0.014f)] public float fingertipRadius = 0.0075f;
        [Range(0.005f, 0.016f)] public float phalanxRadius = 0.0085f;

        /// <summary>
        /// Знаковое расстояние до поверхности удерживаемого предмета (мировая точка → м, отрицательное — внутри).
        /// Задаётся контроллером на каждый кадр; пальцы сгибаются ровно до касания и не проходят внутрь.
        /// </summary>
        [System.NonSerialized] public System.Func<Vector3, float> contactSdf;
        /// <summary>Какие пальцы обхватывают предмет (догибаются до касания). Остальные только не проходят внутрь.</summary>
        [System.NonSerialized] public FingerSet contactWrap = FingerSet.None;

        private static FingerSet SetOf(FingerChain ch)
        {
            if (ch.isThumb) return FingerSet.Thumb;
            switch (ch.fingerName)
            {
                case "Index": return FingerSet.Index;
                case "Middle": return FingerSet.Middle;
                case "Ring": return FingerSet.Ring;
                case "Pinky": return FingerSet.Pinky;
                default: return FingerSet.None;
            }
        }

        public HandPose CurrentPose => _currentPose;
        public bool IsGripping => _currentPose != HandPose.Idle;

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
            if (fingers == null || fingers.Count == 0) return;
            if (!_restCaptured) CaptureRestPosesOnce();

            // Leave Animator completely untouched once Idle pose has cleanly reached 0 deg
            if (_currentPose == HandPose.Idle && AllAnglesZero()) return;

            float dt = Time.unscaledDeltaTime;
            float lerpT = 1f - Mathf.Exp(-poseBlendSpeed * dt);
            Vector3 defaultFingerAxis = fingerCurlAxis.sqrMagnitude > 1e-5f ? fingerCurlAxis.normalized : Vector3.left;
            Vector3 palmCenter = ComputePalmCenterWorld();
            Vector3 indexTipWorld = ComputeIndexTipWorld();
            System.Func<Vector3, float> sdf = contactSdf;
            FingerSet wrap = contactWrap;

            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain chain = fingers[f];
                if (chain == null || chain.phalanges == null) continue;

                Transform tipBone = chain.phalanges[chain.phalanges.Length - 1];
                float tipLen = (chain.phalanxLengths != null && chain.phalanxLengths.Length > 0)
                    ? chain.phalanxLengths[chain.phalanxLengths.Length - 1]
                    : 0.022f;

                // Оси сгиба проверяем до подгонки по предмету.
                for (int p = 0; p < chain.phalanges.Length; p++)
                {
                    Transform bone = chain.phalanges[p];
                    if (bone == null || chain.axisVerified[p]) continue;
                    Quaternion restRot0 = chain.restLocalRots[p];
                    Transform childBone = (p + 1 < chain.phalanges.Length) ? chain.phalanges[p + 1] : null;
                    float len = (chain.phalanxLengths != null && p < chain.phalanxLengths.Length) ? chain.phalanxLengths[p] : 0.022f;
                    if (chain.isThumb)
                    {
                        // For thumb: test all 6 local axes (±X, ±Y, ±Z) at +20 deg and pick the one
                        // that moves ThumbTip closest to IndexTip (clean opposition pinch, never outward/down!)
                        chain.verifiedAxes[p] = VerifyThumbAxisTowardIndex(bone, restRot0, tipBone, tipLen, indexTipWorld);
                    }
                    else
                    {
                        // For 4 fingers: verify inward curl axis once on proximal phalanx (p == 0)
                        chain.verifiedAxes[p] = (p == 0)
                            ? VerifyInwardAxis(bone, childBone, restRot0, defaultFingerAxis, len, palmCenter)
                            : chain.verifiedAxes[0];
                    }
                    chain.axisVerified[p] = true;
                }

                // Подгонка по форме предмета: общий множитель сгиба пальца, при котором он касается поверхности.
                float curlScale = (sdf != null && _currentPose != HandPose.Idle)
                    ? FitCurlToSurface(chain, sdf, (wrap & SetOf(chain)) != 0)
                    : 1f;

                for (int p = 0; p < chain.phalanges.Length; p++)
                {
                    Transform bone = chain.phalanges[p];
                    if (bone == null) continue;

                    Quaternion restRot = chain.restLocalRots[p];

                    float maxAllowed = chain.isThumb ? 25f : 70f;
                    float targetAngle = Mathf.Clamp(GetPoseAngle(_currentPose, chain, p) * curlScale, 0f, maxAllowed);
                    float cur = Mathf.Lerp(chain.currentAngles[p], targetAngle, lerpT);
                    // С предметом в руке палец не задерживается внутри него: разгибается до касания сразу.
                    if (sdf != null && targetAngle < cur) cur = targetAngle;
                    if (_currentPose == HandPose.Idle && cur < 0.08f)
                    {
                        cur = 0f;
                    }
                    cur = Mathf.Clamp(cur, 0f, maxAllowed);
                    chain.currentAngles[p] = cur;

                    // ONLY modify localRotation strictly from captured restRot (NEVER localPosition or localScale!)
                    bone.localRotation = cur > 0.01f
                        ? restRot * Quaternion.AngleAxis(cur, chain.verifiedAxes[p])
                        : restRot;
                }
            }

            // Форма предмета задаётся на каждый кадр заново.
            contactSdf = null;
            contactWrap = FingerSet.None;
        }

        private readonly Quaternion[] _fitSaved = new Quaternion[8];

        /// <summary>
        /// Множитель сгиба пальца, при котором его фаланги касаются поверхности предмета (sdf), но не входят в неё.
        /// wrap — палец догибается до касания (до 1.5× позы); иначе только разгибается, если поза проходит сквозь предмет.
        /// </summary>
        private float FitCurlToSurface(FingerChain ch, System.Func<Vector3, float> sdf, bool wrap)
        {
            int n = ch.phalanges.Length;
            if (n == 0 || n > _fitSaved.Length) return 1f;
            for (int p = 0; p < n; p++) _fitSaved[p] = ch.phalanges[p] != null ? ch.phalanges[p].localRotation : Quaternion.identity;
            float maxAllowed = ch.isThumb ? 25f : 70f;

            float Clearance(float s)
            {
                for (int p = 0; p < n; p++)
                {
                    Transform b = ch.phalanges[p];
                    if (b == null) continue;
                    float a = Mathf.Clamp(GetPoseAngle(_currentPose, ch, p) * s, 0f, maxAllowed);
                    b.localRotation = ch.restLocalRots[p] * Quaternion.AngleAxis(a, ch.verifiedAxes[p]);
                }
                float m = float.MaxValue;
                for (int p = 0; p < n; p++)
                {
                    Transform b = ch.phalanges[p];
                    if (b == null) continue;
                    float len = ch.phalanxLengths != null && p < ch.phalanxLengths.Length ? ch.phalanxLengths[p] : 0.022f;
                    bool last = p == n - 1;
                    Vector3 end = !last && ch.phalanges[p + 1] != null ? ch.phalanges[p + 1].position : b.position + b.up * len;
                    m = Mathf.Min(m, sdf(end) - (last ? fingertipRadius : phalanxRadius) - contactSkin);
                    if (last) m = Mathf.Min(m, sdf(Vector3.Lerp(b.position, end, 0.5f)) - phalanxRadius - contactSkin);
                }
                return m;
            }

            const float sLo = 0.1f;
            float sHi = wrap ? 3f : 1f; // углы всё равно ограничены maxAllowed
            float result;
            if (Clearance(sHi) >= 0f)
            {
                result = 1f; // предмета на пути пальца нет — обычная поза
            }
            else if (Clearance(sLo) < 0f)
            {
                result = sLo; // палец утоплен даже почти разогнутым — разгибаем максимально
            }
            else
            {
                float lo = sLo, hi = sHi;
                for (int it = 0; it < 8; it++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Clearance(mid) >= 0f) lo = mid; else hi = mid;
                }
                result = lo;
            }
            if (!wrap) result = Mathf.Min(result, 1f);

            for (int p = 0; p < n; p++) if (ch.phalanges[p] != null) ch.phalanges[p].localRotation = _fitSaved[p];
            return result;
        }

        // ---------- Готовые функции расстояния для типичных предметов ----------

        /// <summary>Капсула (карандаш, ручка штекера): отрезок a-b радиуса r.</summary>
        public static float SdfCapsule(Vector3 p, Vector3 a, Vector3 b, float r)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-10f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return Vector3.Distance(p, a + ab * t) - r;
        }

        /// <summary>Ориентированный прямоугольный блок (книга): точка в локальном пространстве блока, центр, полуразмеры.</summary>
        public static float SdfBoxLocal(Vector3 pLocal, Vector3 center, Vector3 half)
        {
            Vector3 q = new Vector3(Mathf.Abs(pLocal.x - center.x) - half.x, Mathf.Abs(pLocal.y - center.y) - half.y, Mathf.Abs(pLocal.z - center.z) - half.z);
            Vector3 outside = Vector3.Max(q, Vector3.zero);
            return outside.magnitude + Mathf.Min(Mathf.Max(q.x, Mathf.Max(q.y, q.z)), 0f);
        }

        /// <summary>
        /// Мгновенно примеряет позу (без анимации), измеряет кончики большого/указательного пальцев и их основания
        /// в локальном пространстве кости кисти и возвращает пальцы как были. Нужен, чтобы точно вложить предмет в хват.
        /// </summary>
        public bool TrySamplePoseLocal(
            HandPose pose,
            out Vector3 thumbTipLocal,
            out Vector3 indexTipLocal,
            out Vector3 thumbBaseLocal,
            out Vector3 indexBaseLocal)
        {
            thumbTipLocal = indexTipLocal = thumbBaseLocal = indexBaseLocal = Vector3.zero;
            EnsureFingersInitialized();
            CaptureRestPosesOnce();
            if (handBone == null || fingers == null || fingers.Count == 0) return false;

            FingerChain thumb = null, index = null;
            for (int f = 0; f < fingers.Count; f++)
            {
                if (fingers[f] == null || fingers[f].phalanges == null || fingers[f].phalanges.Length == 0) continue;
                if (fingers[f].isThumb) thumb = fingers[f];
                else if (fingers[f].fingerName == "Index") index = fingers[f];
            }
            if (thumb == null || index == null) return false;

            // Сохраняем текущие повороты, чтобы вернуть всё без следа.
            var saved = new List<Quaternion[]>(fingers.Count);
            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain ch = fingers[f];
                var arr = new Quaternion[ch?.phalanges?.Length ?? 0];
                for (int p = 0; p < arr.Length; p++) arr[p] = ch.phalanges[p] != null ? ch.phalanges[p].localRotation : Quaternion.identity;
                saved.Add(arr);
            }

            Vector3 palmCenter = ComputePalmCenterWorld();
            Vector3 indexTipRest = ComputeIndexTipWorld();
            Vector3 defaultAxis = fingerCurlAxis.sqrMagnitude > 1e-5f ? fingerCurlAxis.normalized : Vector3.left;

            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain ch = fingers[f];
                if (ch == null || ch.phalanges == null) continue;
                Transform tipBone = ch.phalanges[ch.phalanges.Length - 1];
                float tipLen = ch.phalanxLengths != null && ch.phalanxLengths.Length > 0 ? ch.phalanxLengths[ch.phalanxLengths.Length - 1] : 0.022f;
                for (int p = 0; p < ch.phalanges.Length; p++)
                {
                    Transform bone = ch.phalanges[p];
                    if (bone == null) continue;
                    if (!ch.axisVerified[p])
                    {
                        Transform child = p + 1 < ch.phalanges.Length ? ch.phalanges[p + 1] : null;
                        float len = ch.phalanxLengths != null && p < ch.phalanxLengths.Length ? ch.phalanxLengths[p] : 0.022f;
                        ch.verifiedAxes[p] = ch.isThumb
                            ? VerifyThumbAxisTowardIndex(bone, ch.restLocalRots[p], tipBone, tipLen, indexTipRest)
                            : (p == 0 ? VerifyInwardAxis(bone, child, ch.restLocalRots[p], defaultAxis, len, palmCenter) : ch.verifiedAxes[0]);
                        ch.axisVerified[p] = true;
                    }
                    float maxAllowed = ch.isThumb ? 25f : 70f;
                    float a = Mathf.Clamp(GetPoseAngle(pose, ch, p), 0f, maxAllowed);
                    bone.localRotation = ch.restLocalRots[p] * Quaternion.AngleAxis(a, ch.verifiedAxes[p]);
                }
            }

            thumbTipLocal = handBone.InverseTransformPoint(ChainTipWorld(thumb));
            indexTipLocal = handBone.InverseTransformPoint(ChainTipWorld(index));
            // Основания: пястно-фаланговый сустав большого пальца и костяшка указательного — между ними «перепонка», на которую ложится карандаш.
            Transform thumbMcp = thumb.phalanges.Length > 1 ? thumb.phalanges[1] : thumb.phalanges[0];
            thumbBaseLocal = handBone.InverseTransformPoint(thumbMcp.position);
            indexBaseLocal = handBone.InverseTransformPoint(index.phalanges[0].position);

            for (int f = 0; f < fingers.Count; f++)
            {
                FingerChain ch = fingers[f];
                if (ch?.phalanges == null) continue;
                for (int p = 0; p < ch.phalanges.Length && p < saved[f].Length; p++)
                    if (ch.phalanges[p] != null) ch.phalanges[p].localRotation = saved[f][p];
            }
            return true;
        }

        /// <summary>
        /// Кончик пальца (подушечка) в позе pose — в локальном пространстве кости кисти. Пальцы возвращаются как были.
        /// </summary>
        public bool TrySampleFingertipLocal(HandPose pose, FingerSet finger, out Vector3 tipLocal)
        {
            tipLocal = Vector3.zero;
            if (!TrySamplePoseLocal(pose, out _, out _, out _, out _)) return false; // гарантирует проверенные оси
            FingerChain target = null;
            foreach (var ch in fingers) if (ch != null && ch.phalanges != null && ch.phalanges.Length > 0 && SetOf(ch) == finger) target = ch;
            if (target == null) return false;

            var saved = new Quaternion[target.phalanges.Length];
            for (int p = 0; p < saved.Length; p++) saved[p] = target.phalanges[p].localRotation;
            float maxAllowed = target.isThumb ? 25f : 70f;
            for (int p = 0; p < target.phalanges.Length; p++)
            {
                float a = Mathf.Clamp(GetPoseAngle(pose, target, p), 0f, maxAllowed);
                target.phalanges[p].localRotation = target.restLocalRots[p] * Quaternion.AngleAxis(a, target.verifiedAxes[p]);
            }
            tipLocal = handBone.InverseTransformPoint(ChainTipWorld(target));
            for (int p = 0; p < saved.Length; p++) target.phalanges[p].localRotation = saved[p];
            return true;
        }

        private static Vector3 ChainTipWorld(FingerChain ch)
        {
            Transform last = ch.phalanges[ch.phalanges.Length - 1];
            float len = ch.phalanxLengths != null && ch.phalanxLengths.Length > 0 ? ch.phalanxLengths[ch.phalanxLengths.Length - 1] : 0.02f;
            return last.position + last.up * len;
        }

        private static float GetPoseAngle(HandPose pose, FingerChain chain, int phalanx)
        {
            if (pose == HandPose.Idle) return 0f;

            bool isThumb = chain.isThumb;
            string name = chain.fingerName;

            switch (pose)
            {
                case HandPose.PlugPinch:
                    // Щепоть за ручку штекера: большой и указательный (средний подпирает), безымянный и мизинец поджаты.
                    if (isThumb) return phalanx == 0 ? 6f : (phalanx == 1 ? 20f : 18f);
                    if (name == "Index") return phalanx == 0 ? 30f : (phalanx == 1 ? 32f : 22f);
                    if (name == "Middle") return phalanx == 0 ? 40f : (phalanx == 1 ? 44f : 32f);
                    if (name == "Ring") return phalanx == 0 ? 58f : (phalanx == 1 ? 60f : 48f);
                    return phalanx == 0 ? 62f : (phalanx == 1 ? 64f : 52f);

                case HandPose.BookHold:
                    // Книга: большой палец прямой — лежит на странице, остальные мягко обхватывают обложку сзади.
                    // Базовый изгиб небольшой: подгонка по поверхности догибает пальцы ровно до касания обложки.
                    if (isThumb) return phalanx == 0 ? 8f : (phalanx == 1 ? 10f : 8f);
                    if (name == "Index") return phalanx == 0 ? 10f : (phalanx == 1 ? 12f : 8f);
                    if (name == "Middle") return phalanx == 0 ? 12f : (phalanx == 1 ? 12f : 8f);
                    if (name == "Ring") return phalanx == 0 ? 14f : (phalanx == 1 ? 12f : 8f);
                    return phalanx == 0 ? 16f : (phalanx == 1 ? 12f : 8f);

                case HandPose.Point:
                    // Указательный вытянут (касается строки), остальные поджаты, большой прижат сбоку.
                    if (isThumb) return phalanx == 0 ? 10f : (phalanx == 1 ? 22f : 20f);
                    if (name == "Index") return phalanx == 0 ? 6f : (phalanx == 1 ? 6f : 4f);
                    if (name == "Middle") return phalanx == 0 ? 58f : (phalanx == 1 ? 62f : 50f);
                    if (name == "Ring") return phalanx == 0 ? 62f : (phalanx == 1 ? 66f : 54f);
                    return phalanx == 0 ? 64f : (phalanx == 1 ? 66f : 54f);

                case HandPose.RadioKnob:
                    // Soft fingertip grip on radio dial
                    if (isThumb) return phalanx == 0 ? 3f : (phalanx == 1 ? 14f : 16f);
                    if (name == "Index" || name == "Middle") return phalanx == 0 ? 28f : (phalanx == 1 ? 32f : 26f);
                    return phalanx == 0 ? 32f : (phalanx == 1 ? 34f : 26f);

                case HandPose.LetterPinch:
                    // Clean paper-edge pinch
                    if (isThumb) return phalanx == 0 ? 4f : (phalanx == 1 ? 16f : 18f);
                    if (name == "Index") return phalanx == 0 ? 32f : (phalanx == 1 ? 34f : 26f);
                    if (name == "Middle") return phalanx == 0 ? 45f : (phalanx == 1 ? 48f : 38f);
                    return phalanx == 0 ? 52f : (phalanx == 1 ? 54f : 44f);

                case HandPose.PencilWrite:
                    // Natural tripod writing grip: gentle thumb opposition (Thumb1 <= 5 deg, Thumb2/3 18-22 deg)
                    if (isThumb) return phalanx == 0 ? 5f : (phalanx == 1 ? 18f : 22f);
                    if (name == "Index") return phalanx == 0 ? 38f : (phalanx == 1 ? 30f : 24f);
                    if (name == "Middle") return phalanx == 0 ? 40f : (phalanx == 1 ? 34f : 26f);
                    if (name == "Ring") return phalanx == 0 ? 58f : (phalanx == 1 ? 60f : 50f);
                    return phalanx == 0 ? 62f : (phalanx == 1 ? 64f : 52f);

                default:
                    return 0f;
            }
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
