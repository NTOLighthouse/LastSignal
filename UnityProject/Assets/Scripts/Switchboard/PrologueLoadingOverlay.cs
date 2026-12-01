using System.Collections;
using LastSignal.Audio;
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
    /// Экран-заставка с письмом Матвея и фоновой загрузкой SampleScene.
    /// - При старте MainMenu.unity строго скрыт (alpha = 0, blocksRaycasts = false, interactable = false).
    /// - Оформлен как лист состаренной бумаги с тёмно-коричневыми чернилами и курсивом (кириллица без потерь).
    /// - Проигрывает озвучку Resources/Audio/LarinPrologueLetter, приглушая фоновую музыку на время речи.
    /// - Позволяет спокойно дослушать письмо до конца (~58с) либо в любой момент нажать ЛКМ / Пробел,
    ///   корректно останавливая озвучку и переходя в смену.
    /// </summary>
    public sealed class PrologueLoadingOverlay : MonoBehaviour
    {
        private const string DefaultHeaderTitle = "УЗЕЛ «МАЯК» · ПИСЬМО ДОМОЙ";
        private const string DefaultVoiceResourcePath = "Audio/LarinPrologueLetter";
        private const string DefaultReadyPrompt = "Нажмите ЛКМ или Пробел, чтобы начать смену";

        private const string DefaultGddLetterText =
            "Мама, Тоня, это я. Пишу из подвала, не пугайтесь: подвал почтовый, так что адрес у меня теперь вполне приличный.\n" +
            "Я связист. Сижу и соединяю тех, кому надо поговорить друг с другом. Это не страшно. Страшно — ошибиться.\n\n" +
            "Расскажу, как тут всё устроено, чтобы вы не выдумывали. На нашем участке было шесть узлов связи. Заречные научились находить их по голосу: пока ты говоришь в эфир, они слушают и уточняют, где ты сидишь, а потом туда приходит снаряд. За эту неделю они выбили четыре узла. Люди там были хорошие. Я их не знал.\n\n" +
            "Остались двое: центральная «Берёза», там сержант Дёмин, и мы — запасной узел «Маяк». Нас в списках у заречных нет: подвал три недели молчал, пока меня не прислали. Мне сказали: говори коротко и по делу — и не найдут.\n\n" +
            "Вот и вся история. Других связистов на участке нет. Если что-то будет непонятно, спросить мне будет не у кого, кроме сержанта по эфиру, да и тот, говорят, любит поболтать. Поэтому я записываю всё, что слышу, и запоминаю голоса. Голоса — это почти всё, что у меня есть.\n\n" +
            "Не волнуйтесь. У меня есть лампа, кружка и чай. Чай, правда, один кипяток.\n" +
            "Тоня, береги маму. Целую. Матвей.";

        [Header("Фон и оформление")]
        [SerializeField] private Texture2D prologueArt;
        [SerializeField] private string resourcesArtPath = "UI/PrologueBg";
        [SerializeField, Min(0.1f)] private float fadeInDuration = 0.7f;
        [SerializeField, Min(0.1f)] private float fadeOutDuration = 0.5f;
        [SerializeField, Min(0.1f)] private float inputLockDuration = 1.0f;

        [Header("Текст письма (редактируется в Inspector)")]
        [SerializeField] private string headerTitle = DefaultHeaderTitle;
        [TextArea(10, 20)]
        [SerializeField] private string prologueText = DefaultGddLetterText;

        [SerializeField] private string nodeCaption = "УЗЕЛ «МАЯК» • КРУТОЯР";
        [SerializeField] private string loadingStatusText = "ПОДКЛЮЧЕНИЕ ЛИНИИ...";
        [SerializeField] private string readyPromptText = DefaultReadyPrompt;

        [Header("Озвучка и звук эфира")]
        [SerializeField] private AudioClip prologueVoiceClip;
        [SerializeField] private string resourcesVoicePath = DefaultVoiceResourcePath;
        [SerializeField, Range(0f, 1f)] private float voiceVolume = 0.96f;
        [SerializeField, Range(0f, 0.3f)] private float radioStaticVolume = 0.035f;

        private Canvas _canvas;
        private CanvasGroup _rootGroup;
        private RawImage _artImage;
        private RectTransform _artRect;
        private TextMeshProUGUI _titleTmp;
        private TextMeshProUGUI _bodyTmp;
        private TextMeshProUGUI _statusTmp;
        private Image _amberDot;
        private Image _finalBlackCurtain;

        private Texture2D _leftGradTex;
        private Texture2D _bottomAmberTex;
        private Texture2D _paperTex;
        private AudioSource _voiceSource;
        private AudioSource _staticSource;
        private AudioClip _proceduralStaticClip;

        private AsyncOperation _loadOp;
        private bool _isRunning;
        private bool _isFinishing;
        private bool _voiceStarted;
        private bool _voiceFinishedRestoredMusic;
        private float _elapsedSinceOpen;

        public bool IsRunning => _isRunning;
        public bool HasVoiceAudio => (_voiceSource != null && _voiceSource.clip != null) || prologueVoiceClip != null;

        private static readonly Color BaseBlack = new Color(0.027f, 0.024f, 0.020f, 1f);        // #070605
        private static readonly Color AmberColor = new Color(0.898f, 0.604f, 0.220f, 1f);       // #E59A38
        private static readonly Color MutedLineColor = new Color(0.55f, 0.52f, 0.46f, 0.42f);

        // Палитра листа состаренной бумаги и чернил
        private static readonly Color PaperCenterColor = new Color(0.937f, 0.894f, 0.808f, 1f); // #EFE4CE
        private static readonly Color PaperEdgeColor = new Color(0.902f, 0.843f, 0.725f, 1f);   // #E6D7B9
        private static readonly Color PaperOuterFrame = new Color(0.59f, 0.48f, 0.34f, 0.88f);
        private static readonly Color PaperInnerFrame = new Color(0.32f, 0.24f, 0.16f, 0.30f);
        private static readonly Color PaperShadowColor = new Color(0.02f, 0.014f, 0.008f, 0.62f);
        private static readonly Color InkDarkBrown = new Color(0.137f, 0.106f, 0.082f, 1f);     // #231B15
        private static readonly Color InkHeaderBrown = new Color(0.33f, 0.23f, 0.14f, 0.95f);

        private void Awake()
        {
            NormalizeLegacySerializedFields();
            BuildOverlayHierarchy();
            SetHiddenImmediate();
        }

        private void OnDisable()
        {
            StopAllPrologueAudioImmediate();
        }

        private void OnDestroy()
        {
            StopAllPrologueAudioImmediate();
            if (_leftGradTex != null) Destroy(_leftGradTex);
            if (_bottomAmberTex != null) Destroy(_bottomAmberTex);
            if (_paperTex != null) Destroy(_paperTex);
            if (_proceduralStaticClip != null) Destroy(_proceduralStaticClip);
        }

        /// <summary>
        /// Запускает экран-заставку с письмом Матвея, озвучкой и фоновой загрузкой целевой сцены.
        /// </summary>
        public void BeginPrologue(string targetSceneName)
        {
            if (_isRunning)
            {
                return;
            }

            NormalizeLegacySerializedFields();

            if (_canvas == null)
            {
                BuildOverlayHierarchy();
            }

            _isRunning = true;
            _isFinishing = false;
            _voiceStarted = false;
            _voiceFinishedRestoredMusic = false;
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

            if (_titleTmp != null)
            {
                _titleTmp.text = headerTitle;
            }

            if (_bodyTmp != null)
            {
                _bodyTmp.text = prologueText ?? DefaultGddLetterText;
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

            StartCoroutine(FadeInRoutine());
        }

        private void Update()
        {
            if (!_isRunning || _isFinishing)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _elapsedSinceOpen += dt;

            // Если озвучка письма закончилась, пока игрок ещё на экране пролога — возвращаем нормальную громкость музыки.
            if (_voiceStarted && !_voiceFinishedRestoredMusic && _voiceSource != null && !_voiceSource.isPlaying && _elapsedSinceOpen > 1.5f)
            {
                _voiceFinishedRestoredMusic = true;
                GameMusicController.SetState(MusicVolumeState.PrologueSilent);
            }

            // Ken Burns: мягкий наезд фона 1.00 -> 1.06 за время прослушивания письма (~58с)
            if (_artRect != null)
            {
                float kb = Mathf.Clamp01(_elapsedSinceOpen / 58f);
                float scale = Mathf.Lerp(1.00f, 1.06f, kb);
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
                    float promptPulse = 0.68f + 0.32f * (0.5f + 0.5f * Mathf.Sin(_elapsedSinceOpen * 2.6f));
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

            if (sceneReady && WasContinueInputPressed())
            {
                StartCoroutine(FinishAndActivateSceneRoutine());
            }
        }

        private IEnumerator FadeInRoutine()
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
        }

        private IEnumerator FinishAndActivateSceneRoutine()
        {
            if (_isFinishing)
            {
                yield break;
            }

            _isFinishing = true;

            // Возвращаем авто-управление громкостью музыки перед переходом в смену.
            GameMusicController.SetState(MusicVolumeState.Auto);
            GameMusicController.SetDucking(false);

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

            StopAllPrologueAudioImmediate();

            if (_loadOp != null)
            {
                _loadOp.allowSceneActivation = true;
            }
        }

        private void StopAllPrologueAudioImmediate()
        {
            if (_voiceSource != null)
            {
                _voiceSource.Stop();
                _voiceSource.clip = null;
            }

            if (_staticSource != null)
            {
                _staticSource.Stop();
            }
        }

        private void NormalizeLegacySerializedFields()
        {
            // Обновляем устаревшие сериализованные значения сцены MainMenu.unity на актуальные из ГДД.
            if (string.IsNullOrWhiteSpace(headerTitle) ||
                headerTitle.StartsWith("НОЧЬ ПЕРВАЯ", System.StringComparison.OrdinalIgnoreCase))
            {
                headerTitle = DefaultHeaderTitle;
            }

            if (string.IsNullOrWhiteSpace(prologueText) ||
                prologueText.StartsWith("Крутояр, декабрь", System.StringComparison.OrdinalIgnoreCase))
            {
                prologueText = DefaultGddLetterText;
            }

            if (string.IsNullOrWhiteSpace(resourcesVoicePath) ||
                string.Equals(resourcesVoicePath, "Voice/prologue_letter", System.StringComparison.OrdinalIgnoreCase))
            {
                resourcesVoicePath = DefaultVoiceResourcePath;
            }

            if (string.IsNullOrWhiteSpace(readyPromptText) ||
                readyPromptText.Equals("НАЖМИТЕ ЛКМ ИЛИ ПРОБЕЛ, ЧТОБЫ НАЧАТЬ СМЕНУ", System.StringComparison.Ordinal))
            {
                readyPromptText = DefaultReadyPrompt;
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
            // Expand гарантирует минимум 1920x1080 виртуальной области на 16:9, 21:9 и 16:10 без обрезания по высоте.
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;

            _rootGroup = canvasGo.AddComponent<CanvasGroup>();
            _rootGroup.alpha = 0f;
            _rootGroup.blocksRaycasts = false;
            _rootGroup.interactable = false;

            // 1. Чёрная основа #070605
            Image baseBg = CreateStretchImage(canvasGo.transform, "BaseBlack", BaseBlack);
            baseBg.raycastTarget = false;

            // 2. Фон-арт (RawImage + мягкий Ken Burns)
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

            // 3. Мягкий тёмный градиент слева для выразительного контраста листа бумаги
            _leftGradTex = CreateHorizontalGradientTexture(256, BaseBlack, 0.82f, 0.12f, 0.34f, 0.72f);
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

            // 5. Лист состаренной бумаги с письмом Матвея (#EFE4CE / #E6D7B9, тёплая тень, тонкая рамка, чернила #231B15)
            BuildAgedLetterSheet(canvasGo.transform);

            // 6. Левый нижний блок (Схема узла связи)
            BuildNodeDiagram(canvasGo.transform);

            // 7. Правый нижний угол (Статус загрузки / приглашение к клику)
            _statusTmp = CreateTmpText(
                canvasGo.transform, "BottomRightStatus", loadingStatusText,
                21f, FontStyles.Bold, AmberColor, TextAlignmentOptions.BottomRight,
                Vector2.zero, new Vector2(820f, 48f));
            RectTransform srt = _statusTmp.rectTransform;
            srt.anchorMin = new Vector2(1f, 0f);
            srt.anchorMax = new Vector2(1f, 0f);
            srt.pivot = new Vector2(1f, 0f);
            srt.anchoredPosition = new Vector2(-84f, 52f);
            _statusTmp.characterSpacing = 1.4f;

            // 8. Финальная чёрная шторка перед активацией SampleScene
            _finalBlackCurtain = CreateStretchImage(canvasGo.transform, "FinalBlackCurtain", new Color(0f, 0f, 0f, 0f));
            _finalBlackCurtain.raycastTarget = false;
            _finalBlackCurtain.gameObject.SetActive(false);
        }

        private void BuildAgedLetterSheet(Transform parent)
        {
            const float sheetWidth = 900f;
            const float sheetHeight = 824f;
            Vector2 sheetCenterOffset = new Vector2(84f, 42f);

            // Тёплая падающая тень под листом бумаги
            GameObject shadowGo = new GameObject("LetterPaperShadow");
            shadowGo.transform.SetParent(parent, false);
            RectTransform shadowRt = shadowGo.AddComponent<RectTransform>();
            shadowRt.anchorMin = new Vector2(0f, 0.5f);
            shadowRt.anchorMax = new Vector2(0f, 0.5f);
            shadowRt.pivot = new Vector2(0f, 0.5f);
            shadowRt.anchoredPosition = sheetCenterOffset + new Vector2(12f, -14f);
            shadowRt.sizeDelta = new Vector2(sheetWidth + 8f, sheetHeight + 8f);
            shadowRt.localRotation = Quaternion.Euler(0f, 0f, -0.45f);
            Image shadowImg = shadowGo.AddComponent<Image>();
            shadowImg.color = PaperShadowColor;
            shadowImg.raycastTarget = false;

            // Внешняя рамка листа
            GameObject sheetOuter = new GameObject("LetterBlock");
            sheetOuter.transform.SetParent(parent, false);
            RectTransform lrt = sheetOuter.AddComponent<RectTransform>();
            lrt.anchorMin = new Vector2(0f, 0.5f);
            lrt.anchorMax = new Vector2(0f, 0.5f);
            lrt.pivot = new Vector2(0f, 0.5f);
            lrt.anchoredPosition = sheetCenterOffset;
            lrt.sizeDelta = new Vector2(sheetWidth, sheetHeight);
            lrt.localRotation = Quaternion.Euler(0f, 0f, -0.45f);

            Image outerBorderImg = sheetOuter.AddComponent<Image>();
            outerBorderImg.color = PaperOuterFrame;
            outerBorderImg.raycastTarget = false;

            // Лист состаренной бумаги с мягкой текстурой выцветания по краям (#EFE4CE -> #E6D7B9)
            _paperTex = CreateAgedPaperTexture(256, 256);
            GameObject paperGo = new GameObject("AgedPaperSurface");
            paperGo.transform.SetParent(sheetOuter.transform, false);
            RectTransform paperRt = paperGo.AddComponent<RectTransform>();
            paperRt.anchorMin = Vector2.zero;
            paperRt.anchorMax = Vector2.one;
            paperRt.offsetMin = new Vector2(2f, 2f);
            paperRt.offsetMax = new Vector2(-2f, -2f);
            RawImage paperImg = paperGo.AddComponent<RawImage>();
            paperImg.texture = _paperTex;
            paperImg.color = Color.white;
            paperImg.raycastTarget = false;

            // Тонкая внутренняя рамка бланка письма (4 тонкие линии без перекрытия бумаги)
            CreateInsetHairlineBorder(paperGo.transform, 14f, PaperInnerFrame);

            // Заголовок письма: «УЗЕЛ «МАЯК» · ПИСЬМО ДОМОЙ»
            _titleTmp = CreateTmpText(
                paperGo.transform, "HeaderTitle", headerTitle,
                19f, FontStyles.Bold, InkHeaderBrown, TextAlignmentOptions.MidlineLeft,
                new Vector2(46f, -28f), new Vector2(sheetWidth - 96f, 34f));
            _titleTmp.characterSpacing = 3.2f;

            // Тонкая разделительная линия под заголовком
            GameObject sepGo = new GameObject("HeaderSeparator");
            sepGo.transform.SetParent(paperGo.transform, false);
            RectTransform sepRt = sepGo.AddComponent<RectTransform>();
            sepRt.anchorMin = new Vector2(0f, 1f);
            sepRt.anchorMax = new Vector2(0f, 1f);
            sepRt.pivot = new Vector2(0f, 1f);
            sepRt.anchoredPosition = new Vector2(46f, -66f);
            sepRt.sizeDelta = new Vector2(sheetWidth - 96f, 1.5f);
            Image sepImg = sepGo.AddComponent<Image>();
            sepImg.color = new Color(InkHeaderBrown.r, InkHeaderBrown.g, InkHeaderBrown.b, 0.36f);
            sepImg.raycastTarget = false;

            // Тело письма — существующий кириллический TMP-шрифт курсивом (гарантия отсутствия □□□)
            _bodyTmp = CreateTmpText(
                paperGo.transform, "LetterBody", prologueText ?? DefaultGddLetterText,
                20.5f, FontStyles.Italic, InkDarkBrown, TextAlignmentOptions.TopLeft,
                new Vector2(46f, -84f), new Vector2(sheetWidth - 96f, sheetHeight - 122f));
            _bodyTmp.lineSpacing = 7f;
            _bodyTmp.paragraphSpacing = 12f;
            _bodyTmp.textWrappingMode = TextWrappingModes.Normal;
            _bodyTmp.enableAutoSizing = true;
            _bodyTmp.fontSizeMin = 15.5f;
            _bodyTmp.fontSizeMax = 20.5f;
        }

        private static void CreateInsetHairlineBorder(Transform parent, float inset, Color color)
        {
            CreateEdgeLine(parent, "BorderTop", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(inset, -inset - 1f), new Vector2(-inset, -inset), color);
            CreateEdgeLine(parent, "BorderBottom", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(inset, inset), new Vector2(-inset, inset + 1f), color);
            CreateEdgeLine(parent, "BorderLeft", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(inset, inset), new Vector2(inset + 1f, -inset), color);
            CreateEdgeLine(parent, "BorderRight", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-inset - 1f, inset), new Vector2(-inset, -inset), color);
        }

        private static void CreateEdgeLine(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color color)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
        }

        private void BuildNodeDiagram(Transform parent)
        {
            GameObject diagram = new GameObject("NodeDiagram");
            diagram.transform.SetParent(parent, false);
            RectTransform drt = diagram.AddComponent<RectTransform>();
            drt.anchorMin = new Vector2(0f, 0f);
            drt.anchorMax = new Vector2(0f, 0f);
            drt.pivot = new Vector2(0f, 0f);
            drt.anchoredPosition = new Vector2(84f, 36f);
            drt.sizeDelta = new Vector2(460f, 96f);

            // 3 приглушённые линии связи
            CreateDiagramLine(diagram.transform, "Line_Main", new Vector2(14f, 60f), 175f, 0f);
            CreateDiagramLine(diagram.transform, "Line_BranchUp", new Vector2(189f, 60f), 96f, 20f);
            CreateDiagramLine(diagram.transform, "Line_BranchDown", new Vector2(189f, 60f), 115f, -16f);

            // Вторичные приглушённые точки на концах линий
            CreateDiagramDot(diagram.transform, "Dot_West", new Vector2(14f, 60f), 8f, MutedLineColor);
            CreateDiagramDot(diagram.transform, "Dot_NorthEast", new Vector2(278f, 92f), 7f, MutedLineColor);
            CreateDiagramDot(diagram.transform, "Dot_SouthEast", new Vector2(298f, 28f), 7f, MutedLineColor);

            // Мягкий ореол + светящаяся янтарная точка узла «Маяк»
            CreateDiagramDot(diagram.transform, "MayakGlow", new Vector2(189f, 60f), 26f, new Color(AmberColor.r, AmberColor.g, AmberColor.b, 0.22f));
            _amberDot = CreateDiagramDot(diagram.transform, "MayakNode", new Vector2(189f, 60f), 12f, AmberColor);

            // Подпись узла
            TextMeshProUGUI caption = CreateTmpText(
                diagram.transform, "NodeCaption", nodeCaption,
                17f, FontStyles.Normal, new Color(0.82f, 0.77f, 0.66f, 0.85f), TextAlignmentOptions.BottomLeft,
                Vector2.zero, new Vector2(420f, 26f));
            RectTransform crt = caption.rectTransform;
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(0f, 0f);
            crt.pivot = new Vector2(0f, 0f);
            crt.anchoredPosition = new Vector2(0f, 0f);
            caption.characterSpacing = 2.6f;
        }

        private void StartPrologueAudio()
        {
            if (_voiceSource == null)
            {
                _voiceSource = gameObject.AddComponent<AudioSource>();
                _voiceSource.playOnAwake = false;
                _voiceSource.loop = false;
                _voiceSource.spatialBlend = 0f;
            }

            if (_staticSource == null)
            {
                _staticSource = gameObject.AddComponent<AudioSource>();
                _staticSource.playOnAwake = false;
                _staticSource.loop = true;
                _staticSource.spatialBlend = 0f;
            }

            if (prologueVoiceClip == null)
            {
                if (!string.IsNullOrEmpty(resourcesVoicePath))
                {
                    prologueVoiceClip = Resources.Load<AudioClip>(resourcesVoicePath);
                }

                if (prologueVoiceClip == null)
                {
                    prologueVoiceClip = Resources.Load<AudioClip>(DefaultVoiceResourcePath);
                }
            }

            if (prologueVoiceClip != null)
            {
                _voiceSource.Stop();
                _voiceSource.clip = prologueVoiceClip;
                _voiceSource.volume = voiceVolume;
                _voiceSource.Play();
                _voiceStarted = true;
                // Приглушаем фоновую музыку (~0.11f), чтобы голос Ларина звучал чисто и разборчиво.
                GameMusicController.SetState(MusicVolumeState.PrologueVoiced);
            }
            else
            {
                _voiceStarted = false;
                GameMusicController.SetState(MusicVolumeState.PrologueSilent);
            }

            if (_proceduralStaticClip == null)
            {
                _proceduralStaticClip = CreateSoftRadioStaticClip();
            }

            _staticSource.clip = _proceduralStaticClip;
            _staticSource.volume = radioStaticVolume;
            _staticSource.Play();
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
                lp = lp * 0.86f + white * 0.14f;
                float hum = Mathf.Sin(2f * Mathf.PI * 50f * (i / (float)sampleRate)) * 0.06f;
                data[i] = Mathf.Clamp((lp * 0.75f + hum) * 0.65f, -1f, 1f);
            }

            AudioClip clip = AudioClip.Create("PrologueRadioStatic", count, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static Texture2D CreateAgedPaperTexture(int width, int height)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color[] pixels = new Color[width * height];
            for (int y = 0; y < height; y++)
            {
                float ny = (y / (float)(height - 1)) * 2f - 1f;
                for (int x = 0; x < width; x++)
                {
                    float nx = (x / (float)(width - 1)) * 2f - 1f;
                    float edgeDist = Mathf.Clamp01(Mathf.Sqrt(nx * nx * 0.72f + ny * ny * 0.85f));
                    float vignette = edgeDist * edgeDist;

                    // Лёгкая органическая фактура бумаги + тонкая складка посередине листа
                    float grain = (Mathf.PerlinNoise(x * 0.09f + 13.7f, y * 0.09f + 41.2f) - 0.5f) * 0.032f;
                    float warmStain = (Mathf.PerlinNoise(x * 0.024f + 5.1f, y * 0.024f + 19.4f) - 0.5f) * 0.025f;
                    float crease = Mathf.Exp(-Mathf.Abs(ny) * 34f) * 0.022f;

                    Color c = Color.Lerp(PaperCenterColor, PaperEdgeColor, vignette);
                    float delta = grain + warmStain - crease;
                    c.r = Mathf.Clamp01(c.r + delta);
                    c.g = Mathf.Clamp01(c.g + delta * 0.96f);
                    c.b = Mathf.Clamp01(c.b + delta * 0.85f);
                    c.a = 0.985f;
                    pixels[y * width + x] = c;
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            return tex;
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
