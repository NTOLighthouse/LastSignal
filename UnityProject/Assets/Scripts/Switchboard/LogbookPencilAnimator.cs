using System;
using System.Collections;
using UnityEngine;

namespace LastSignal.SwitchboardSystem
{
    /// <summary>
    /// Аниматор карандаша журнала (Logbook_Pencil.001):
    /// плавно поднимает карандаш со стола по дуге Безье, касается кончиком грифеля точно по кривой
    /// поверхности правой страницы (без проваливания под книгу/стол), выводит мягкие рукописные штрихи
    /// синхронно с проявлением текста и звуком графита, затем аккуратно кладёт карандаш обратно на стол.
    /// </summary>
    [DefaultExecutionOrder(0)]
    public sealed class LogbookPencilAnimator : MonoBehaviour
    {
        // Точный замеренный профиль кривизны Logbook_Page_Right.001 (y = 0.0020 .. 0.1560 -> z поверхности).
        private static readonly float[] PageCurveZ =
        {
            0.00740f, 0.01012f, 0.01276f, 0.01527f, 0.01762f,
            0.01978f, 0.02170f, 0.02336f, 0.02472f, 0.02578f,
            0.02651f, 0.02691f, 0.02697f, 0.02669f, 0.02609f,
            0.02517f, 0.02396f
        };

        [Header("Геометрия карандаша")]
        [Tooltip("Локальное смещение острого кончика грифеля (для Logbook_Pencil.001 это -X = -0.081 м).")]
        [SerializeField] private Vector3 localTipOffset = new Vector3(-0.081f, 0f, 0f);
        [Tooltip("Минимальный зазор кончика грифеля над поверхностью страницы, чтобы исключить клиппинг.")]
        [SerializeField, Min(0f)] private float surfaceClearanceMeters = 0.0018f;

        [Header("Плавная хореография письма (12 принципов анимации)")]
        [SerializeField, Min(0.15f)] private float liftDuration = 0.48f;
        [SerializeField, Min(0.15f)] private float returnDuration = 0.52f;
        [SerializeField, Min(0.02f)] private float transitArcHeight = 0.085f;
        [SerializeField, Range(25f, 70f)] private float writingTiltDegrees = 44f;
        [SerializeField, Range(0f, 0.006f)] private float cursiveAmplitudeVertical = 0.0026f;
        [SerializeField, Range(0f, 0.004f)] private float cursiveAmplitudeHorizontal = 0.0016f;
        [SerializeField, Range(4f, 22f)] private float cursiveFrequency = 13.5f;

        [Header("Почерк (процедурные слова и буквы)")]
        [Tooltip("Высота строчной буквы (локальные метры страницы).")]
        [SerializeField, Range(0.001f, 0.008f)] private float letterHeight = 0.0034f;
        [Tooltip("Доля букв с выносными элементами (б, д, у, р...).")]
        [SerializeField, Range(0f, 0.6f)] private float ascenderChance = 0.22f;
        [SerializeField, Range(2, 9)] private int minLettersPerWord = 3;
        [SerializeField, Range(3, 12)] private int maxLettersPerWord = 7;
        [Tooltip("Подъём грифеля над бумагой при переходе к следующему слову.")]
        [SerializeField, Range(0.001f, 0.01f)] private float wordLiftHeight = 0.0035f;

        [Header("Захват / отпускание карандаша рукой")]
        [Tooltip("Минимум времени, пока рука тянется к лежащему карандашу.")]
        [SerializeField, Range(0f, 0.8f)] private float graspReachDelay = 0.30f;
        [Tooltip("Максимум ожидания руки — дальше карандаш поднимается в любом случае.")]
        [SerializeField, Range(0.2f, 2f)] private float graspReachTimeout = 1.1f;
        [Tooltip("Пальцы смыкаются на карандаше перед подъёмом.")]
        [SerializeField, Range(0f, 0.4f)] private float graspSettleTime = 0.12f;
        [Tooltip("Рука ещё держит положенный карандаш, затем отпускает.")]
        [SerializeField, Range(0f, 0.5f)] private float releaseHoldDelay = 0.16f;

        [Header("Звук карандаша по бумаге")]
        [SerializeField] private AudioSource pencilAudioSource;
        [SerializeField] private AudioClip customWritingClip;
        [SerializeField] private AudioClip customShortTickClip;
        [SerializeField, Range(0f, 1f)] private float writingVolume = 0.55f;
        [SerializeField, Range(0f, 1f)] private float shortTickVolume = 0.4f;

        private Vector3 _restWorldPosition;
        private Quaternion _restWorldRotation;
        private bool _restCaptured;

        private Coroutine _activeRoutine;
        private AudioClip _proceduralWritingClip;
        private AudioClip _proceduralShortClip;

        public enum WritingPhase { None, Reaching, Grasping, Lifting, Writing, Returning, Releasing }

        /// <summary>Рука должна держать карандаш (включая фазу дотягивания до лежащего карандаша).</summary>
        public bool IsWriting { get; private set; }
        public WritingPhase Phase { get; private set; }
        /// <summary>Прогресс текущей фазы 0..1.</summary>
        public float PhaseProgress01 { get; private set; }
        /// <summary>0..1 — грифель прижат к бумаге (0 при отрыве между словами).</summary>
        public float TipContact01 { get; private set; }
        /// <summary>Локальная точка острия грифеля (в пространстве карандаша).</summary>
        public Vector3 LocalTipOffset => localTipOffset;
        public Vector3 RestWorldPosition { get { CaptureRestPoseIfNeeded(); return _restWorldPosition; } }
        public Quaternion RestWorldRotation { get { CaptureRestPoseIfNeeded(); return _restWorldRotation; } }

        /// <summary>
        /// Контроллер рук сообщает, что кисть действительно обхватила лежащий карандаш.
        /// Пока false — карандаш лежит (не взлетает сам по себе навстречу руке).
        /// </summary>
        public System.Func<bool> GraspReady;

        private struct StrokeSeg
        {
            public bool isGap;
            public float y0, y1;      // вдоль строки (локальный Y страницы)
            public float height;      // высота петли
            public float loops;       // количество петель в букве
            public float weight;      // доля времени
        }

        private readonly System.Collections.Generic.List<StrokeSeg> _segs = new System.Collections.Generic.List<StrokeSeg>();
        private float _segWeightTotal;

        private void Awake()
        {
            EnsureAudioSource();
        }

        private void Start()
        {
            CaptureRestPoseIfNeeded();
        }

        private void OnDestroy()
        {
            DestroyProceduralClip(ref _proceduralWritingClip);
            DestroyProceduralClip(ref _proceduralShortClip);
        }

        /// <summary>
        /// Возвращает точную локальную Z-координату изогнутой поверхности страницы журнала по локальной Y (0.002..0.156).
        /// </summary>
        public static float SampleCurvedPageSurfaceZ(float localYAbs)
        {
            float t = Mathf.InverseLerp(0.0020f, 0.1560f, Mathf.Abs(localYAbs));
            float scaled = t * (PageCurveZ.Length - 1);
            int idx0 = Mathf.Clamp(Mathf.FloorToInt(scaled), 0, PageCurveZ.Length - 1);
            int idx1 = Mathf.Clamp(idx0 + 1, 0, PageCurveZ.Length - 1);
            float frac = scaled - idx0;
            return Mathf.Lerp(PageCurveZ[idx0], PageCurveZ[idx1], frac);
        }

        public void PlayShortScratchSound()
        {
            EnsureAudioSource();
            if (pencilAudioSource == null)
            {
                return;
            }

            AudioClip clip = customShortTickClip != null
                ? customShortTickClip
                : (_proceduralShortClip ??= CreatePencilScratchClip("Pencil_ShortTick", 0.22f, 2, 1945));

            pencilAudioSource.PlayOneShot(clip, shortTickVolume);
        }

        public void PlayWriteAnimation(
            Transform pageTransform,
            Vector3 localStartOnPage,
            Vector3 localEndOnPage,
            float writeDurationSeconds,
            Action<float> onWriteProgress = null,
            Action onCompleted = null)
        {
            if (pageTransform == null)
            {
                onWriteProgress?.Invoke(1f);
                onCompleted?.Invoke();
                return;
            }

            CaptureRestPoseIfNeeded();

            if (_activeRoutine != null)
            {
                StopCoroutine(_activeRoutine);
                _activeRoutine = null;
                TipContact01 = 0f;
            }

            _activeRoutine = StartCoroutine(WriteRoutine(
                pageTransform,
                localStartOnPage,
                localEndOnPage,
                Mathf.Max(0.6f, writeDurationSeconds),
                onWriteProgress,
                onCompleted));
        }

        private IEnumerator WriteRoutine(
            Transform pageTransform,
            Vector3 localStart,
            Vector3 localEnd,
            float writeDuration,
            Action<float> onWriteProgress,
            Action onCompleted)
        {
            IsWriting = true;
            TipContact01 = 0f;
            BuildHandwriting(localStart, localEnd);

            // Фаза 0: карандаш лежит, рука тянется к нему. Карандаш НЕ двигается, пока кисть его не обхватит.
            Phase = WritingPhase.Reaching;
            float elapsed = 0f;
            while (true)
            {
                elapsed += Time.unscaledDeltaTime;
                PhaseProgress01 = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, graspReachTimeout));
                bool ready = GraspReady == null || GraspReady();
                if ((elapsed >= graspReachDelay && ready) || elapsed >= graspReachTimeout) break;
                yield return null;
            }

            // Фаза 0.5: пальцы смыкаются на карандаше (он ещё лежит).
            Phase = WritingPhase.Grasping;
            elapsed = 0f;
            while (elapsed < graspSettleTime)
            {
                elapsed += Time.unscaledDeltaTime;
                PhaseProgress01 = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, graspSettleTime));
                yield return null;
            }

            Vector3 startPos = transform.position;
            Quaternion startRot = transform.rotation;

            // Фаза 1: Плавный подъём карандаша со стола по дуге Безье к началу строки.
            Phase = WritingPhase.Lifting;
            elapsed = 0f;
            while (elapsed < liftDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                PhaseProgress01 = Mathf.Clamp01(elapsed / liftDuration);
                float p = SmootherStep(elapsed / liftDuration);

                Vector3 startPointOnSurface = ClampLocalPointToSurface(localStart);
                ComputePencilPoseOnPage(pageTransform, startPointOnSurface, 0f, 0f, out Vector3 targetPos, out Quaternion targetRot);

                Vector3 liftUpDir = (Vector3.up + pageTransform.forward).normalized;
                Vector3 ctrl = Vector3.Lerp(startPos, targetPos, 0.52f) + liftUpDir * transitArcHeight;
                transform.position = EvalQuadraticBezier(startPos, ctrl, targetPos, p);
                transform.rotation = Quaternion.Slerp(startRot, targetRot, p);
                yield return null;
            }

            // Фаза 2: Плавное рукописное ведение грифеля по кривой поверхности страницы.
            PlayWritingScratchSound(writeDuration);

            Phase = WritingPhase.Writing;
            elapsed = 0f;
            while (elapsed < writeDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                float uRaw = Mathf.Clamp01(elapsed / writeDuration);
                PhaseProgress01 = uRaw;

                // Мягкое нарастание и затухание рукописных колебаний у начала и конца строки (без рывков).
                float strokeEnv = Mathf.Clamp01(uRaw * 7f) * Mathf.Clamp01((1f - uRaw) * 7f);

                EvaluateHandwriting(uRaw, localStart, out Vector3 localPt, out float contact);
                // Небольшой «дрожащий» остаток старой синусоиды — живость руки.
                localPt.x += Mathf.Sin(elapsed * cursiveFrequency) * cursiveAmplitudeVertical * 0.15f * strokeEnv;
                localPt.y += Mathf.Cos(elapsed * cursiveFrequency * 0.72f) * cursiveAmplitudeHorizontal * 0.15f * strokeEnv;

                float liftZ = localPt.z;
                localPt = ClampLocalPointToSurface(localPt);
                localPt.z += liftZ;

                // Лёгкий подъём острия в самые последние 8% (естественный отрыв руки от бумаги).
                float liftOff = Mathf.InverseLerp(0.92f, 1.0f, uRaw) * 0.008f;
                localPt.z += liftOff;
                TipContact01 = contact * (1f - Mathf.InverseLerp(0.92f, 1.0f, uRaw));

                ComputePencilPoseOnPage(pageTransform, localPt, elapsed, strokeEnv, out Vector3 penPos, out Quaternion penRot);
                transform.position = penPos;
                transform.rotation = penRot;

                onWriteProgress?.Invoke(uRaw);
                yield return null;
            }

            onWriteProgress?.Invoke(1f);
            TipContact01 = 0f;
            Phase = WritingPhase.Returning;

            // Фаза 3: Плавный возврат карандаша по дуге Безье на исходное место на столе.
            Vector3 leavePos = transform.position;
            Quaternion leaveRot = transform.rotation;
            elapsed = 0f;
            while (elapsed < returnDuration)
            {
                elapsed += Time.unscaledDeltaTime;
                PhaseProgress01 = Mathf.Clamp01(elapsed / returnDuration);
                float p = SmootherStep(elapsed / returnDuration);

                Vector3 ctrl = Vector3.Lerp(leavePos, _restWorldPosition, 0.45f) + Vector3.up * transitArcHeight;
                transform.position = EvalQuadraticBezier(leavePos, ctrl, _restWorldPosition, p);
                transform.rotation = Quaternion.Slerp(leaveRot, _restWorldRotation, p);
                yield return null;
            }

            transform.position = _restWorldPosition;
            transform.rotation = _restWorldRotation;

            // Рука ещё мгновение держит положенный карандаш, затем отпускает.
            Phase = WritingPhase.Releasing;
            elapsed = 0f;
            while (elapsed < releaseHoldDelay)
            {
                elapsed += Time.unscaledDeltaTime;
                PhaseProgress01 = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, releaseHoldDelay));
                transform.SetPositionAndRotation(_restWorldPosition, _restWorldRotation);
                yield return null;
            }

            Phase = WritingPhase.None;
            PhaseProgress01 = 0f;
            IsWriting = false;
            _activeRoutine = null;
            onCompleted?.Invoke();
        }

        /// <summary>
        /// Раскладывает строку на слова и буквы: у каждой буквы своя высота и число петель, между словами — отрыв грифеля.
        /// </summary>
        private void BuildHandwriting(Vector3 localStart, Vector3 localEnd)
        {
            _segs.Clear();
            _segWeightTotal = 0f;

            float lineLen = localEnd.y - localStart.y;
            if (Mathf.Abs(lineLen) < 1e-4f)
            {
                return;
            }

            var rng = new System.Random(Mathf.RoundToInt(Time.realtimeSinceStartup * 1000f));
            int minL = Mathf.Min(minLettersPerWord, maxLettersPerWord);
            int maxL = Mathf.Max(minLettersPerWord, maxLettersPerWord);

            // Сначала набираем слова в «единицах букв», потом масштабируем на длину строки.
            var words = new System.Collections.Generic.List<int>();
            float units = 0f;
            const float gapUnits = 1.4f;
            float targetUnits = Mathf.Max(4f, Mathf.Abs(lineLen) / Mathf.Max(0.0015f, letterHeight * 1.15f));
            while (units < targetUnits || words.Count == 0)
            {
                int n = rng.Next(minL, maxL + 1);
                words.Add(n);
                units += n + gapUnits;
            }
            units -= gapUnits;

            float unit = lineLen / units;
            float y = localStart.y;
            for (int w = 0; w < words.Count; w++)
            {
                for (int l = 0; l < words[w]; l++)
                {
                    float widthJitter = 0.8f + (float)rng.NextDouble() * 0.45f;
                    bool tall = rng.NextDouble() < ascenderChance;
                    var seg = new StrokeSeg
                    {
                        isGap = false,
                        y0 = y,
                        y1 = y + unit * widthJitter,
                        height = letterHeight * (tall ? 1.9f : 0.85f + (float)rng.NextDouble() * 0.3f) * (tall && rng.NextDouble() < 0.4 ? -1f : 1f),
                        loops = rng.NextDouble() < 0.3 ? 2f : 1f,
                        weight = widthJitter
                    };
                    _segs.Add(seg);
                    _segWeightTotal += seg.weight;
                    y = seg.y1;
                }

                if (w < words.Count - 1)
                {
                    var gap = new StrokeSeg { isGap = true, y0 = y, y1 = y + unit * gapUnits, weight = 0.55f };
                    _segs.Add(gap);
                    _segWeightTotal += gap.weight;
                    y = gap.y1;
                }
            }

            // Поджимаем последний сегмент точно в конец строки.
            if (_segs.Count > 0)
            {
                var last = _segs[_segs.Count - 1];
                last.y1 = localEnd.y;
                _segs[_segs.Count - 1] = last;
            }
        }

        /// <summary>
        /// tip — точка грифеля на странице (z = подъём над поверхностью при отрыве между словами).
        /// </summary>
        private void EvaluateHandwriting(float u, Vector3 localStart, out Vector3 tip, out float contact)
        {
            tip = localStart;
            contact = 1f;
            if (_segs.Count == 0 || _segWeightTotal <= 0f)
            {
                return;
            }

            float wPos = Mathf.Clamp01(u) * _segWeightTotal;
            int i = 0;
            while (i < _segs.Count - 1 && wPos > _segs[i].weight)
            {
                wPos -= _segs[i].weight;
                i++;
            }

            StrokeSeg s = _segs[i];
            float t = Mathf.Clamp01(wPos / Mathf.Max(1e-5f, s.weight));
            float baseX = localStart.x;

            if (s.isGap)
            {
                // Отрыв: грифель поднимается дугой и быстро переносится к следующему слову.
                float e = SmootherStep(t);
                tip = new Vector3(baseX, Mathf.Lerp(s.y0, s.y1, e), Mathf.Sin(t * Mathf.PI) * wordLiftHeight);
                contact = 1f - Mathf.Sin(t * Mathf.PI);
            }
            else
            {
                // Курсивная петля: продвижение вдоль строки с откатом назад на вершине петли.
                float ang = t * Mathf.PI * 2f * s.loops;
                float width = s.y1 - s.y0;
                float along = Mathf.Lerp(s.y0, s.y1, t) - Mathf.Sin(ang) * width * 0.28f;
                float up = (1f - Mathf.Cos(ang)) * 0.5f * s.height;
                tip = new Vector3(baseX + up, along, 0f);
                contact = 1f;
            }
        }

        private Vector3 ClampLocalPointToSurface(Vector3 localPointOnPage)
        {
            localPointOnPage.z = SampleCurvedPageSurfaceZ(localPointOnPage.y) + surfaceClearanceMeters;
            return localPointOnPage;
        }

        private void ComputePencilPoseOnPage(
            Transform pageTransform,
            Vector3 localTipOnPage,
            float scribbleTime,
            float strokeEnv,
            out Vector3 worldPos,
            out Quaternion worldRot)
        {
            // Для Logbook_Page_Right.001:
            // +forward = нормаль страницы наружу (вверх от бумаги),
            // +up      = слева направо по строке (от корешка к правому краю),
            // +right   = снизу вверх вдоль страницы.
            Vector3 tipWorld = pageTransform.TransformPoint(localTipOnPage);
            Vector3 pageNormal = pageTransform.forward.normalized;
            Vector3 pageRight = pageTransform.up.normalized;
            Vector3 pageDown = -pageTransform.right.normalized;

            // Вектор от острия (-X) к ластику (+X): вверх от бумаги под углом writingTiltDegrees и вправо-вниз (как в правой руке).
            float tiltRad = writingTiltDegrees * Mathf.Deg2Rad;
            float sway = Mathf.Sin(scribbleTime * 8.5f) * 0.035f * strokeEnv;
            Vector3 sideDir = (pageRight * 0.68f + pageDown * 0.73f).normalized;
            Vector3 pencilAxis = (pageNormal * Mathf.Sin(tiltRad) + sideDir * Mathf.Cos(tiltRad) + pageRight * sway).normalized;

            // В левосторонней СК Unity: Quaternion.LookRotation(fwd, up) задаёт local +X = Cross(up, fwd).
            // Берём orthoUp = Cross(pageNormal, pencilAxis) и orthoFwd = Cross(pencilAxis, orthoUp).
            // Тогда Cross(orthoUp, orthoFwd) == +pencilAxis -> кончик (-X) точно направлен в бумагу, тело (+X) строго над бумагой!
            Vector3 orthoUp = Vector3.Cross(pageNormal, pencilAxis);
            if (orthoUp.sqrMagnitude < 0.0001f)
            {
                orthoUp = pageRight;
            }
            orthoUp.Normalize();
            Vector3 orthoFwd = Vector3.Cross(pencilAxis, orthoUp).normalized;

            worldRot = Quaternion.LookRotation(orthoFwd, orthoUp);

            // Ставим центр карандаша так, чтобы острый кончик localTipOffset (-0.081, 0, 0) оказался точно в tipWorld.
            worldPos = tipWorld - (worldRot * localTipOffset);
        }

        private void PlayWritingScratchSound(float duration)
        {
            EnsureAudioSource();
            if (pencilAudioSource == null)
            {
                return;
            }

            if (customWritingClip != null)
            {
                pencilAudioSource.PlayOneShot(customWritingClip, writingVolume);
                return;
            }

            if (_proceduralWritingClip == null)
            {
                _proceduralWritingClip = CreatePencilScratchClip("Pencil_Writing", 1.35f, 8, 1943);
            }

            pencilAudioSource.pitch = Mathf.Clamp(1.35f / Mathf.Max(0.4f, duration), 0.75f, 1.35f);
            pencilAudioSource.PlayOneShot(_proceduralWritingClip, writingVolume);
        }

        private void EnsureAudioSource()
        {
            if (pencilAudioSource == null) pencilAudioSource = GetComponent<AudioSource>();
            if (pencilAudioSource == null) pencilAudioSource = gameObject.AddComponent<AudioSource>();

            pencilAudioSource.playOnAwake = false;
            pencilAudioSource.loop = false;
            pencilAudioSource.spatialBlend = 0.35f;
        }

        private void CaptureRestPoseIfNeeded()
        {
            if (_restCaptured) return;
            _restWorldPosition = transform.position;
            _restWorldRotation = transform.rotation;
            _restCaptured = true;
        }

        private static AudioClip CreatePencilScratchClip(string clipName, float durationSec, int strokes, int seed)
        {
            const int sampleRate = 44100;
            int totalSamples = Mathf.Max(512, Mathf.RoundToInt(sampleRate * durationSec));
            float[] buffer = new float[totalSamples];

            var rng = new System.Random(seed);
            float stepSec = durationSec / Mathf.Max(1, strokes);

            for (int s = 0; s < strokes; s++)
            {
                float startSec = s * stepSec;
                float strokeDur = stepSec * 0.74f;
                int startSample = Mathf.RoundToInt(startSec * sampleRate);
                int strokeSamples = Mathf.RoundToInt(strokeDur * sampleRate);

                float fcStart = 2850f + (s % 3) * 420f;
                float fcEnd = 4150f;
                float q = 3.0f;

                float y1 = 0f, y2 = 0f, x1 = 0f, x2 = 0f;
                for (int i = 0; i < strokeSamples && (startSample + i) < totalSamples; i++)
                {
                    float u = i / (float)Mathf.Max(1, strokeSamples);
                    float fc = Mathf.Lerp(fcStart, fcEnd, u);
                    float w0 = 2f * Mathf.PI * fc / sampleRate;
                    float alpha = Mathf.Sin(w0) / (2f * q);
                    float cosW0 = Mathf.Cos(w0);

                    float b0 = alpha;
                    float b2 = -alpha;
                    float a0 = 1f + alpha;
                    float a1 = -2f * cosW0;
                    float a2 = 1f - alpha;

                    float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                    float y = (b0 * white + b2 * x2 - a1 * y1 - a2 * y2) / a0;
                    x2 = x1; x1 = white;
                    y2 = y1; y1 = y;

                    float env = u < 0.22f
                        ? (u / 0.22f)
                        : Mathf.Pow(1f - (u - 0.22f) / 0.78f, 1.8f);
                    float grain = 0.75f + 0.25f * Mathf.Sin(u * Mathf.PI * 10f);

                    buffer[startSample + i] += y * env * grain * 1.15f;
                }
            }

            for (int i = 0; i < totalSamples; i++)
            {
                buffer[i] = Mathf.Clamp(buffer[i], -0.95f, 0.95f);
            }

            AudioClip clip = AudioClip.Create(clipName, totalSamples, 1, sampleRate, false);
            clip.SetData(buffer, 0);
            return clip;
        }

        private static Vector3 EvalQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float inv = 1f - t;
            return inv * inv * p0 + 2f * inv * t * p1 + t * t * p2;
        }

        private static float SmootherStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private static void DestroyProceduralClip(ref AudioClip clip)
        {
            if (clip == null) return;
            if (Application.isPlaying) Destroy(clip);
            else DestroyImmediate(clip);
            clip = null;
        }
    }
}
