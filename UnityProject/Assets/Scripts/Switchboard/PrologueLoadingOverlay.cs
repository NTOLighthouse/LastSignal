using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LastSignal.SwitchboardSystem
{
    /// <summary>
    /// Экран-заставка с письмом и фоновой загрузкой SampleScene в стиле Metro 2033.
    /// - При старте MainMenu.unity строго скрыт (alpha = 0, blocksRaycasts = false, interactable = false).
    /// - Полностью проходится мышью (ЛКМ в любую точку экрана); Space / Enter — дублёры.
    /// - Параллельно загружает целевую сцену через SceneManager.LoadSceneAsync с allowSceneActivation = false.
    /// </summary>
    public sealed class PrologueLoadingOverlay : MonoBehaviour
    {
        [Header("Фон и оформление")]
        [SerializeField] private Texture2D prologueArt;
        [SerializeField] private string resourcesArtPath = "UI/PrologueBg";
        [SerializeField, Min(0.1f)] private float fadeInDuration = 0.7f;
        [SerializeField, Min(0.1f)] private float fadeOutDuration = 0.5f;
        [SerializeField, Min(0.1f)] private float inputLockDuration = 1.0f;

        [Header("Текст письма (редактируется в Inspector)")]
        [SerializeField] private string headerTitle = "НОЧЬ ПЕРВАЯ • УЗЕЛ СВЯЗИ «МАЯК»";
        [TextArea(6, 14)]
        [SerializeField] private string prologueText =
            "Крутояр, декабрь. Третью неделю за стенами только метель и помехи.\n\n" +
            "После аварии на магистрали старый почтовый подвал остался единственным живым узлом на десятки километров. " +
            "Сменщик так и не пришёл — значит, до рассвета на линии снова я.\n\n" +
            "В журнале позывные, на столе пара шнуров, в наушниках — холодный шум эфира. " +
            "Кто-то обязательно выйдет на связь. Главное — не ошибиться, кого соединять.";

        [SerializeField, Min(5f)] private float charsPerSecond = 34f;
        [SerializeField] private string nodeCaption = "УЗЕЛ «МАЯК» • КРУТОЯР";
        [SerializeField] private string loadingStatusText = "ПОДКЛЮЧЕНИЕ ЛИНИИ...";
        [SerializeField] private string readyPromptText = "НАЖМИТЕ ЛКМ ИЛИ ПРОБЕЛ, ЧТОБЫ НАЧАТЬ СМЕНУ";

        [Header("Озвучка и звук эфира")]
        [SerializeField] private AudioClip prologueVoiceClip;
        [SerializeField] private string resourcesVoicePath = "Voice/prologue_letter";
        [SerializeField, Range(0f, 1f)] private float voiceVolume = 0.90f;
        [SerializeField, Range(0f, 0.3f)] private float radioStaticVolume = 0.055f;
        [SerializeField, Range(0f, 0.3f)] private float typewriterTickVolume = 0.06f;

        private Canvas _canvas;
        private CanvasGroup _rootGroup;
        private RawImage _artImage;
        private RectTransform _artRect;
        private TextMeshProUGUI _bodyTmp;
        private TextMeshProUGUI _statusTmp;
        private Image _amberDot;
        private Image _finalBlackCurtain;

        private Texture2D _leftGradTex;
        private Texture2D _bottomAmberTex;
        private AudioSource _voiceSource;
        private AudioSource _staticSource;
        private AudioSource _tickSource;
        private AudioClip _proceduralStaticClip;
        private AudioClip _proceduralTickClip;

        private AsyncOperation _loadOp;
        private bool _isRunning;
        private bool _isFinishing;
        private bool _typingCompleted;
        private float _elapsedSinceOpen;
        private Coroutine _typingCoroutine;

        private static readonly Color BaseBlack = new Color(0.027f, 0.024f, 0.020f, 1f);     // #070605
        private static readonly Color AmberColor = new Color(0.898f, 0.604f, 0.220f, 1f);    // #E59A38
        private static readonly Color LetterTextColor = new Color(0.910f, 0.871f, 0.784f, 1f); // #E8DEC8
        private static readonly Color MutedLineColor = new Color(0.55f, 0.52f, 0.46f, 0.42f);

        private void Awake()
        {
            BuildOverlayHierarchy();
            SetHiddenImmediate();
        }

        private void OnDestroy()
        {
            if (_leftGradTex != null) Destroy(_leftGradTex);
            if (_bottomAmberTex != null) Destroy(_bottomAmberTex);
            if (_proceduralStaticClip != null) Destroy(_proceduralStaticClip);
            if (_proceduralTickClip != null) Destroy(_proceduralTickClip);
        }

        /// <summary>
        /// Запускает экран-заставку с письмом и фоновой загрузкой целевой сцены.
        /// </summary>
        public void BeginPrologue(string targetSceneName)
        {
            if (_isRunning)
            {
                return;
            }

            if (_canvas == null)
            {
                BuildOverlayHierarchy();
            }

            _isRunning = true;
            _isFinishing = false;
            _typingCompleted = false;
            _elapsedSinceOpen = 0f;

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            ResolvePrologueTexture();
            _canvas.gameObject.SetActive(true);
            _rootGroup.alpha = 0f;
            _rootGroup.blocksRaycasts = true;
            _rootGroup.interactable = true;

            if (_finalBlackCurtain != null)
            {
                _finalBlackCurtain.gameObject.SetActive(false);
                _finalBlackCurtain.color = new Color(0f, 0f, 0f, 0f);
            }

            if (_bodyTmp != null)
            {
                _bodyTmp.text = string.Empty;
            }

            if (_statusTmp != null)
            {
                _statusTmp.text = loadingStatusText;
                _statusTmp.color = new Color(0.76f, 0.72f, 0.64f, 0.75f);
            }

            StartPrologueAudio();

            if (!string.IsNullOrEmpty(targetSceneName))
            {
                _loadOp = SceneManager.LoadSceneAsync(targetSceneName);
                if (_loadOp != null)
                {
                    _loadOp.allowSceneActivation = false;
                }
            }

            StartCoroutine(FadeInAndRunRoutine());
        }

        private void Update()
        {
            if (!_isRunning || _isFinishing)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _elapsedSinceOpen += dt;

            // Ken Burns: мягкий наезд фона 1.00 -> 1.05 за 18 секунд
            if (_artRect != null)
            {
                float kb = Mathf.Clamp01(_elapsedSinceOpen / 18f);
                float scale = Mathf.Lerp(1.00f, 1.05f, kb);
                _artRect.localScale = new Vector3(scale, scale, 1f);
            }

            // Мягкая пульсация янтарной точки узла «Маяк»
            if (_amberDot != null)
            {
                float pulse = 0.75f + 0.25f * Mathf.Sin(_elapsedSinceOpen * 3.0f);
                _amberDot.color = new Color(AmberColor.r, AmberColor.g, AmberColor.b, pulse);
            }

            // Индикатор готовности сцены в правом нижнем углу
            bool sceneReady = _loadOp == null || _loadOp.progress >= 0.9f;
            if (_statusTmp != null)
            {
                if (sceneReady)
                {
                    _statusTmp.text = readyPromptText;
                    float promptPulse = 0.65f + 0.35f * (0.5f + 0.5f * Mathf.Sin(_elapsedSinceOpen * 2.8f));
                    _statusTmp.color = new Color(AmberColor.r, AmberColor.g, AmberColor.b, promptPulse);
                }
                else
                {
                    _statusTmp.text = loadingStatusText;
                    _statusTmp.color = new Color(0.76f, 0.72f, 0.64f, 0.75f);
                }
            }

            // Защита от случайного даблклика первую 1.0с
            if (_elapsedSinceOpen < inputLockDuration)
            {
                return;
            }

            if (WasContinueInputPressed())
            {
                if (!_typingCompleted)
                {
                    CompleteTypingImmediately();
                }
                else if (sceneReady)
                {
                    StartCoroutine(FinishAndActivateSceneRoutine());
                }
            }
        }

        private IEnumerator FadeInAndRunRoutine()
        {
            float elapsed = 0f;
            float dur = Mathf.Max(0.1f, fadeInDuration);
            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                _rootGroup.alpha = Mathf.Clamp01(elapsed / dur);
                yield return null;
            }
            _rootGroup.alpha = 1f;

            _typingCoroutine = StartCoroutine(TypewriterRoutine());
        }

        private IEnumerator TypewriterRoutine()
        {
            if (_bodyTmp == null)
            {
                _typingCompleted = true;
                yield break;
            }

            string full = prologueText ?? string.Empty;
            int total = full.Length;
            float charDelay = 1f / Mathf.Max(5f, charsPerSecond);
            float accum = 0f;
            int shown = 0;
            int tickCounter = 0;

            while (shown < total)
            {
                accum += Time.unscaledDeltaTime;
                while (accum >= charDelay && shown < total)
                {
                    accum -= charDelay;
                    shown++;
                    char c = full[shown - 1];
                    if (!char.IsWhiteSpace(c))
                    {
                        tickCounter++;
                        if (tickCounter % 3 == 0)
                        {
                            PlaySoftTypewriterTick();
                        }
                    }
                }

                _bodyTmp.text = full.Substring(0, shown);
                yield return null;
            }

            _bodyTmp.text = full;
            _typingCompleted = true;
            _typingCoroutine = null;
        }

        private void CompleteTypingImmediately()
        {
            if (_typingCoroutine != null)
            {
                StopCoroutine(_typingCoroutine);
                _typingCoroutine = null;
            }

            if (_bodyTmp != null)
            {
                _bodyTmp.text = prologueText ?? string.Empty;
            }

            _typingCompleted = true;
        }

        private IEnumerator FinishAndActivateSceneRoutine()
        {
            if (_isFinishing)
            {
                yield break;
            }

            _isFinishing = true;

            if (_finalBlackCurtain != null)
            {
                _finalBlackCurtain.gameObject.SetActive(true);
                _finalBlackCurtain.color = new Color(0f, 0f, 0f, 0f);
            }

            float startVoiceVol = _voiceSource != null ? _voiceSource.volume : 0f;
            float startStaticVol = _staticSource != null ? _staticSource.volume : 0f;
            float elapsed = 0f;
            float dur = Mathf.Max(0.1f, fadeOutDuration);

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / dur);

                if (_finalBlackCurtain != null)
                {
                    _finalBlackCurtain.color = new Color(0f, 0f, 0f, t);
                }

                if (_voiceSource != null) _voiceSource.volume = Mathf.Lerp(startVoiceVol, 0f, t);
                if (_staticSource != null) _staticSource.volume = Mathf.Lerp(startStaticVol, 0f, t);
                yield return null;
            }

            if (_finalBlackCurtain != null)
            {
                _finalBlackCurtain.color = Color.black;
            }

            if (_voiceSource != null) _voiceSource.Stop();
            if (_staticSource != null) _staticSource.Stop();

            if (_loadOp != null)
            {
                _loadOp.allowSceneActivation = true;
            }
        }

        private void SetHiddenImmediate()
        {
            if (_rootGroup != null)
            {
                _rootGroup.alpha = 0f;
                _rootGroup.blocksRaycasts = false;
                _rootGroup.interactable = false;
            }

            if (_canvas != null)
            {
                _canvas.gameObject.SetActive(false);
            }
        }

        private void ResolvePrologueTexture()
        {
            if (prologueArt == null && !string.IsNullOrEmpty(resourcesArtPath))
            {
                prologueArt = Resources.Load<Texture2D>(resourcesArtPath);
            }

            if (_artImage != null && prologueArt != null)
            {
                _artImage.texture = prologueArt;
                _artImage.color = Color.white;
            }
        }

        private void BuildOverlayHierarchy()
        {
            if (_canvas != null)
            {
                return;
            }

            GameObject canvasGo = new GameObject("PrologueLoadingCanvas");
            canvasGo.transform.SetParent(transform, false);

            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10000;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            _rootGroup = canvasGo.AddComponent<CanvasGroup>();
            _rootGroup.alpha = 0f;
            _rootGroup.blocksRaycasts = false;
            _rootGroup.interactable = false;

            // 1. Чёрная основа #070605
            Image baseBg = CreateStretchImage(canvasGo.transform, "BaseBlack", BaseBlack);
            baseBg.raycastTarget = false;

            // 2. Фон-арт (RawImage + Ken Burns)
            GameObject artGo = new GameObject("PrologueArt");
            artGo.transform.SetParent(canvasGo.transform, false);
            _artRect = artGo.AddComponent<RectTransform>();
            _artRect.anchorMin = Vector2.zero;
            _artRect.anchorMax = Vector2.one;
            _artRect.offsetMin = Vector2.zero;
            _artRect.offsetMax = Vector2.zero;
            _artImage = artGo.AddComponent<RawImage>();
            _artImage.color = BaseBlack;
            _artImage.raycastTarget = false;

            // 3. Дополнительный мягкий тёмный градиент слева для 100% читаемости текста
            _leftGradTex = CreateHorizontalGradientTexture(256, BaseBlack, 0.88f, 0.0f, 0.36f, 0.64f);
            RawImage leftGrad = CreateStretchRawImage(canvasGo.transform, "LeftReadabilityGradient", _leftGradTex);
            leftGrad.raycastTarget = false;

            // 4. Нижняя тёплая кромка (#B84A1A, alpha ~0.22)
            Color ember = new Color(0.722f, 0.290f, 0.102f, 1f);
            _bottomAmberTex = CreateVerticalBottomGradientTexture(128, ember, 0.22f);
            GameObject bottomGlowGo = new GameObject("BottomAmberGlow");
            bottomGlowGo.transform.SetParent(canvasGo.transform, false);
            RectTransform bgrt = bottomGlowGo.AddComponent<RectTransform>();
            bgrt.anchorMin = new Vector2(0f, 0f);
            bgrt.anchorMax = new Vector2(1f, 0f);
            bgrt.pivot = new Vector2(0.5f, 0f);
            bgrt.anchoredPosition = Vector2.zero;
            bgrt.sizeDelta = new Vector2(0f, 220f);
            RawImage bottomGlow = bottomGlowGo.AddComponent<RawImage>();
            bottomGlow.texture = _bottomAmberTex;
            bottomGlow.raycastTarget = false;

            // 5. Левый верхний блок (Письмо / записка)
            GameObject letterPanel = new GameObject("LetterBlock");
            letterPanel.transform.SetParent(canvasGo.transform, false);
            RectTransform lrt = letterPanel.AddComponent<RectTransform>();
            lrt.anchorMin = new Vector2(0f, 1f);
            lrt.anchorMax = new Vector2(0f, 1f);
            lrt.pivot = new Vector2(0f, 1f);
            lrt.anchoredPosition = new Vector2(96f, -96f);
            lrt.sizeDelta = new Vector2(760f, 590f);

            Image paperBg = letterPanel.AddComponent<Image>();
            paperBg.color = new Color(0.18f, 0.15f, 0.11f, 0.11f);
            paperBg.raycastTarget = false;

            // Тонкая вертикальная янтарная полоска слева у блока письма
            GameObject accentBarGo = new GameObject("AccentBar");
            accentBarGo.transform.SetParent(letterPanel.transform, false);
            RectTransform abrt = accentBarGo.AddComponent<RectTransform>();
            abrt.anchorMin = new Vector2(0f, 0f);
            abrt.anchorMax = new Vector2(0f, 1f);
            abrt.pivot = new Vector2(0f, 0.5f);
            abrt.anchoredPosition = Vector2.zero;
            abrt.sizeDelta = new Vector2(3f, 0f);
            Image accentImg = accentBarGo.AddComponent<Image>();
            accentImg.color = new Color(AmberColor.r, AmberColor.g, AmberColor.b, 0.65f);
            accentImg.raycastTarget = false;

            // Заголовок письма
            TextMeshProUGUI titleTmp = CreateTmpText(
                letterPanel.transform, "HeaderTitle", headerTitle,
                26f, FontStyles.Bold, AmberColor, TextAlignmentOptions.TopLeft,
                new Vector2(36f, -32f), new Vector2(688f, 44f));
            titleTmp.characterSpacing = 3.5f;

            // Разделительная линия под заголовком
            GameObject sepGo = new GameObject("HeaderSeparator");
            sepGo.transform.SetParent(letterPanel.transform, false);
            RectTransform sepRt = sepGo.AddComponent<RectTransform>();
            sepRt.anchorMin = new Vector2(0f, 1f);
            sepRt.anchorMax = new Vector2(0f, 1f);
            sepRt.pivot = new Vector2(0f, 1f);
            sepRt.anchoredPosition = new Vector2(36f, -82f);
            sepRt.sizeDelta = new Vector2(660f, 1.5f);
            Image sepImg = sepGo.AddComponent<Image>();
            sepImg.color = new Color(AmberColor.r, AmberColor.g, AmberColor.b, 0.30f);
            sepImg.raycastTarget = false;

            // Тело письма
            _bodyTmp = CreateTmpText(
                letterPanel.transform, "LetterBody", string.Empty,
                25f, FontStyles.Normal, LetterTextColor, TextAlignmentOptions.TopLeft,
                new Vector2(36f, -108f), new Vector2(688f, 448f));
            _bodyTmp.lineSpacing = 14f;
            _bodyTmp.textWrappingMode = TextWrappingModes.Normal;

            // 6. Левый нижний блок (Схема узла связи в духе Metro)
            BuildNodeDiagram(canvasGo.transform);

            // 7. Правый нижний угол (Статус загрузки / приглашение к клику)
            _statusTmp = CreateTmpText(
                canvasGo.transform, "BottomRightStatus", loadingStatusText,
                21f, FontStyles.Bold, AmberColor, TextAlignmentOptions.BottomRight,
                Vector2.zero, new Vector2(760f, 48f));
            RectTransform srt = _statusTmp.rectTransform;
            srt.anchorMin = new Vector2(1f, 0f);
            srt.anchorMax = new Vector2(1f, 0f);
            srt.pivot = new Vector2(1f, 0f);
            srt.anchoredPosition = new Vector2(-88f, 64f);
            _statusTmp.characterSpacing = 2.0f;

            // 8. Финальная чёрная шторка перед активацией SampleScene
            _finalBlackCurtain = CreateStretchImage(canvasGo.transform, "FinalBlackCurtain", new Color(0f, 0f, 0f, 0f));
            _finalBlackCurtain.raycastTarget = false;
            _finalBlackCurtain.gameObject.SetActive(false);
        }

        private void BuildNodeDiagram(Transform parent)
        {
            GameObject diagram = new GameObject("NodeDiagram");
            diagram.transform.SetParent(parent, false);
            RectTransform drt = diagram.AddComponent<RectTransform>();
            drt.anchorMin = new Vector2(0f, 0f);
            drt.anchorMax = new Vector2(0f, 0f);
            drt.pivot = new Vector2(0f, 0f);
            drt.anchoredPosition = new Vector2(96f, 64f);
            drt.sizeDelta = new Vector2(460f, 110f);

            // 3 приглушённые линии связи
            CreateDiagramLine(diagram.transform, "Line_Main", new Vector2(14f, 68f), 175f, 0f);
            CreateDiagramLine(diagram.transform, "Line_BranchUp", new Vector2(189f, 68f), 108f, 22f);
            CreateDiagramLine(diagram.transform, "Line_BranchDown", new Vector2(189f, 68f), 125f, -18f);

            // Вторичные приглушённые точки на концах линий
            CreateDiagramDot(diagram.transform, "Dot_West", new Vector2(14f, 68f), 8f, MutedLineColor);
            CreateDiagramDot(diagram.transform, "Dot_NorthEast", new Vector2(288f, 108f), 7f, MutedLineColor);
            CreateDiagramDot(diagram.transform, "Dot_SouthEast", new Vector2(306f, 30f), 7f, MutedLineColor);

            // Мягкий ореол + светящаяся янтарная точка узла «Маяк»
            CreateDiagramDot(diagram.transform, "MayakGlow", new Vector2(189f, 68f), 26f, new Color(AmberColor.r, AmberColor.g, AmberColor.b, 0.22f));
            _amberDot = CreateDiagramDot(diagram.transform, "MayakNode", new Vector2(189f, 68f), 12f, AmberColor);

            // Подпись узла
            TextMeshProUGUI caption = CreateTmpText(
                diagram.transform, "NodeCaption", nodeCaption,
                18f, FontStyles.Normal, new Color(0.82f, 0.77f, 0.66f, 0.85f), TextAlignmentOptions.BottomLeft,
                Vector2.zero, new Vector2(420f, 28f));
            RectTransform crt = caption.rectTransform;
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(0f, 0f);
            crt.pivot = new Vector2(0f, 0f);
            crt.anchoredPosition = new Vector2(0f, 0f);
            caption.characterSpacing = 2.8f;
        }

        private void StartPrologueAudio()
        {
            if (_voiceSource == null)
            {
                _voiceSource = gameObject.AddComponent<AudioSource>();
                _voiceSource.playOnAwake = false;
                _voiceSource.spatialBlend = 0f;
            }

            if (_staticSource == null)
            {
                _staticSource = gameObject.AddComponent<AudioSource>();
                _staticSource.playOnAwake = false;
                _staticSource.loop = true;
                _staticSource.spatialBlend = 0f;
            }

            if (_tickSource == null)
            {
                _tickSource = gameObject.AddComponent<AudioSource>();
                _tickSource.playOnAwake = false;
                _tickSource.spatialBlend = 0f;
            }

            if (prologueVoiceClip == null && !string.IsNullOrEmpty(resourcesVoicePath))
            {
                prologueVoiceClip = Resources.Load<AudioClip>(resourcesVoicePath);
            }

            if (prologueVoiceClip != null)
            {
                _voiceSource.clip = prologueVoiceClip;
                _voiceSource.volume = voiceVolume;
                _voiceSource.Play();
            }

            if (_proceduralStaticClip == null)
            {
                _proceduralStaticClip = CreateSoftRadioStaticClip();
            }

            _staticSource.clip = _proceduralStaticClip;
            _staticSource.volume = radioStaticVolume;
            _staticSource.Play();
        }

        private void PlaySoftTypewriterTick()
        {
            if (_tickSource == null || typewriterTickVolume <= 0.001f)
            {
                return;
            }

            if (_proceduralTickClip == null)
            {
                _proceduralTickClip = CreateSoftPaperTickClip();
            }

            _tickSource.pitch = Random.Range(0.92f, 1.08f);
            _tickSource.PlayOneShot(_proceduralTickClip, typewriterTickVolume);
        }

        private static AudioClip CreateSoftRadioStaticClip()
        {
            const int sampleRate = 22050;
            const float duration = 3.0f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[count];
            var rng = new System.Random(1974);
            float lp = 0f;

            for (int i = 0; i < count; i++)
            {
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);
                // Низкочастотный мягкий шум эфира без резкого шипения
                lp = lp * 0.86f + white * 0.14f;
                float hum = Mathf.Sin(2f * Mathf.PI * 50f * (i / (float)sampleRate)) * 0.06f;
                data[i] = Mathf.Clamp((lp * 0.75f + hum) * 0.65f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("PrologueRadioStatic", count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static AudioClip CreateSoftPaperTickClip()
        {
            const int sampleRate = 22050;
            const float duration = 0.028f;
            int count = Mathf.CeilToInt(sampleRate * duration);
            float[] data = new float[count];
            var rng = new System.Random(42);
            float lp = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-t * 165f);
                float noise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = lp * 0.72f + noise * 0.28f;
                data[i] = Mathf.Clamp(lp * env * 0.9f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("SoftPaperTick", count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static Image CreateStretchImage(Transform parent, string name, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            Image img = go.AddComponent<Image>();
            img.color = color;
            return img;
        }

        private static RawImage CreateStretchRawImage(Transform parent, string name, Texture2D tex)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            RawImage raw = go.AddComponent<RawImage>();
            raw.texture = tex;
            return raw;
        }

        private static TextMeshProUGUI CreateTmpText(
            Transform parent,
            string name,
            string text,
            float fontSize,
            FontStyles style,
            Color color,
            TextAlignmentOptions align,
            Vector2 anchoredPos,
            Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static void CreateDiagramLine(Transform parent, string name, Vector2 startPos, float length, float angleDeg)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = startPos;
            rt.sizeDelta = new Vector2(length, 2f);
            rt.localRotation = Quaternion.Euler(0f, 0f, angleDeg);
            Image img = go.AddComponent<Image>();
            img.color = MutedLineColor;
            img.raycastTarget = false;
        }

        private static Image CreateDiagramDot(Transform parent, string name, Vector2 pos, float size, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(size, size);
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static Texture2D CreateHorizontalGradientTexture(int width, Color color, float leftAlpha, float rightAlpha, float fadeStartT, float fadeEndT)
        {
            Texture2D tex = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int x = 0; x < width; x++)
            {
                float t = x / (float)(width - 1);
                float u = Mathf.Clamp01((t - fadeStartT) / Mathf.Max(0.001f, fadeEndT - fadeStartT));
                u = u * u * (3f - 2f * u);
                float a = Mathf.Lerp(leftAlpha, rightAlpha, u);
                tex.SetPixel(x, 0, new Color(color.r, color.g, color.b, a));
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D CreateVerticalBottomGradientTexture(int height, Color color, float bottomAlpha)
        {
            Texture2D tex = new Texture2D(1, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int y = 0; y < height; y++)
            {
                float t = y / (float)(height - 1);
                float falloff = Mathf.Pow(1f - t, 2.2f);
                tex.SetPixel(0, y, new Color(color.r, color.g, color.b, bottomAlpha * falloff));
            }

            tex.Apply();
            return tex;
        }

        private static bool WasContinueInputPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            {
                return true;
            }

            Keyboard kb = Keyboard.current;
            if (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame))
            {
                return true;
            }

            return false;
#else
            return Input.GetMouseButtonDown(0) ||
                   Input.GetKeyDown(KeyCode.Space) ||
                   Input.GetKeyDown(KeyCode.Return) ||
                   Input.GetKeyDown(KeyCode.KeypadEnter);
#endif
        }
    }
}
