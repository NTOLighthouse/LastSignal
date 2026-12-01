using System;
using System.Collections;
using LastSignal.Audio;
using LastSignal.SwitchboardSystem;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Диегетическая пауза и выход из игры во время смены (SampleScene): наушники справа на столе + Esc.
    /// - Использует существующую систему ховер-плашек игры (WorldHoverLabel + DiegeticCursorController):
    ///   «СНЯТЬ НАУШНИКИ» / «ПАУЗА И ВЫХОД · ЛКМ».
    /// - По ЛКМ на наушниках (и по клавише Esc вне фокуса/концовки) открывает строгое компактное окно
    ///   подтверждения в точном стиле бланка «Форма № 4-С» (как в IntermissionAndEndingUI).
    /// - Пока окно открыто — блокирует ввод под ним и ставит на паузу все таймеры смены (включая
    ///   20-секундный таймер моста, часы, терпение линий и голос в эфире); при закрытии всё чисто восстанавливается.
    /// - В Ночь 3, когда разрешено удержание ЛКМ для концовки «Тишина» (HeadphonesActionController),
    ///   короткий клик открывает паузу, а долгое удержание по-прежнему запускает сюжетную концовку.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class GameplayHeadphonesExit : MonoBehaviour
    {
        [Header("Сцены и тексты")]
        [SerializeField] private string mainMenuSceneName = "MainMenu";
        [SerializeField] private string hoverLabelRichText = "<b>СНЯТЬ НАУШНИКИ</b>\n<size=14><color=#E59A38>ПАУЗА И ВЫХОД · ЛКМ</color></size>";
        [SerializeField] private string dialogTitleText = "УЗЕЛ «МАЯК» · СНЯТЬ НАУШНИКИ";
        [SerializeField, Min(0.1f)] private float exitFadeDuration = 0.5f;

        [Header("Управление")]
        [SerializeField] private bool allowEscapeKey = true;
        [SerializeField, Range(0.15f, 0.5f)] private float night3TapThresholdSeconds = 0.35f;
        [SerializeField] private LayerMask raycastMask = ~0;
        [SerializeField, Min(0.5f)] private float maxRayDistance = 12f;

        [Header("Ссылки (заполняются автоматически)")]
        [SerializeField] private Camera interactionCamera;
        [SerializeField] private SmoothMouseLookCamera cameraLook;
        [SerializeField] private SwitchboardInteractor switchboardInteractor;
        [SerializeField] private RadioTunerController radioTuner;
        [SerializeField] private BookInspectController bookInspect;
        [SerializeField] private LetterInspectController letterInspect;
        [SerializeField] private LetterInteraction letterInteraction;
        [SerializeField] private HeadphonesActionController headphonesAction;
        [SerializeField] private NightSessionManager nightSessionManager;
        [SerializeField] private IntermissionAndEndingUI intermissionUI;
        [SerializeField] private WorldHoverLabel worldHoverLabel;

        // Точная палитра «Форма № 4-С» (как в IntermissionAndEndingUI.cs)
        private static readonly Color SheetBgColor     = new Color(0.106f, 0.086f, 0.071f, 0.98f); // #1B1612
        private static readonly Color SheetFrameOuter  = new Color(0.898f, 0.604f, 0.220f, 0.85f); // #E59A38
        private static readonly Color SheetFrameInner  = new Color(0.450f, 0.345f, 0.225f, 0.50f);
        private static readonly Color SheetInkMain     = new Color(0.953f, 0.886f, 0.753f, 1.00f); // #F3E2C0
        private static readonly Color SheetInkMuted    = new Color(0.700f, 0.625f, 0.515f, 0.90f);
        private static readonly Color SheetBtnBg       = new Color(0.145f, 0.118f, 0.095f, 0.96f);
        private static readonly Color SheetBtnHoverBg  = new Color(0.260f, 0.190f, 0.105f, 0.98f);
        private static readonly Color SheetBtnBorder   = new Color(0.480f, 0.360f, 0.210f, 0.72f);

        private Canvas _modalCanvas;
        private GameObject _modalRoot;
        private Button _continueButton;
        private Button _mainMenuButton;
        private Button _quitButton;

        private Canvas _fadeCanvas;
        private Image _fadeCurtainImage;
        private AudioSource _uiTickSource;

        private bool _isMenuOpen;
        private bool _isTransitioning;
        private bool _isTrackingNight3Tap;
        private float _night3TapElapsed;

        private float _savedTimeScale = 1f;
        private bool _savedAudioListenerPause;
        private bool _hasSavedPauseState;

        public bool IsMenuOpen => _isMenuOpen;

        private void Awake()
        {
            ResolveReferences();
            SyncHoverLabel();
        }

        private void OnEnable()
        {
            SyncHoverLabel();
        }

        private void OnDisable()
        {
            if (_isMenuOpen || _hasSavedPauseState)
            {
                RestorePausedSystems();
            }

            _isMenuOpen = false;
            _isTransitioning = false;
            _isTrackingNight3Tap = false;
            if (_modalRoot != null)
            {
                _modalRoot.SetActive(false);
            }
            GameplayInputGate.ReleaseBlock(this);
        }

        private void OnDestroy()
        {
            if (_hasSavedPauseState)
            {
                RestorePausedSystems();
            }
            GameplayInputGate.ReleaseBlock(this);
        }

        private void Update()
        {
            if (_isTransitioning)
            {
                return;
            }

            // 1. Если окно паузы уже открыто — повторный Esc закрывает его и возвращает в смену.
            if (_isMenuOpen)
            {
                if (allowEscapeKey && WasEscapePressed())
                {
                    ClosePauseMenu();
                }
                return;
            }

            // 2. Не мешаем заставкам, титрам между ночами и экранам концовок.
            if (IsEndingOrIntermissionActive())
            {
                _isTrackingNight3Tap = false;
                return;
            }

            // 3. Клавиша Esc — дублёр снятия наушников (только когда не открыты книга/письмо/фокус камеры).
            if (allowEscapeKey && WasEscapePressed())
            {
                if (!GameplayInputGate.IsBlocked && !IsAnyInspectOrFocusActive())
                {
                    OpenPauseMenu();
                }
                return;
            }

            // 4. Клик ЛКМ по наушникам на столе.
            bool canClickWorld = !GameplayInputGate.IsBlocked &&
                                 !IsAnyInspectActive() &&
                                 (switchboardInteractor == null || switchboardInteractor.ActivePlug == null) &&
                                 (radioTuner == null || !radioTuner.IsHoldingKnob) &&
                                 !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            if (!canClickWorld)
            {
                _isTrackingNight3Tap = false;
                return;
            }

            bool night3HoldMode = headphonesAction != null && headphonesAction.isActiveAndEnabled && headphonesAction.IsRemovalAllowed;

            if (!night3HoldMode)
            {
                _isTrackingNight3Tap = false;
                if (WasLeftMousePressed() && TryGetMousePosition(out Vector2 mousePos) && IsHitOnHeadphones(mousePos))
                {
                    OpenPauseMenu();
                }
                return;
            }

            // В Ночь 3: короткий клик по наушникам (< 0.35с) открывает меню паузы,
            // а долгое удержание ЛКМ (1.6с) не перебивается и запускает концовку «Тишина».
            if (WasLeftMousePressed() && TryGetMousePosition(out Vector2 downPos) && IsHitOnHeadphones(downPos))
            {
                _isTrackingNight3Tap = true;
                _night3TapElapsed = 0f;
            }
            else if (_isTrackingNight3Tap)
            {
                _night3TapElapsed += Time.unscaledDeltaTime;

                if (WasLeftMouseReleased())
                {
                    bool shortTap = _night3TapElapsed <= night3TapThresholdSeconds;
                    _isTrackingNight3Tap = false;
                    if (shortTap && TryGetMousePosition(out Vector2 upPos) && IsHitOnHeadphones(upPos))
                    {
                        OpenPauseMenu();
                    }
                }
                else if (_night3TapElapsed > night3TapThresholdSeconds)
                {
                    // Игрок осознанно удерживает ЛКМ для сюжетного снятия наушников в Ночь 3.
                    _isTrackingNight3Tap = false;
                }
            }
        }

        public void OpenPauseMenu()
        {
            if (_isMenuOpen || _isTransitioning || IsEndingOrIntermissionActive())
            {
                return;
            }

            EnsurePauseModalBuilt();
            if (_modalRoot == null)
            {
                return;
            }

            _isMenuOpen = true;
            _isTrackingNight3Tap = false;

            // Ставим на паузу таймеры смены (включая 20-секундный таймер моста, часы и голос в эфире).
            _savedTimeScale = Time.timeScale > 0.001f ? Time.timeScale : 1f;
            _savedAudioListenerPause = AudioListener.pause;
            _hasSavedPauseState = true;

            Time.timeScale = 0f;
            AudioListener.pause = true;
            GameMusicController.SetIgnoreListenerPause(true);
            GameMusicController.SetDucking(true);

            // Блокируем все клики по коммутатору/книге/рации, оставляя диегетический прицел видимым.
            GameplayInputGate.AcquireBlock(this, hideReticle: false);

            SetButtonsInteractable(true);
            _modalRoot.SetActive(true);
            _modalRoot.transform.SetAsLastSibling();
            PlayUiTick(0.94f, 0.52f);
        }

        public void ClosePauseMenu()
        {
            if (!_isMenuOpen || _isTransitioning)
            {
                return;
            }

            _isMenuOpen = false;
            if (_modalRoot != null)
            {
                _modalRoot.SetActive(false);
            }

            PlayUiTick(1.04f, 0.52f);
            RestorePausedSystems();
            GameplayInputGate.ReleaseBlock(this);
        }

        private void HandleReturnToMainMenuClicked()
        {
            if (_isTransitioning)
            {
                return;
            }

            _isTransitioning = true;
            _isMenuOpen = false;
            SetButtonsInteractable(false);
            PlayUiTick(0.90f, 0.60f);

            if (_modalRoot != null)
            {
                _modalRoot.SetActive(false);
            }

            RestorePausedSystems();
            Time.timeScale = 1f;
            AudioListener.pause = false;

            GameplayInputGate.ReleaseBlock(this);

            if (nightSessionManager == null)
            {
                nightSessionManager = FindFirstObjectByType<NightSessionManager>(FindObjectsInactive.Include);
            }
            if (nightSessionManager != null)
            {
                nightSessionManager.ResetAllRunState();
            }

            GameMusicController.SetState(MusicVolumeState.Auto);
            GameMusicController.SetDucking(false);

            if (!string.IsNullOrWhiteSpace(mainMenuSceneName))
            {
                SceneManager.LoadScene(mainMenuSceneName);
            }
        }

        private void HandleQuitGameClicked()
        {
            if (_isTransitioning)
            {
                return;
            }

            _isTransitioning = true;
            SetButtonsInteractable(false);
            PlayUiTick(0.84f, 0.60f);

            // Прячем прицел на время плавного выхода в чёрный экран.
            GameplayInputGate.AcquireBlock(this, hideReticle: true);
            GameMusicController.SetIgnoreListenerPause(true);
            GameMusicController.FadeOutAndMute(exitFadeDuration);

            StartCoroutine(FadeOutAndQuitRoutine());
        }

        private IEnumerator FadeOutAndQuitRoutine()
        {
            EnsureFadeCanvasBuilt();

            if (_fadeCurtainImage != null)
            {
                _fadeCurtainImage.gameObject.SetActive(true);
                _fadeCurtainImage.color = new Color(0f, 0f, 0f, 0f);

                float duration = Mathf.Max(0.1f, exitFadeDuration);
                float elapsed = 0f;
                while (elapsed < duration)
                {
                    elapsed += Time.unscaledDeltaTime;
                    float t = Mathf.Clamp01(elapsed / duration);
                    float smooth = t * t * (3f - 2f * t);
                    _fadeCurtainImage.color = new Color(0f, 0f, 0f, smooth);
                    yield return null;
                }

                _fadeCurtainImage.color = Color.black;
            }

            // Короткая пауза в темноте, чтобы звук и фейд завершились ровно.
            float beat = 0.06f;
            while (beat > 0f)
            {
                beat -= Time.unscaledDeltaTime;
                yield return null;
            }

            RestorePausedSystems();
            Time.timeScale = 1f;
            AudioListener.pause = false;

#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void RestorePausedSystems()
        {
            if (_hasSavedPauseState)
            {
                Time.timeScale = _savedTimeScale > 0.001f ? _savedTimeScale : 1f;
                AudioListener.pause = _savedAudioListenerPause;
                _hasSavedPauseState = false;
            }

            GameMusicController.SetIgnoreListenerPause(false);
            GameMusicController.SetDucking(false);
        }

        private void ResolveReferences()
        {
            if (interactionCamera == null) interactionCamera = Camera.main;
            if (cameraLook == null && interactionCamera != null) cameraLook = interactionCamera.GetComponent<SmoothMouseLookCamera>();
            if (switchboardInteractor == null) switchboardInteractor = FindFirstObjectByType<SwitchboardInteractor>();
            if (radioTuner == null) radioTuner = FindFirstObjectByType<RadioTunerController>();
            if (bookInspect == null) bookInspect = FindFirstObjectByType<BookInspectController>();
            if (letterInspect == null) letterInspect = FindFirstObjectByType<LetterInspectController>();
            if (letterInteraction == null) letterInteraction = FindFirstObjectByType<LetterInteraction>();
            if (headphonesAction == null) headphonesAction = GetComponent<HeadphonesActionController>();
            if (nightSessionManager == null) nightSessionManager = FindFirstObjectByType<NightSessionManager>(FindObjectsInactive.Include);
            if (intermissionUI == null) intermissionUI = FindFirstObjectByType<IntermissionAndEndingUI>(FindObjectsInactive.Include);
            if (worldHoverLabel == null) worldHoverLabel = GetComponent<WorldHoverLabel>();
        }

        private void SyncHoverLabel()
        {
            if (worldHoverLabel == null)
            {
                worldHoverLabel = GetComponent<WorldHoverLabel>();
                if (worldHoverLabel == null)
                {
                    worldHoverLabel = gameObject.AddComponent<WorldHoverLabel>();
                }
            }

            if (worldHoverLabel != null)
            {
                worldHoverLabel.enabled = true;
                if (!string.IsNullOrEmpty(hoverLabelRichText))
                {
                    worldHoverLabel.SetText(hoverLabelRichText);
                }
            }
        }

        private bool IsEndingOrIntermissionActive()
        {
            if (nightSessionManager != null && nightSessionManager.IsEndingTriggered)
            {
                return true;
            }

            if (intermissionUI != null && intermissionUI.IsOverlayActive)
            {
                return true;
            }

            return false;
        }

        private bool IsAnyInspectActive()
        {
            if (bookInspect != null && (bookInspect.IsInspecting || bookInspect.IsPickUpPending))
            {
                return true;
            }

            if (letterInspect != null && letterInspect.IsReading)
            {
                return true;
            }

            if (letterInteraction != null && letterInteraction.IsActive)
            {
                return true;
            }

            return false;
        }

        private bool IsAnyInspectOrFocusActive()
        {
            if (IsAnyInspectActive())
            {
                return true;
            }

            if (cameraLook != null && cameraLook.IsFocused)
            {
                return true;
            }

            return false;
        }

        private bool IsHitOnHeadphones(Vector2 mousePos)
        {
            Camera cam = interactionCamera != null ? interactionCamera : Camera.main;
            if (cam == null)
            {
                return false;
            }

            Ray ray = cam.ScreenPointToRay(mousePos);
            if (!Physics.Raycast(ray, out RaycastHit hit, maxRayDistance, raycastMask, QueryTriggerInteraction.Collide))
            {
                return false;
            }

            return hit.transform == transform || hit.transform.IsChildOf(transform);
        }

        private void SetButtonsInteractable(bool interactable)
        {
            if (_continueButton != null) _continueButton.interactable = interactable;
            if (_mainMenuButton != null) _mainMenuButton.interactable = interactable;
            if (_quitButton != null) _quitButton.interactable = interactable;
        }

        // =========================================================================
        // ПОСТРОЕНИЕ КОМПАКТНОЙ КАРТОЧКИ «ФОРМА № 4-С» (ТОЧНЫЙ СТИЛЬ ИГРЫ)
        // =========================================================================

        private void EnsurePauseModalBuilt()
        {
            if (_modalRoot != null)
            {
                return;
            }

            TMP_FontAsset font = ResolveUiFont();

            // Canvas строго выше UI_StoryCanvas (50) и строго ниже UI_ReticleCanvas (100),
            // чтобы диегетический прицел всегда рисовался поверх окна паузы.
            GameObject canvasGo = new GameObject("GameplayPauseModalCanvas");
            canvasGo.transform.SetParent(transform, false);

            _modalCanvas = canvasGo.AddComponent<Canvas>();
            _modalCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _modalCanvas.sortingOrder = 85;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            canvasGo.AddComponent<GraphicRaycaster>();

            // Полноэкранная тёмная подложка (блокирует любые случайные клики под окном)
            _modalRoot = new GameObject("PauseBackdrop", typeof(RectTransform), typeof(Image));
            _modalRoot.transform.SetParent(canvasGo.transform, false);
            RectTransform rootRt = _modalRoot.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            Image backdropImg = _modalRoot.GetComponent<Image>();
            backdropImg.sprite = null;
            backdropImg.color = new Color(0.032f, 0.025f, 0.019f, 0.78f);
            backdropImg.raycastTarget = true;

            // Внешняя тонкая янтарная рамка (#E59A38)
            GameObject cardOuter = new GameObject("Form4S_CardOuter", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            cardOuter.transform.SetParent(_modalRoot.transform, false);
            RectTransform cardRt = cardOuter.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(540f, 386f);

            Image cardOuterImg = cardOuter.GetComponent<Image>();
            cardOuterImg.sprite = null;
            cardOuterImg.color = SheetFrameOuter;
            cardOuterImg.raycastTarget = true;

            VerticalLayoutGroup outerVlg = cardOuter.GetComponent<VerticalLayoutGroup>();
            outerVlg.padding = new RectOffset(2, 2, 2, 2);
            outerVlg.childControlWidth = true;
            outerVlg.childControlHeight = true;
            outerVlg.childForceExpandWidth = true;
            outerVlg.childForceExpandHeight = true;

            // Тёмно-коричневое тело карточки (#1B1612)
            GameObject cardBody = new GameObject("Form4S_CardBody", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            cardBody.transform.SetParent(cardOuter.transform, false);
            Image bodyImg = cardBody.GetComponent<Image>();
            bodyImg.sprite = null;
            bodyImg.color = SheetBgColor;
            bodyImg.raycastTarget = false;

            VerticalLayoutGroup bodyVlg = cardBody.GetComponent<VerticalLayoutGroup>();
            bodyVlg.padding = new RectOffset(7, 7, 7, 7);
            bodyVlg.childControlWidth = true;
            bodyVlg.childControlHeight = true;
            bodyVlg.childForceExpandWidth = true;
            bodyVlg.childForceExpandHeight = true;

            // Внутренний двойной типографский кант
            GameObject innerBorder = new GameObject("Form4S_InnerBorder", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            innerBorder.transform.SetParent(cardBody.transform, false);
            Image innerBorderImg = innerBorder.GetComponent<Image>();
            innerBorderImg.sprite = null;
            innerBorderImg.color = SheetFrameInner;
            innerBorderImg.raycastTarget = false;

            VerticalLayoutGroup innerVlg = innerBorder.GetComponent<VerticalLayoutGroup>();
            innerVlg.padding = new RectOffset(1, 1, 1, 1);
            innerVlg.childControlWidth = true;
            innerVlg.childControlHeight = true;
            innerVlg.childForceExpandWidth = true;
            innerVlg.childForceExpandHeight = true;

            // Внутренний контент карточки
            GameObject content = new GameObject("Form4S_Content", typeof(RectTransform), typeof(Image), typeof(VerticalLayoutGroup));
            content.transform.SetParent(innerBorder.transform, false);
            Image contentImg = content.GetComponent<Image>();
            contentImg.sprite = null;
            contentImg.color = SheetBgColor;
            contentImg.raycastTarget = false;

            VerticalLayoutGroup vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(32, 32, 20, 18);
            vlg.spacing = 12f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Служебная строка Формы № 4-С
            CreateTextElement(
                content.transform, "FormHeaderMeta", font,
                "ФОРМА № 4-С   ·   ДЕЖУРНЫЙ ПОСТ",
                11.5f, FontStyles.Bold, 3.0f, SheetInkMuted, 18f);

            CreateRule(content.transform, SheetFrameInner);

            // Заголовок окна: «УЗЕЛ «МАЯК» · СНЯТЬ НАУШНИКИ»
            CreateTextElement(
                content.transform, "PauseTitle", font,
                dialogTitleText,
                19.5f, FontStyles.Bold, 2.2f, SheetInkMain, 32f);

            // Краткая пометка о паузе таймеров
            CreateTextElement(
                content.transform, "PauseSubnote", font,
                "Эфир и таймеры смены поставлены на паузу",
                13.5f, FontStyles.Italic, 0.5f, SheetInkMuted, 20f);

            CreateRule(content.transform, new Color(SheetFrameOuter.r, SheetFrameOuter.g, SheetFrameOuter.b, 0.35f));

            // Контейнер 3 кнопок
            GameObject buttonsCol = new GameObject("ButtonsColumn", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
            buttonsCol.transform.SetParent(content.transform, false);
            VerticalLayoutGroup btnColVlg = buttonsCol.GetComponent<VerticalLayoutGroup>();
            btnColVlg.padding = new RectOffset(8, 8, 4, 4);
            btnColVlg.spacing = 10f;
            btnColVlg.childAlignment = TextAnchor.MiddleCenter;
            btnColVlg.childControlWidth = true;
            btnColVlg.childControlHeight = true;
            btnColVlg.childForceExpandWidth = true;
            btnColVlg.childForceExpandHeight = false;

            LayoutElement btnColLe = buttonsCol.GetComponent<LayoutElement>();
            btnColLe.flexibleHeight = 1f;

            _continueButton = CreateFormButton(buttonsCol.transform, "[ Продолжить смену ]", font, ClosePauseMenu);
            _mainMenuButton = CreateFormButton(buttonsCol.transform, "[ В главное меню ]", font, HandleReturnToMainMenuClicked);
            _quitButton = CreateFormButton(buttonsCol.transform, "[ Выйти из игры ]", font, HandleQuitGameClicked);

            CreateRule(content.transform, SheetFrameInner);

            // Нижняя подсказка про Esc
            CreateTextElement(
                content.transform, "EscHint", font,
                "Esc — вернуться в смену",
                12f, FontStyles.Normal, 1.4f, new Color(SheetInkMuted.r, SheetInkMuted.g, SheetInkMuted.b, 0.75f), 18f);

            _modalRoot.SetActive(false);
        }

        private void EnsureFadeCanvasBuilt()
        {
            if (_fadeCurtainImage != null)
            {
                return;
            }

            GameObject fadeCanvasGo = new GameObject("GameplayExitFadeCanvas");
            fadeCanvasGo.transform.SetParent(transform, false);

            _fadeCanvas = fadeCanvasGo.AddComponent<Canvas>();
            _fadeCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _fadeCanvas.sortingOrder = 15000;

            GameObject fadeGo = new GameObject("ExitFadeCurtain");
            fadeGo.transform.SetParent(fadeCanvasGo.transform, false);
            _fadeCurtainImage = fadeGo.AddComponent<Image>();
            _fadeCurtainImage.color = new Color(0f, 0f, 0f, 0f);
            _fadeCurtainImage.raycastTarget = true;

            RectTransform frt = _fadeCurtainImage.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            fadeGo.SetActive(false);
        }

        private static TextMeshProUGUI CreateTextElement(
            Transform parent,
            string name,
            TMP_FontAsset font,
            string text,
            float fontSize,
            FontStyles style,
            float charSpacing,
            Color color,
            float minHeight)
        {
            GameObject go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI), typeof(LayoutElement));
            go.transform.SetParent(parent, false);

            TextMeshProUGUI tmp = go.GetComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.characterSpacing = charSpacing;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = minHeight;
            le.preferredHeight = minHeight;
            return tmp;
        }

        private static void CreateRule(Transform parent, Color color)
        {
            GameObject rule = new GameObject("Rule", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            rule.transform.SetParent(parent, false);
            Image img = rule.GetComponent<Image>();
            img.sprite = null;
            img.color = color;
            img.raycastTarget = false;
            LayoutElement le = rule.GetComponent<LayoutElement>();
            le.minHeight = 1f;
            le.preferredHeight = 1f;
        }

        private static Button CreateFormButton(Transform parent, string labelText, TMP_FontAsset font, Action onClick)
        {
            GameObject go = new GameObject(
                $"Form4S_Btn_{labelText}",
                typeof(RectTransform),
                typeof(Image),
                typeof(Button),
                typeof(LayoutElement),
                typeof(PauseButtonHover));
            go.transform.SetParent(parent, false);

            Image borderImg = go.GetComponent<Image>();
            borderImg.sprite = null;
            borderImg.color = SheetBtnBorder;

            LayoutElement le = go.GetComponent<LayoutElement>();
            le.minHeight = 44f;
            le.preferredHeight = 44f;

            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(go.transform, false);
            RectTransform fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = new Vector2(1.5f, 1.5f);
            fillRt.offsetMax = new Vector2(-1.5f, -1.5f);
            Image fillImg = fillGo.GetComponent<Image>();
            fillImg.sprite = null;
            fillImg.color = SheetBtnBg;
            fillImg.raycastTarget = false;

            GameObject lblGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(fillGo.transform, false);
            RectTransform lblRt = lblGo.GetComponent<RectTransform>();
            lblRt.anchorMin = Vector2.zero;
            lblRt.anchorMax = Vector2.one;
            lblRt.offsetMin = new Vector2(10f, 2f);
            lblRt.offsetMax = new Vector2(-10f, -2f);

            TextMeshProUGUI tmp = lblGo.GetComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.text = labelText;
            tmp.fontSize = 16f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.characterSpacing = 1.6f;
            tmp.color = SheetInkMain;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            Button btn = go.GetComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.targetGraphic = borderImg;
            btn.onClick.AddListener(() => onClick?.Invoke());

            PauseButtonHover hover = go.GetComponent<PauseButtonHover>();
            hover.Configure(
                fillImg,
                borderImg,
                tmp,
                SheetBtnBg,
                SheetBtnHoverBg,
                SheetBtnBorder,
                SheetFrameOuter,
                SheetInkMain,
                new Color(1f, 0.95f, 0.80f, 1f));

            return btn;
        }

        private TMP_FontAsset ResolveUiFont()
        {
            if (intermissionUI != null)
            {
                TMP_Text existingTmp = intermissionUI.GetComponentInChildren<TMP_Text>(true);
                if (existingTmp != null && existingTmp.font != null)
                {
                    return existingTmp.font;
                }
            }

            SubtitleDialogueUI sub = FindFirstObjectByType<SubtitleDialogueUI>(FindObjectsInactive.Include);
            if (sub != null)
            {
                TMP_Text subTmp = sub.GetComponentInChildren<TMP_Text>(true);
                if (subTmp != null && subTmp.font != null)
                {
                    return subTmp.font;
                }
            }

            return TMP_Settings.defaultFontAsset;
        }

        private void PlayUiTick(float pitch, float volume)
        {
            if (_uiTickSource == null)
            {
                GameObject sfxGo = new GameObject("PauseUiTickSfx");
                sfxGo.transform.SetParent(transform, false);
                _uiTickSource = sfxGo.AddComponent<AudioSource>();
                _uiTickSource.playOnAwake = false;
                _uiTickSource.loop = false;
                _uiTickSource.spatialBlend = 0f;
                _uiTickSource.ignoreListenerPause = true;
            }

            AudioClip click = ProceduralRadioAudio.GetRelayClick();
            if (click != null)
            {
                _uiTickSource.pitch = pitch;
                _uiTickSource.PlayOneShot(click, volume);
            }
        }

        private sealed class PauseButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private Image _bg;
            private Image _border;
            private TMP_Text _label;
            private Color _normalBg, _hoverBg, _normalBorder, _hoverBorder, _normalText, _hoverText;

            public void Configure(
                Image bg,
                Image border,
                TMP_Text label,
                Color normalBg,
                Color hoverBg,
                Color normalBorder,
                Color hoverBorder,
                Color normalText,
                Color hoverText)
            {
                _bg = bg;
                _border = border;
                _label = label;
                _normalBg = normalBg;
                _hoverBg = hoverBg;
                _normalBorder = normalBorder;
                _hoverBorder = hoverBorder;
                _normalText = normalText;
                _hoverText = hoverText;
                Apply(false);
            }

            public void OnPointerEnter(PointerEventData eventData) => Apply(true);
            public void OnPointerExit(PointerEventData eventData) => Apply(false);
            private void OnDisable() => Apply(false);

            private void Apply(bool hovered)
            {
                if (_bg != null) _bg.color = hovered ? _hoverBg : _normalBg;
                if (_border != null) _border.color = hovered ? _hoverBorder : _normalBorder;
                if (_label != null) _label.color = hovered ? _hoverText : _normalText;
            }
        }

        private static bool TryGetMousePosition(out Vector2 mousePosition)
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                mousePosition = mouse.position.ReadValue();
                return true;
            }
            mousePosition = Vector2.zero;
            return false;
#else
            mousePosition = Input.mousePosition;
            return true;
#endif
        }

        private static bool WasLeftMousePressed()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null && mouse.leftButton.wasPressedThisFrame;
#else
            return Input.GetMouseButtonDown(0);
#endif
        }

        private static bool WasLeftMouseReleased()
        {
#if ENABLE_INPUT_SYSTEM
            Mouse mouse = Mouse.current;
            return mouse != null && mouse.leftButton.wasReleasedThisFrame;
#else
            return Input.GetMouseButtonUp(0);
#endif
        }

        private static bool WasEscapePressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && kb.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }
    }
}
