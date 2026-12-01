using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Управляет полноэкранной заставкой и титрами-машинописью на абсолютно чёрном фоне,
    /// нативно блокируя управление и скрывая сцену с первого кадра до плавного открытия,
    /// а также Экраном итогов из ГДД (лист журнала связи).
    /// </summary>
    public sealed class IntermissionAndEndingUI : MonoBehaviour
    {
        [Header("Ссылки на элементы UI")]
        [SerializeField] private UnityEngine.GameObject overlayRoot;
        [SerializeField] private UnityEngine.CanvasGroup overlayCanvasGroup;

        [Header("Поведение на старте")]
        [Tooltip("Начинать с абсолютно чёрного экрана до первого кадра, чтобы игрок не видел уровень до конца заставки.")]
        [SerializeField] private bool startOpaqueBlackOnAwake = true;

        [Header("Титры-машинопись")]
        [SerializeField] private UnityEngine.GameObject typewriterGroup;
        [SerializeField] private TMP_Text typewriterText;
        [SerializeField, Min(5f)] private float charactersPerSecond = 32f;

        [Header("Экран итогов (Лист журнала связи)")]
        [SerializeField] private UnityEngine.GameObject summaryGroup;
        [SerializeField] private TMP_Text endingTitleText;
        [SerializeField] private TMP_Text endingSubtitleText;
        [SerializeField] private TMP_Text journalRowsText;
        [SerializeField] private UnityEngine.UI.Button restartButton;

        private Coroutine _activeCoroutine;
        private Coroutine _flashCoroutine;
        private Coroutine _summaryRevealCoroutine;
        private Action _onRestartCallback;
        private Action _onSecondaryRestartCallback;
        private bool _isHoldingOpaqueBlack;
        private UnityEngine.UI.Image _flashOverlayImage;
        private AudioSource _endingVoiceSource;
        private AudioSource _uiTickSource;
        private UnityEngine.UI.Button _secondaryRestartButton;

        // Стилизованный бланк журнала связи для экрана смерти и всех 5 финалов
        private GameObject _journalSheetRoot;
        private RectTransform _stampContainer;
        private UnityEngine.UI.Image _stampBorderImage;
        private UnityEngine.UI.Image _stampInnerBorderImage;
        private UnityEngine.UI.Image _stampWashImage;
        private TMP_Text _stampTitleText;
        private TMP_Text _sheetSubtitleText;
        private Transform _sheetRowsContainer;
        private readonly List<TMP_Text> _spawnedRowTexts = new List<TMP_Text>();
        private UnityEngine.UI.Button _sheetReplayNightBtn;
        private TMP_Text _sheetReplayNightLabel;
        private UnityEngine.UI.Button _sheetRestartAllBtn;
        private UnityEngine.UI.Button _sheetQuitBtn;
        private static Sprite _cachedVignetteSprite;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _cachedVignetteSprite = null;
        }

        public event Action OnContinueRequested;
        public event Action OnRestartRequested;

        public bool IsOverlayActive =>
            _activeCoroutine != null ||
            _isHoldingOpaqueBlack ||
            (overlayRoot != null && overlayRoot.activeInHierarchy) ||
            (_journalSheetRoot != null && _journalSheetRoot.activeInHierarchy) ||
            (summaryGroup != null && summaryGroup.activeInHierarchy);

        private void Awake()
        {
            if (restartButton != null)
            {
                restartButton.onClick.RemoveAllListeners();
                restartButton.onClick.AddListener(() =>
                {
                    OnRestartRequested?.Invoke();
                    _onRestartCallback?.Invoke();
                });
            }

            if (startOpaqueBlackOnAwake)
            {
                EngageOpaqueBlackImmediate();
            }
            else
            {
                HideImmediate();
            }
        }

        private void OnDisable()
        {
            GameplayInputGate.ReleaseBlock(this);
        }

        /// <summary>
        /// Мгновенно (без мелькания сцены) закрывает экран чистым чёрным фоном и блокирует управление.
        /// </summary>
        public void EngageOpaqueBlackImmediate()
        {
            StopActiveRoutine();
            _isHoldingOpaqueBlack = true;
            GameplayInputGate.AcquireBlock(this, hideReticle: true);

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (_journalSheetRoot != null) _journalSheetRoot.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.alpha = 1f;
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
            }
        }

        /// <summary>
        /// Показывает чёрный экран с посимвольной белой машинописью, затем плавно открывает подвал
        /// и разблокирует управление (с курсором строго в центре экрана).
        /// </summary>
        public Coroutine ShowTypewriterCard(
            string text,
            float holdDurationSeconds,
            Action onFinished = null,
            Action onBeforeFadeOut = null)
        {
            StopActiveRoutine();
            _activeCoroutine = StartCoroutine(TypewriterCardRoutine(text ?? string.Empty, holdDurationSeconds, onFinished, onBeforeFadeOut));
            return _activeCoroutine;
        }

        /// <summary>
        /// Показывает единый титр перехода между ночами на чёрном экране:
        /// плавно уводит сцену в чёрный, в полной темноте вызывает <paramref name="onMidBlackScreen"/>
        /// (для перестройки комнаты и подготовки новой ночи без второго затемнения),
        /// печатает основной текст и подзаголовок новой ночи, затем плавно проявляет сцену новой ночи.
        /// </summary>
        public Coroutine ShowNightClosingCard(
            string mainText,
            string subtitleText,
            float subtitleDelaySeconds,
            float holdAfterSubtitleSeconds,
            bool fadeOutAtEnd,
            Action onFinished = null,
            Action onMidBlackScreen = null)
        {
            StopActiveRoutine();
            _activeCoroutine = StartCoroutine(NightClosingCardRoutine(
                mainText ?? string.Empty,
                subtitleText ?? string.Empty,
                subtitleDelaySeconds,
                holdAfterSubtitleSeconds,
                fadeOutAtEnd,
                onFinished,
                onMidBlackScreen));
            return _activeCoroutine;
        }

        /// <summary>
        /// Кратковременная пульсация затемнения (например, 3-й близкий разрыв прямо над подвалом в 2.12).
        /// </summary>
        public void PulseMomentaryBlackout(float totalDuration = 0.75f)
        {
            if (_flashCoroutine != null) StopCoroutine(_flashCoroutine);
            _flashCoroutine = StartCoroutine(FlashOverlayRoutine(Color.black, 0.88f, 0.08f, totalDuration * 0.25f, totalDuration * 0.65f));
        }

        /// <summary>
        /// Ранняя концовка «Адрес» (Звонок 2.9): вспышка БЕЛОГО экрана -> ЧЁРНЫЙ экран и тишина ->
        /// машинопись о гибели Ларина -> голос Зимы «Попали. Запишите время.» -> лист журнала «Скворец. Адрес назван. 02:43» + «Переиграть Ночь 2».
        /// </summary>
        public Coroutine ShowAddressEarlyEnding(
            AudioClip zimaVoiceClip,
            Action onReplayNight2)
        {
            StopActiveRoutine();
            _activeCoroutine = StartCoroutine(AddressEarlyEndingRoutine(zimaVoiceClip, onReplayNight2));
            return _activeCoroutine;
        }

        private IEnumerator AddressEarlyEndingRoutine(AudioClip zimaVoiceClip, Action onReplayNight2)
        {
            GameplayInputGate.AcquireBlock(this, hideReticle: true);
            _onRestartCallback = onReplayNight2;

            // 1. Вспышка БЕЛОГО экрана -> быстрый переход в абсолютный ЧЁРНЫЙ.
            EnsureFlashOverlay();
            if (_flashOverlayImage != null)
            {
                _flashOverlayImage.gameObject.SetActive(true);
                _flashOverlayImage.color = Color.white;
            }

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(true);
            if (typewriterText != null) typewriterText.text = string.Empty;
            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.alpha = 1f;
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
            }

            yield return WaitUnscaledSeconds(0.18f);

            if (_flashOverlayImage != null)
            {
                float t = 0f;
                while (t < 1f)
                {
                    t = Mathf.Clamp01(t + Time.unscaledDeltaTime / 0.55f);
                    _flashOverlayImage.color = new Color(1f, 1f, 1f, 1f - t);
                    yield return null;
                }
                _flashOverlayImage.gameObject.SetActive(false);
            }

            // 2. Тишина на чёрном экране -> машинопись.
            yield return WaitUnscaledSeconds(1.1f);

            const string addressCard =
                "Узел „Маяк“ прекратил работу в 02:43. Последняя запись в журнале: „Скворец“. Ефрейтор Ларин погиб.";

            int mainCount = 0;
            if (typewriterText != null)
            {
                typewriterText.text = addressCard;
                typewriterText.ForceMeshUpdate();
                mainCount = typewriterText.textInfo.characterCount;
                typewriterText.maxVisibleCharacters = 0;

                float vis = 0f;
                while (vis < mainCount)
                {
                    vis += Time.unscaledDeltaTime * charactersPerSecond;
                    typewriterText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(vis), 0, mainCount);
                    yield return null;
                }
                typewriterText.maxVisibleCharacters = mainCount;
            }

            yield return WaitUnscaledSeconds(1.2f);

            // 3. Голос Зимы (в сторону): «Попали. Запишите время.»
            AudioClip resolvedZima = zimaVoiceClip != null ? zimaVoiceClip : Resources.Load<AudioClip>("Voice/2.9_04_zima");
            if (resolvedZima != null)
            {
                EnsureEndingVoiceSource();
                _endingVoiceSource.Stop();
                _endingVoiceSource.clip = resolvedZima;
                _endingVoiceSource.Play();
            }

            if (typewriterText != null)
            {
                typewriterText.text = $"{addressCard}\n\n<size=80%><color=#BFA886><i>ЗИМА: «Попали. Запишите время.»</i></color></size>";
                typewriterText.ForceMeshUpdate();
                typewriterText.maxVisibleCharacters = typewriterText.textInfo.characterCount;
            }

            float waitZima = resolvedZima != null ? Mathf.Max(2.2f, resolvedZima.length + 0.6f) : 3.2f;
            yield return WaitUnscaledSeconds(waitZima);

            // 4. Экран итогов: бланк журнала связи с красным штампом и строкой «Скворец. Адрес назван. 02:43».
            ShowStyledJournalSummary(
                EndingType.Address,
                flags: null,
                replayButtonLabel: "[ Переиграть Ночь 2 ]",
                onReplayNight: onReplayNight2,
                onRestartAll: null);

            _activeCoroutine = null;
        }

        private IEnumerator FlashOverlayRoutine(Color color, float maxAlpha, float fadeIn, float hold, float fadeOut)
        {
            EnsureFlashOverlay();
            if (_flashOverlayImage == null) yield break;

            _flashOverlayImage.gameObject.SetActive(true);
            float t = 0f;
            while (t < 1f)
            {
                t = Mathf.Clamp01(t + Time.unscaledDeltaTime / Mathf.Max(0.02f, fadeIn));
                _flashOverlayImage.color = new Color(color.r, color.g, color.b, maxAlpha * t);
                yield return null;
            }

            yield return WaitUnscaledSeconds(hold);

            t = 0f;
            while (t < 1f)
            {
                t = Mathf.Clamp01(t + Time.unscaledDeltaTime / Mathf.Max(0.05f, fadeOut));
                _flashOverlayImage.color = new Color(color.r, color.g, color.b, maxAlpha * (1f - t));
                yield return null;
            }

            _flashOverlayImage.gameObject.SetActive(false);
            _flashCoroutine = null;
        }

        private void EnsureFlashOverlay()
        {
            if (_flashOverlayImage != null) return;
            GameObject go = new GameObject("ScreenFlashOverlay", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            go.transform.SetParent(transform, false);
            go.transform.SetAsLastSibling();
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            _flashOverlayImage = go.GetComponent<UnityEngine.UI.Image>();
            _flashOverlayImage.raycastTarget = false;
            _flashOverlayImage.color = new Color(1f, 1f, 1f, 0f);
            go.SetActive(false);
        }

        private void EnsureEndingVoiceSource()
        {
            if (_endingVoiceSource == null)
            {
                _endingVoiceSource = gameObject.AddComponent<AudioSource>();
                _endingVoiceSource.playOnAwake = false;
                _endingVoiceSource.loop = false;
                _endingVoiceSource.spatialBlend = 0f;
            }
        }

        /// <summary>
        /// Проигрывает полный кинематографический эпилог для любой из 5 основных концовок Ночи 3
        /// и открывает итоговый лист журнала связи (6 строк судьбы + кнопки «Переиграть Ночь 3» и «Начать с Ночи 1»).
        /// </summary>
        public Coroutine PlayMainEndingEpilogueAndSummary(
            EndingType ending,
            StoryFlagsState flags,
            SubtitleDialogueUI subtitleUI,
            RoomAtmosphereController roomAtmosphere,
            SwitchboardLineRouter lineRouter,
            DeskClockController deskClock,
            Action onReplayNight3,
            Action onRestartNight1)
        {
            StopActiveRoutine();
            _activeCoroutine = StartCoroutine(MainEndingEpilogueRoutine(
                ending, flags, subtitleUI, roomAtmosphere, lineRouter, deskClock, onReplayNight3, onRestartNight1));
            return _activeCoroutine;
        }

        private IEnumerator MainEndingEpilogueRoutine(
            EndingType ending,
            StoryFlagsState flags,
            SubtitleDialogueUI subtitleUI,
            RoomAtmosphereController roomAtmosphere,
            SwitchboardLineRouter lineRouter,
            DeskClockController deskClock,
            Action onReplayNight3,
            Action onRestartNight1)
        {
            GameplayInputGate.AcquireBlock(this, hideReticle: true);
            EnsureEndingVoiceSource();

            Color velskyCol = new Color(0.82f, 0.85f, 0.92f, 1f);
            Color kobraCol = new Color(0.86f, 0.54f, 0.46f, 1f);
            Color veraCol = new Color(0.95f, 0.86f, 0.72f, 1f);
            Color kostrovCol = new Color(0.76f, 0.90f, 0.64f, 1f);
            Color lisinaCol = new Color(0.94f, 0.80f, 0.82f, 1f);
            Color zharovCol = new Color(0.95f, 0.64f, 0.36f, 1f);
            Color mayak2Col = new Color(0.86f, 0.94f, 0.90f, 1f);
            Color zimaCol = new Color(0.72f, 0.80f, 0.90f, 1f);

            switch (ending)
            {
                case EndingType.MayakBurns:
                {
                    if (deskClock != null) deskClock.SetClock(6, 10, 0f);
                    roomAtmosphere?.StartDawnBirdsAndClearShelling();
                    lineRouter?.ClearAllRingingLines();

                    yield return PlayEpilogueLine(subtitleUI, "ВЕЛЬСКИЙ («Сокол-2»)", velskyCol,
                        "Маяк, Сокол-два. Время ноль шесть десять. Прямые линии восстановлены. Узел «Маяк» переводится в резерв. Замечаний нет. Отметьте время.",
                        "ep_mayak_01_velsky");

                    yield return PlayEpilogueLine(subtitleUI, "КОБРА", kobraCol,
                        "Маяк, Маяк, я Кобра. К тебе идёт смена. Сдашь книгу — и спать. Это приказ. Спасибо, Ларин. Конец связи.",
                        "ep_mayak_02_kobra");

                    bool sorokaAlive = flags == null || flags.GetFlag(StoryFlag.SorokaAlive);
                    if (sorokaAlive)
                    {
                        yield return PlayEpilogueLine(subtitleUI, "ВЕРА («Сорока»)", veraCol,
                            "Маяк… Маяк, это Сорока. Митя говорит, батарея садится. У нас тихо. Заречные ушли ночью. Мы выходим из подвала. Тут… рассвет.",
                            "ep_mayak_03_vera");
                    }
                    else
                    {
                        lineRouter?.FlashSinglePortOnce(SubscriberId.OpenChannel, 3.0f);
                        roomAtmosphere?.PlayFrontOneShot(ProceduralRadioAudio.GetWhiteNoiseLoop(), 0.32f, 1f);
                        yield return WaitUnscaledSeconds(3.0f);
                    }

                    lineRouter?.SetBlackout(true);
                    subtitleUI?.HideAll();
                    yield return FadeToOpaqueBlack(1.2f);
                    break;
                }

                case EndingType.OrdersAreOrders:
                {
                    roomAtmosphere?.StopNight3ContinuousEffects();
                    yield return PlayEpilogueLine(subtitleUI, "ВЕЛЬСКИЙ («Сокол-2»)", velskyCol,
                        "Маяк, Сокол-два. Мост уничтожен вовремя. Заречные остановлены на реке. Командир дивизии представил вас к награде.",
                        "ep_orders_01_velsky");

                    yield return WaitUnscaledSeconds(0.9f);
                    lineRouter?.FlashSinglePortOnce(SubscriberId.Yozh, 1.8f);
                    roomAtmosphere?.PlayFrontOneShot(ProceduralRadioAudio.GetSorokaFlashStatic(), 0.35f, 0.92f);

                    yield return PlayEpilogueLine(subtitleUI, "КОСТРОВ («Ёж»)", kostrovCol,
                        "…Маяк… как понял…",
                        "ep_orders_02_kostrov", isItalic: true);

                    yield return PlayEpilogueLine(subtitleUI, "ВЕЛЬСКИЙ («Сокол-2»)", velskyCol,
                        "Маяк. Вы всё сделали правильно. Я бы хотел, чтобы это что-нибудь меняло. Отметьте время.",
                        "ep_orders_03_velsky");

                    subtitleUI?.HideAll();
                    yield return FadeToOpaqueBlack(1.2f);
                    break;
                }

                case EndingType.FireOnMyself:
                {
                    subtitleUI?.HideAll();
                    roomAtmosphere?.PlayFrontOneShot(ProceduralRadioAudio.GetIncomingShellWhistle(1.25f), 0.95f, 1f);
                    yield return WaitUnscaledSeconds(1.2f);
                    roomAtmosphere?.TriggerCloseExplosion(1.0f);
                    roomAtmosphere?.StopNight3ContinuousEffects();
                    lineRouter?.SetBlackout(true);

                    // Белая вспышка -> Чёрный экран
                    yield return FlashWhiteToBlackRoutine();
                    yield return WaitUnscaledSeconds(1.1f);
                    roomAtmosphere?.StartDawnBirdsAndClearShelling();

                    yield return PlayEpilogueLine(subtitleUI, "МАЯК-2", mayak2Col,
                        "Гром, Гром, я Маяк-два. Проверка связи. Как слышно?",
                        "ep_fire_01_mayak2");

                    yield return PlayEpilogueLine(subtitleUI, "ЖАРОВ («Гром»)", zharovCol,
                        "…Слышу хорошо, Маяк. Тут до тебя Матвей сидел. Хорошо работал. Слышу хорошо.",
                        "ep_fire_02_zharov", isItalic: true);

                    subtitleUI?.HideAll();
                    yield return ShowBriefEndingTypewriter("Танковая колонна и мост уничтожены. Фронт удержан на реке.", 3.5f);
                    break;
                }

                case EndingType.Silence:
                {
                    roomAtmosphere?.StopNight3ContinuousEffects();
                    // Приглушённые голоса из наушников на столе
                    yield return PlayEpilogueLine(subtitleUI, "КОСТРОВ («Ёж»)", kostrovCol, "Маяк! Маяк, ответь!", "ep_silence_01_kostrov", isItalic: true, maxFallbackDur: 2.2f);
                    yield return PlayEpilogueLine(subtitleUI, "ЛИСИНА («Ромашка»)", lisinaCol, "Маяк, пожалуйста…", "ep_silence_02_lisina", isItalic: true, maxFallbackDur: 2.1f);
                    yield return PlayEpilogueLine(subtitleUI, "ЖАРОВ («Гром»)", zharovCol, "МАЯК!", "ep_silence_03_zharov", isItalic: true, maxFallbackDur: 1.7f);
                    yield return PlayEpilogueLine(subtitleUI, "КОБРА", kobraCol, "Маяк, Маяк, я Кобра. Маяк…", "ep_silence_04_kobra", isItalic: true, maxFallbackDur: 2.4f);

                    subtitleUI?.HideAll();
                    roomAtmosphere?.SetTotalSilence(true);
                    yield return FadeToOpaqueBlack(1.6f);

                    yield return ShowBriefEndingTypewriter(
                        "Узел „Маяк“ прекратил работу в 04:21. Мост захвачен в 05:06. Ефрейтор Ларин числится пропавшим без вести.",
                        2.5f);

                    yield return PlayEpilogueLine(subtitleUI, "ЗИМА", zimaCol, "…Маяк? …Ушёл. Жаль.", "ep_silence_05_zima", isItalic: true, maxFallbackDur: 2.8f);
                    subtitleUI?.HideAll();
                    break;
                }

                case EndingType.ForeignVoice:
                {
                    roomAtmosphere?.StopNight3ContinuousEffects();
                    lineRouter?.SetBlackout(true);
                    yield return WaitUnscaledSeconds(0.8f);
                    lineRouter?.FlashSinglePortOnce(SubscriberId.OpenChannel, 20f);

                    yield return PlayEpilogueLine(subtitleUI, "ЗИМА", zimaCol,
                        "Маяк. Вы меня слышите? Хорошо. Хочу, чтобы вы знали: майора Зимы не существует. Вы выполняли приказы противника. Не казните себя: книга у вас была хорошая. Вы просто не слушали голоса. Оставайтесь на месте. За вами придут. Вопрос только — кто раньше.",
                        "ep_foreign_01_zima");

                    subtitleUI?.HideAll();
                    roomAtmosphere?.PlayFrontOneShot(ProceduralRadioAudio.GetFootstepsAndDoorCreak(), 0.85f, 1f);
                    yield return WaitUnscaledSeconds(4.2f);
                    yield return FadeToOpaqueBlack(1.0f);
                    break;
                }
            }

            roomAtmosphere?.SetTotalSilence(false);
            ShowFinalSummaryWithTwoButtons(ending, flags, onReplayNight3, onRestartNight1);
            _activeCoroutine = null;
        }

        private IEnumerator PlayEpilogueLine(
            SubtitleDialogueUI subtitleUI,
            string speaker,
            Color color,
            string text,
            string lineId,
            bool isItalic = false,
            float maxFallbackDur = 0f)
        {
            AudioClip clip = !string.IsNullOrWhiteSpace(lineId) ? Resources.Load<AudioClip>("Voice/" + lineId) : null;
            float dur = (clip != null && clip.length > 0.05f)
                ? Mathf.Max(0.25f, clip.length * 0.94f)
                : (maxFallbackDur > 0.2f ? maxFallbackDur : Mathf.Clamp(text.Length / 24f + 1.15f, 2.2f, 11f));

            if (subtitleUI != null)
            {
                subtitleUI.ShowLine(
                    speaker,
                    color,
                    text,
                    null,
                    targetRevealDuration: dur,
                    isItalic: isItalic,
                    hasVoiceClip: clip != null && clip.length > 0.05f,
                    callId: "epilogue",
                    nodeId: lineId,
                    lineId: lineId);
            }

            if (clip != null && clip.length > 0.05f && _endingVoiceSource != null)
            {
                _endingVoiceSource.Stop();
                _endingVoiceSource.clip = clip;
                _endingVoiceSource.Play();

                float elapsed = 0f;
                while (elapsed < clip.length + 0.1f)
                {
                    if (WasSkipPressed())
                    {
                        _endingVoiceSource.Stop();
                        subtitleUI?.CompleteLineRevealImmediate();
                        break;
                    }
                    elapsed += Time.unscaledDeltaTime;
                    if (!_endingVoiceSource.isPlaying && elapsed > 0.25f && (subtitleUI == null || subtitleUI.IsLineRevealFinished))
                    {
                        break;
                    }
                    yield return null;
                }
                _endingVoiceSource.Stop();
            }
            else
            {
                float rem = dur;
                while (rem > 0f)
                {
                    if (WasSkipPressed())
                    {
                        subtitleUI?.CompleteLineRevealImmediate();
                        break;
                    }
                    rem -= Time.unscaledDeltaTime;
                    yield return null;
                }
            }

            yield return WaitUnscaledSeconds(0.45f);
        }

        private IEnumerator FadeToOpaqueBlack(float duration)
        {
            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (_journalSheetRoot != null) _journalSheetRoot.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
                yield return FadeCanvasGroupRoutine(overlayCanvasGroup.alpha, 1f, duration);
            }
            _isHoldingOpaqueBlack = true;
        }

        private IEnumerator FlashWhiteToBlackRoutine()
        {
            EnsureFlashOverlay();
            if (_flashOverlayImage != null)
            {
                _flashOverlayImage.gameObject.SetActive(true);
                _flashOverlayImage.color = Color.white;
            }
            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (_journalSheetRoot != null) _journalSheetRoot.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (overlayCanvasGroup != null) overlayCanvasGroup.alpha = 1f;

            yield return WaitUnscaledSeconds(0.18f);

            if (_flashOverlayImage != null)
            {
                float t = 0f;
                while (t < 1f)
                {
                    t = Mathf.Clamp01(t + Time.unscaledDeltaTime / 0.6f);
                    _flashOverlayImage.color = new Color(1f, 1f, 1f, 1f - t);
                    yield return null;
                }
                _flashOverlayImage.gameObject.SetActive(false);
            }
            _isHoldingOpaqueBlack = true;
        }

        private IEnumerator ShowBriefEndingTypewriter(string text, float holdSeconds)
        {
            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(true);
            if (typewriterText != null)
            {
                typewriterText.text = text;
                typewriterText.ForceMeshUpdate();
                int total = typewriterText.textInfo.characterCount;
                typewriterText.maxVisibleCharacters = 0;
                float vis = 0f;
                while (vis < total)
                {
                    if (WasSkipPressed()) break;
                    vis += Time.unscaledDeltaTime * charactersPerSecond;
                    typewriterText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(vis), 0, total);
                    yield return null;
                }
                typewriterText.maxVisibleCharacters = total;
            }
            float rem = holdSeconds;
            while (rem > 0f)
            {
                if (WasSkipPressed()) break;
                rem -= Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private void ShowFinalSummaryWithTwoButtons(
            EndingType ending,
            StoryFlagsState flags,
            Action onReplayNight3,
            Action onRestartNight1)
        {
            ShowStyledJournalSummary(
                ending,
                flags,
                replayButtonLabel: "[ Переиграть ночь ]",
                onReplayNight: onReplayNight3,
                onRestartAll: onRestartNight1);
        }

        public void ShowEndingAndSummary(EndingType ending, StoryFlagsState flags, Action onRestart)
        {
            StopActiveRoutine();
            ShowStyledJournalSummary(
                ending,
                flags,
                replayButtonLabel: "[ Переиграть ночь ]",
                onReplayNight: onRestart,
                onRestartAll: null);
        }

        public void HideImmediate()
        {
            StopActiveRoutine();
            _isHoldingOpaqueBlack = false;
            GameplayInputGate.ReleaseBlock(this);

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.alpha = 0f;
                overlayCanvasGroup.blocksRaycasts = false;
                overlayCanvasGroup.interactable = false;
            }

            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (_journalSheetRoot != null) _journalSheetRoot.SetActive(false);
            if (overlayRoot != null) overlayRoot.SetActive(false);
        }

        private IEnumerator TypewriterCardRoutine(string fullText, float holdSeconds, Action onFinished, Action onBeforeFadeOut)
        {
            GameplayInputGate.AcquireBlock(this, hideReticle: true);

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(true);

            if (typewriterText != null)
            {
                typewriterText.text = fullText;
                typewriterText.ForceMeshUpdate();
                typewriterText.maxVisibleCharacters = 0;
            }

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;

                // Если экран ещё не полностью чёрный (переход между ночами) — плавно уходим в абсолютный чёрный.
                if (!_isHoldingOpaqueBlack && overlayCanvasGroup.alpha < 0.99f)
                {
                    yield return FadeCanvasGroupRoutine(overlayCanvasGroup.alpha, 1f, 0.55f);
                }
                else
                {
                    overlayCanvasGroup.alpha = 1f;
                }
            }

            _isHoldingOpaqueBlack = false;

            // Короткая атмосферная пауза в полной темноте перед первыми буквами.
            yield return WaitUnscaledSeconds(0.35f);

            if (typewriterText != null)
            {
                typewriterText.ForceMeshUpdate();
                int totalChars = typewriterText.textInfo.characterCount;
                if (totalChars <= 0) totalChars = fullText.Length;

                float visible = 0f;
                while (visible < totalChars)
                {
                    if (WasSkipPressed())
                    {
                        break;
                    }

                    visible += Time.unscaledDeltaTime * charactersPerSecond;
                    typewriterText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(visible), 0, totalChars);
                    yield return null;
                }

                typewriterText.maxVisibleCharacters = totalChars;
            }

            float remaining = Mathf.Max(0.8f, holdSeconds);
            while (remaining > 0f)
            {
                if (WasSkipPressed())
                {
                    OnContinueRequested?.Invoke();
                    break;
                }

                remaining -= Time.unscaledDeltaTime;
                yield return null;
            }

            if (onBeforeFadeOut != null)
            {
                onBeforeFadeOut.Invoke();
                yield return WaitUnscaledSeconds(0.32f);
            }

            // Плавно открываем сцену из темноты; управление и курсор в центре экрана включаются ровно по завершении заставки.
            if (overlayCanvasGroup != null)
            {
                yield return FadeCanvasGroupRoutine(1f, 0f, 1.05f);
                overlayCanvasGroup.blocksRaycasts = false;
                overlayCanvasGroup.interactable = false;
            }

            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (overlayRoot != null) overlayRoot.SetActive(false);

            _activeCoroutine = null;
            GameplayInputGate.ReleaseBlock(this);
            onFinished?.Invoke();
        }

        private IEnumerator NightClosingCardRoutine(
            string mainText,
            string subtitleText,
            float subtitleDelaySeconds,
            float holdAfterSubtitleSeconds,
            bool fadeOutAtEnd,
            Action onFinished,
            Action onMidBlackScreen = null)
        {
            GameplayInputGate.AcquireBlock(this, hideReticle: true);

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (summaryGroup != null) summaryGroup.SetActive(false);
            if (typewriterGroup != null) typewriterGroup.SetActive(true);

            if (typewriterText != null)
            {
                typewriterText.text = mainText;
                typewriterText.ForceMeshUpdate();
                typewriterText.maxVisibleCharacters = 0;
            }

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
                yield return FadeCanvasGroupRoutine(overlayCanvasGroup.alpha, 1f, 1.1f);
            }

            _isHoldingOpaqueBlack = true;
            onMidBlackScreen?.Invoke();
            yield return WaitUnscaledSeconds(0.45f);

            int mainCharCount = 0;
            if (typewriterText != null)
            {
                typewriterText.ForceMeshUpdate();
                mainCharCount = typewriterText.textInfo.characterCount;
                if (mainCharCount <= 0) mainCharCount = mainText.Length;

                float visible = 0f;
                while (visible < mainCharCount)
                {
                    if (WasSkipPressed())
                    {
                        break;
                    }

                    visible += Time.unscaledDeltaTime * charactersPerSecond;
                    typewriterText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(visible), 0, mainCharCount);
                    yield return null;
                }

                typewriterText.maxVisibleCharacters = mainCharCount;
            }

            if (!string.IsNullOrWhiteSpace(subtitleText))
            {
                float waitSub = Mathf.Max(0.5f, subtitleDelaySeconds);
                while (waitSub > 0f)
                {
                    if (WasSkipPressed())
                    {
                        break;
                    }
                    waitSub -= Time.unscaledDeltaTime;
                    yield return null;
                }

                if (typewriterText != null)
                {
                    typewriterText.text = $"{mainText}\n\n<size=82%><color=#E8C57B>{subtitleText}</color></size>";
                    typewriterText.ForceMeshUpdate();
                    int totalWithSub = typewriterText.textInfo.characterCount;
                    typewriterText.maxVisibleCharacters = mainCharCount;

                    float vis = mainCharCount;
                    while (vis < totalWithSub)
                    {
                        if (WasSkipPressed())
                        {
                            break;
                        }
                        vis += Time.unscaledDeltaTime * (charactersPerSecond * 0.85f);
                        typewriterText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(vis), mainCharCount, totalWithSub);
                        yield return null;
                    }

                    typewriterText.maxVisibleCharacters = totalWithSub;
                }
            }

            if (fadeOutAtEnd)
            {
                float rem = Mathf.Max(0.8f, holdAfterSubtitleSeconds);
                while (rem > 0f)
                {
                    if (WasSkipPressed())
                    {
                        break;
                    }
                    rem -= Time.unscaledDeltaTime;
                    yield return null;
                }

                if (overlayCanvasGroup != null)
                {
                    yield return FadeCanvasGroupRoutine(1f, 0f, 0.85f);
                    overlayCanvasGroup.blocksRaycasts = false;
                    overlayCanvasGroup.interactable = false;
                }

                if (typewriterGroup != null) typewriterGroup.SetActive(false);
                if (overlayRoot != null) overlayRoot.SetActive(false);
                _isHoldingOpaqueBlack = false;
                GameplayInputGate.ReleaseBlock(this);
            }

            _activeCoroutine = null;
            onFinished?.Invoke();
        }

        private static IEnumerator WaitUnscaledSeconds(float seconds)
        {
            float t = seconds;
            while (t > 0f)
            {
                t -= Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private IEnumerator FadeCanvasGroupRoutine(float from, float to, float duration)
        {
            float t = 0f;
            float inv = 1f / Mathf.Max(0.05f, duration);
            while (t < 1f)
            {
                t = Mathf.Clamp01(t + Time.unscaledDeltaTime * inv);
                float s = t * t * t * (t * (t * 6f - 15f) + 10f);
                overlayCanvasGroup.alpha = Mathf.Lerp(from, to, s);
                yield return null;
            }

            overlayCanvasGroup.alpha = to;
        }

        private static void GetEndingHeader(EndingType ending, out string title, out string subtitle)
        {
            switch (ending)
            {
                case EndingType.MayakBurns:
                    title = "КОНЦОВКА: МАЯК ГОРИТ";
                    subtitle = "Батальон успел перейти реку. В 06:10 в подвал впервые падает дневной свет.";
                    break;
                case EndingType.OrdersAreOrders:
                    title = "КОНЦОВКА: ПРИКАЗ ЕСТЬ ПРИКАЗ";
                    subtitle = "Мост уничтожен вовремя. Фронт удержан, но в эфире пусто.";
                    break;
                case EndingType.FireOnMyself:
                    title = "КОНЦОВКА: ОГОНЬ НА СЕБЯ";
                    subtitle = "Танковая колонна и мост уничтожены. На смену Ларину заступает «Маяк-2».";
                    break;
                case EndingType.Silence:
                    title = "КОНЦОВКА: ТИШИНА";
                    subtitle = "Узел «Маяк» прекратил работу в 04:21. Ефрейтор Ларин числится пропавшим без вести.";
                    break;
                case EndingType.ForeignVoice:
                    title = "КОНЦОВКА: ЧУЖОЙ ГОЛОС";
                    subtitle = "Вы выполняли приказы противника. Шаги на лестнице.";
                    break;
                case EndingType.Address:
                    title = "РАННЯЯ КОНЦОВКА: АДРЕС";
                    subtitle = "Узел «Маяк» прекратил работу в 02:43. Ефрейтор Ларин погиб.";
                    break;
                default:
                    title = "ЖУРНАЛ СВЯЗИ · ИТОГИ СМЕНЫ";
                    subtitle = string.Empty;
                    break;
            }
        }

        private static string BuildJournalSummaryText(EndingType ending, StoryFlagsState flags)
        {
            if (ending == EndingType.Address)
            {
                return "ЛИСТ ЖУРНАЛА СВЯЗИ · УЗЕЛ «МАЯК»\n\n" +
                       "Скворец. Адрес назван. 02:43";
            }

            bool bridgeBlownEarly = flags != null && flags.BridgeBlownEarly;
            bool battalionSaved = ending == EndingType.MayakBurns && !bridgeBlownEarly;
            bool topolAlive = flags != null && flags.GetFlag(StoryFlag.TopolSaved) && battalionSaved;
            bool sorokaAlive = flags == null || flags.GetFlag(StoryFlag.SorokaAlive);
            bool romashkaAlive = battalionSaved;
            bool shiloAlive = flags != null && flags.GetFlag(StoryFlag.ShiloSignalUnderstood);

            string Status(bool alive) => alive ? "на связи" : "на связь не выходит";

            var sb = new StringBuilder();
            sb.AppendLine("ЛИСТ ЖУРНАЛА СВЯЗИ · УЗЕЛ «МАЯК»");
            sb.AppendLine();
            sb.AppendLine($"Ёж         —   {Status(battalionSaved)}   (Ночь 3)");
            sb.AppendLine($"Тополь     —   {Status(topolAlive)}   (Ночь 2–3)");
            sb.AppendLine($"Сорока     —   {Status(sorokaAlive)}   (Ночь 2)");
            sb.AppendLine($"Ромашка    —   {Status(romashkaAlive)}   (Ночь 3)");
            sb.AppendLine($"Шило       —   {Status(shiloAlive)}   (Ночь 3)");
            sb.AppendLine($"Кобра      —   {Status(battalionSaved)}   (Ночь 3)");
            return sb.ToString();
        }

        private void StopActiveRoutine()
        {
            if (_activeCoroutine != null)
            {
                StopCoroutine(_activeCoroutine);
                _activeCoroutine = null;
            }
            if (_summaryRevealCoroutine != null)
            {
                StopCoroutine(_summaryRevealCoroutine);
                _summaryRevealCoroutine = null;
            }
        }

        // =========================================================================
        // СТИЛИЗОВАННЫЙ БЛАНК ЖУРНАЛА СВЯЗИ (ЭКРАН СМЕРТИ И ВСЕХ 5 ФИНАЛОВ)
        // =========================================================================

        private static readonly Color SheetBgColor       = new Color(0.106f, 0.086f, 0.071f, 0.98f); // #1B1612
        private static readonly Color SheetFrameOuter    = new Color(0.898f, 0.604f, 0.220f, 0.85f); // #E59A38
        private static readonly Color SheetFrameInner    = new Color(0.450f, 0.345f, 0.225f, 0.50f);
        private static readonly Color StampRedInk        = new Color(0.788f, 0.251f, 0.220f, 0.96f); // #C94038
        private static readonly Color StampAmberInk      = new Color(0.898f, 0.604f, 0.220f, 0.96f); // #E59A38
        private static readonly Color StampGreenInk      = new Color(0.361f, 0.878f, 0.541f, 0.96f); // #5CE08A
        private static readonly Color SheetInkMain       = new Color(0.935f, 0.885f, 0.780f, 1.00f);
        private static readonly Color SheetInkMuted      = new Color(0.700f, 0.625f, 0.515f, 0.90f);
        private static readonly Color SheetBtnBg         = new Color(0.145f, 0.118f, 0.095f, 0.96f);
        private static readonly Color SheetBtnHoverBg    = new Color(0.260f, 0.190f, 0.105f, 0.98f);
        private static readonly Color SheetBtnBorder     = new Color(0.480f, 0.360f, 0.210f, 0.72f);

        private void ShowStyledJournalSummary(
            EndingType ending,
            StoryFlagsState flags,
            string replayButtonLabel,
            Action onReplayNight,
            Action onRestartAll)
        {
            _isHoldingOpaqueBlack = false;
            _onRestartCallback = onReplayNight;
            _onSecondaryRestartCallback = onRestartAll;

            GameplayInputGate.AcquireBlock(this, hideReticle: false);

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (summaryGroup != null) summaryGroup.SetActive(false);

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.alpha = 1f;
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
            }

            EnsureJournalSheetBuilt();
            if (_journalSheetRoot == null) return;

            _journalSheetRoot.SetActive(true);
            _journalSheetRoot.transform.SetAsLastSibling();

            // Настройка наклонного штампа по типу концовки
            GetStampVisuals(ending, out string stampLabel, out Color stampColor, out float tiltDeg);
            GetEndingHeader(ending, out _, out string subtitle);

            if (_stampContainer != null)
            {
                _stampContainer.localRotation = Quaternion.Euler(0f, 0f, tiltDeg);
            }
            if (_stampBorderImage != null) _stampBorderImage.color = stampColor;
            if (_stampInnerBorderImage != null) _stampInnerBorderImage.color = new Color(stampColor.r, stampColor.g, stampColor.b, 0.65f);
            if (_stampWashImage != null) _stampWashImage.color = new Color(stampColor.r, stampColor.g, stampColor.b, 0.10f);
            if (_stampTitleText != null)
            {
                _stampTitleText.text = stampLabel;
                _stampTitleText.color = stampColor;
            }
            if (_sheetSubtitleText != null)
            {
                _sheetSubtitleText.text = subtitle;
            }

            // Кнопка переигрывания ночи
            if (_sheetReplayNightLabel != null)
            {
                _sheetReplayNightLabel.text = string.IsNullOrWhiteSpace(replayButtonLabel) ? "[ Переиграть ночь ]" : replayButtonLabel;
            }
            if (_sheetReplayNightBtn != null)
            {
                _sheetReplayNightBtn.gameObject.SetActive(onReplayNight != null);
            }

            // Построчный список судеб персонажей (или лаконичная строка для «Адрес»)
            List<string> lines = BuildJournalSummaryLines(ending, flags);
            if (_summaryRevealCoroutine != null)
            {
                StopCoroutine(_summaryRevealCoroutine);
            }
            _summaryRevealCoroutine = StartCoroutine(RevealJournalRowsRoutine(lines, isAddressEnding: ending == EndingType.Address));
        }

        private static void GetStampVisuals(EndingType ending, out string stampText, out Color inkColor, out float tiltDeg)
        {
            switch (ending)
            {
                case EndingType.Address:
                    stampText = "АДРЕС НАЗВАН · УЗЕЛ УНИЧТОЖЕН";
                    inkColor = StampRedInk;
                    tiltDeg = -3.6f;
                    break;
                case EndingType.Silence:
                    stampText = "ТИШИНА · СВЯЗЬ ПОТЕРЯНА";
                    inkColor = StampRedInk;
                    tiltDeg = -3.2f;
                    break;
                case EndingType.ForeignVoice:
                    stampText = "ЧУЖОЙ ГОЛОС · КОМПРОМЕТАЦИЯ";
                    inkColor = StampRedInk;
                    tiltDeg = -3.8f;
                    break;
                case EndingType.MayakBurns:
                    stampText = "МАЯК ГОРИТ · СМЕНА ЗАВЕРШЕНА";
                    inkColor = StampGreenInk;
                    tiltDeg = -2.4f;
                    break;
                case EndingType.OrdersAreOrders:
                    stampText = "ПРИКАЗ ЕСТЬ ПРИКАЗ";
                    inkColor = StampAmberInk;
                    tiltDeg = -2.8f;
                    break;
                case EndingType.FireOnMyself:
                    stampText = "ОГОНЬ НА СЕБЯ · РУБЕЖ УДЕРЖАН";
                    inkColor = StampAmberInk;
                    tiltDeg = -3.0f;
                    break;
                default:
                    stampText = "ИТОГИ СМЕНЫ · УЗЕЛ «МАЯК»";
                    inkColor = StampAmberInk;
                    tiltDeg = -2.2f;
                    break;
            }
        }

        private static List<string> BuildJournalSummaryLines(EndingType ending, StoryFlagsState flags)
        {
            var rows = new List<string>();
            if (ending == EndingType.Address)
            {
                rows.Add("Скворец. Адрес назван. 02:43");
                return rows;
            }

            bool bridgeBlownEarly = flags != null && flags.BridgeBlownEarly;
            bool battalionSaved = ending == EndingType.MayakBurns && !bridgeBlownEarly;
            bool topolAlive = flags != null && flags.GetFlag(StoryFlag.TopolSaved) && battalionSaved;
            bool sorokaAlive = flags == null || flags.GetFlag(StoryFlag.SorokaAlive);
            bool romashkaAlive = battalionSaved;
            bool shiloAlive = flags != null && flags.GetFlag(StoryFlag.ShiloSignalUnderstood);

            string FormatRow(string callsign, bool alive, string nightTag)
            {
                string statusHtml = alive
                    ? "<color=#5CE08A>на связи</color>"
                    : "<color=#C94038>на связь не выходит</color>";
                return $"<b>{callsign}</b>   <color=#7A6852>—</color>   {statusHtml}   <color=#8C7B66><size=85%>({nightTag})</size></color>";
            }

            rows.Add(FormatRow("ЁЖ", battalionSaved, "Ночь 3"));
            rows.Add(FormatRow("ТОПОЛЬ", topolAlive, "Ночь 2–3"));
            rows.Add(FormatRow("СОРОКА", sorokaAlive, "Ночь 2"));
            rows.Add(FormatRow("РОМАШКА", romashkaAlive, "Ночь 3"));
            rows.Add(FormatRow("ШИЛО", shiloAlive, "Ночь 3"));
            rows.Add(FormatRow("КОБРА", battalionSaved, "Ночь 3"));
            return rows;
        }

        private IEnumerator RevealJournalRowsRoutine(List<string> lines, bool isAddressEnding)
        {
            if (_sheetRowsContainer == null) yield break;

            for (int i = 0; i < _spawnedRowTexts.Count; i++)
            {
                if (_spawnedRowTexts[i] != null)
                {
                    Destroy(_spawnedRowTexts[i].gameObject);
                }
            }
            _spawnedRowTexts.Clear();

            TMP_FontAsset font = ResolveUiFont();
            yield return WaitUnscaledSeconds(0.22f);

            for (int i = 0; i < lines.Count; i++)
            {
                GameObject rowGo = new GameObject($"FateRow_{i}", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UnityEngine.UI.LayoutElement));
                rowGo.transform.SetParent(_sheetRowsContainer, false);

                var tmp = rowGo.GetComponent<TextMeshProUGUI>();
                tmp.font = font;
                tmp.text = lines[i];
                tmp.fontSize = isAddressEnding ? 24f : 19f;
                tmp.fontStyle = isAddressEnding ? FontStyles.Bold : FontStyles.Normal;
                tmp.characterSpacing = isAddressEnding ? 2.0f : 1.0f;
                tmp.color = isAddressEnding ? new Color(0.96f, 0.86f, 0.72f, 1f) : SheetInkMain;
                tmp.alignment = isAddressEnding ? TextAlignmentOptions.Center : TextAlignmentOptions.MidlineLeft;
                tmp.raycastTarget = false;

                var le = rowGo.GetComponent<UnityEngine.UI.LayoutElement>();
                le.minHeight = isAddressEnding ? 44f : 32f;
                le.preferredHeight = isAddressEnding ? 44f : 32f;

                _spawnedRowTexts.Add(tmp);
                PlayUiTick(pitch: isAddressEnding ? 0.82f : (0.96f + i * 0.02f), volume: 0.42f);

                // Построчная печать с коротким интервалом
                yield return WaitUnscaledSeconds(0.26f);
            }

            _summaryRevealCoroutine = null;
        }

        private void EnsureJournalSheetBuilt()
        {
            if (_journalSheetRoot != null) return;

            Transform parent = overlayRoot != null ? overlayRoot.transform : transform;
            TMP_FontAsset font = ResolveUiFont();

            // Полноэкранная подложка с виньеткой керосиновой лампы
            _journalSheetRoot = new GameObject("StyledJournalSummaryRoot", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            _journalSheetRoot.transform.SetParent(parent, false);
            var rootRt = _journalSheetRoot.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            var backdropImg = _journalSheetRoot.GetComponent<UnityEngine.UI.Image>();
            backdropImg.sprite = null;
            backdropImg.color = new Color(0.035f, 0.028f, 0.022f, 0.96f);
            backdropImg.raycastTarget = true;

            // Виньетка тёплой керосиновой лампы по краям экрана
            GameObject vigGo = new GameObject("KeroseneVignette", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            vigGo.transform.SetParent(_journalSheetRoot.transform, false);
            var vigRt = vigGo.GetComponent<RectTransform>();
            vigRt.anchorMin = Vector2.zero;
            vigRt.anchorMax = Vector2.one;
            vigRt.offsetMin = Vector2.zero;
            vigRt.offsetMax = Vector2.zero;
            var vigImg = vigGo.GetComponent<UnityEngine.UI.Image>();
            vigImg.sprite = GetOrCreateKeroseneVignetteSprite();
            vigImg.color = Color.white;
            vigImg.raycastTarget = false;

            // Внешняя типографская рамка бланка (#E59A38)
            GameObject cardOuter = new GameObject("JournalCardOuter", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.VerticalLayoutGroup));
            cardOuter.transform.SetParent(_journalSheetRoot.transform, false);
            var cardRt = cardOuter.GetComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.pivot = new Vector2(0.5f, 0.5f);
            cardRt.sizeDelta = new Vector2(780f, 600f);

            var cardOuterImg = cardOuter.GetComponent<UnityEngine.UI.Image>();
            cardOuterImg.sprite = null;
            cardOuterImg.color = SheetFrameOuter;
            var outerVlg = cardOuter.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            outerVlg.padding = new RectOffset(2, 2, 2, 2);
            outerVlg.childControlWidth = true;
            outerVlg.childControlHeight = true;
            outerVlg.childForceExpandWidth = true;
            outerVlg.childForceExpandHeight = true;

            // Тёмный бланк (#1B1612)
            GameObject cardBody = new GameObject("JournalCardBody", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.VerticalLayoutGroup));
            cardBody.transform.SetParent(cardOuter.transform, false);
            var bodyImg = cardBody.GetComponent<UnityEngine.UI.Image>();
            bodyImg.sprite = null;
            bodyImg.color = SheetBgColor;
            var bodyPad = cardBody.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            bodyPad.padding = new RectOffset(8, 8, 8, 8);
            bodyPad.childControlWidth = true;
            bodyPad.childControlHeight = true;
            bodyPad.childForceExpandWidth = true;
            bodyPad.childForceExpandHeight = true;

            // Внутренняя типографская рамка (двойной кант)
            GameObject innerBorder = new GameObject("InnerTypographicBorder", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.VerticalLayoutGroup));
            innerBorder.transform.SetParent(cardBody.transform, false);
            var innerBorderImg = innerBorder.GetComponent<UnityEngine.UI.Image>();
            innerBorderImg.sprite = null;
            innerBorderImg.color = SheetFrameInner;
            var innerBorderVlg = innerBorder.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            innerBorderVlg.padding = new RectOffset(1, 1, 1, 1);
            innerBorderVlg.childControlWidth = true;
            innerBorderVlg.childControlHeight = true;
            innerBorderVlg.childForceExpandWidth = true;
            innerBorderVlg.childForceExpandHeight = true;

            GameObject content = new GameObject("SheetContent", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.VerticalLayoutGroup));
            content.transform.SetParent(innerBorder.transform, false);
            var contentBg = content.GetComponent<UnityEngine.UI.Image>();
            contentBg.sprite = null;
            contentBg.color = SheetBgColor;

            var vlg = content.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            vlg.padding = new RectOffset(36, 36, 24, 24);
            vlg.spacing = 14f;
            vlg.childAlignment = TextAnchor.UpperCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Шапка типографского бланка
            GameObject headerMeta = new GameObject("DocHeader", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UnityEngine.UI.LayoutElement));
            headerMeta.transform.SetParent(content.transform, false);
            var metaTmp = headerMeta.GetComponent<TextMeshProUGUI>();
            metaTmp.font = font;
            metaTmp.text = "ФОРМА № 4-С   ·   ЖУРНАЛ ДЕЖУРНОГО СВЯЗИСТА   ·   УЗЕЛ «МАЯК»";
            metaTmp.fontSize = 12.5f;
            metaTmp.fontStyle = FontStyles.Bold;
            metaTmp.characterSpacing = 3.2f;
            metaTmp.color = SheetInkMuted;
            metaTmp.alignment = TextAlignmentOptions.Center;
            metaTmp.raycastTarget = false;
            var metaLe = headerMeta.GetComponent<UnityEngine.UI.LayoutElement>();
            metaLe.minHeight = 20f;

            CreateSheetRule(content.transform, SheetFrameInner);

            // Наклонный «штамп» концовки
            GameObject stampHolder = new GameObject("StampHolder", typeof(RectTransform), typeof(UnityEngine.UI.LayoutElement));
            stampHolder.transform.SetParent(content.transform, false);
            var stampHolderLe = stampHolder.GetComponent<UnityEngine.UI.LayoutElement>();
            stampHolderLe.minHeight = 76f;
            stampHolderLe.preferredHeight = 76f;

            GameObject stampOuter = new GameObject("EndingStamp", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            stampOuter.transform.SetParent(stampHolder.transform, false);
            _stampContainer = stampOuter.GetComponent<RectTransform>();
            _stampContainer.anchorMin = new Vector2(0.5f, 0.5f);
            _stampContainer.anchorMax = new Vector2(0.5f, 0.5f);
            _stampContainer.pivot = new Vector2(0.5f, 0.5f);
            _stampContainer.sizeDelta = new Vector2(560f, 58f);
            _stampBorderImage = stampOuter.GetComponent<UnityEngine.UI.Image>();
            _stampBorderImage.sprite = null;
            _stampBorderImage.color = StampRedInk;
            _stampBorderImage.raycastTarget = false;

            GameObject stampCut = new GameObject("StampCut", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            stampCut.transform.SetParent(stampOuter.transform, false);
            var cutRt = stampCut.GetComponent<RectTransform>();
            cutRt.anchorMin = Vector2.zero;
            cutRt.anchorMax = Vector2.one;
            cutRt.offsetMin = new Vector2(3f, 3f);
            cutRt.offsetMax = new Vector2(-3f, -3f);
            var cutImg = stampCut.GetComponent<UnityEngine.UI.Image>();
            cutImg.sprite = null;
            cutImg.color = SheetBgColor;
            cutImg.raycastTarget = false;

            GameObject stampInner = new GameObject("StampInnerBorder", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            stampInner.transform.SetParent(stampCut.transform, false);
            var innerRt = stampInner.GetComponent<RectTransform>();
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(2f, 2f);
            innerRt.offsetMax = new Vector2(-2f, -2f);
            _stampInnerBorderImage = stampInner.GetComponent<UnityEngine.UI.Image>();
            _stampInnerBorderImage.sprite = null;
            _stampInnerBorderImage.color = StampRedInk;
            _stampInnerBorderImage.raycastTarget = false;

            GameObject stampWash = new GameObject("StampWash", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            stampWash.transform.SetParent(stampInner.transform, false);
            var washRt = stampWash.GetComponent<RectTransform>();
            washRt.anchorMin = Vector2.zero;
            washRt.anchorMax = Vector2.one;
            washRt.offsetMin = new Vector2(1.5f, 1.5f);
            washRt.offsetMax = new Vector2(-1.5f, -1.5f);
            _stampWashImage = stampWash.GetComponent<UnityEngine.UI.Image>();
            _stampWashImage.sprite = null;
            _stampWashImage.color = new Color(StampRedInk.r, StampRedInk.g, StampRedInk.b, 0.10f);
            _stampWashImage.raycastTarget = false;

            GameObject stampLblGo = new GameObject("StampTitle", typeof(RectTransform), typeof(TextMeshProUGUI));
            stampLblGo.transform.SetParent(stampWash.transform, false);
            var stampLblRt = stampLblGo.GetComponent<RectTransform>();
            stampLblRt.anchorMin = Vector2.zero;
            stampLblRt.anchorMax = Vector2.one;
            stampLblRt.offsetMin = new Vector2(12f, 2f);
            stampLblRt.offsetMax = new Vector2(-12f, -2f);
            _stampTitleText = stampLblGo.GetComponent<TextMeshProUGUI>();
            _stampTitleText.font = font;
            _stampTitleText.fontSize = 21f;
            _stampTitleText.fontStyle = FontStyles.Bold;
            _stampTitleText.characterSpacing = 3.6f;
            _stampTitleText.alignment = TextAlignmentOptions.Center;
            _stampTitleText.raycastTarget = false;

            // Краткая сводка под штампом
            GameObject subGo = new GameObject("EndingSubtitle", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UnityEngine.UI.LayoutElement));
            subGo.transform.SetParent(content.transform, false);
            _sheetSubtitleText = subGo.GetComponent<TextMeshProUGUI>();
            _sheetSubtitleText.font = font;
            _sheetSubtitleText.fontSize = 15.5f;
            _sheetSubtitleText.fontStyle = FontStyles.Italic;
            _sheetSubtitleText.color = SheetInkMuted;
            _sheetSubtitleText.alignment = TextAlignmentOptions.Center;
            _sheetSubtitleText.raycastTarget = false;
            var subLe = subGo.GetComponent<UnityEngine.UI.LayoutElement>();
            subLe.minHeight = 36f;

            CreateSheetRule(content.transform, new Color(SheetFrameOuter.r, SheetFrameOuter.g, SheetFrameOuter.b, 0.30f));

            // Контейнер построчного списка судеб
            GameObject rowsGo = new GameObject("FateRowsContainer", typeof(RectTransform), typeof(UnityEngine.UI.VerticalLayoutGroup), typeof(UnityEngine.UI.LayoutElement));
            rowsGo.transform.SetParent(content.transform, false);
            var rowsVlg = rowsGo.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            rowsVlg.padding = new RectOffset(28, 28, 6, 6);
            rowsVlg.spacing = 6f;
            rowsVlg.childAlignment = TextAnchor.MiddleCenter;
            rowsVlg.childControlWidth = true;
            rowsVlg.childControlHeight = true;
            rowsVlg.childForceExpandWidth = true;
            rowsVlg.childForceExpandHeight = false;
            var rowsLe = rowsGo.GetComponent<UnityEngine.UI.LayoutElement>();
            rowsLe.minHeight = 230f;
            rowsLe.flexibleHeight = 1f;
            _sheetRowsContainer = rowsGo.transform;

            CreateSheetRule(content.transform, SheetFrameInner);

            // Нижняя панель кнопок: [ Переиграть ночь ] [ Начать заново ] [ Выход ]
            GameObject btnRow = new GameObject("ButtonsRow", typeof(RectTransform), typeof(UnityEngine.UI.HorizontalLayoutGroup), typeof(UnityEngine.UI.LayoutElement));
            btnRow.transform.SetParent(content.transform, false);
            var btnHlg = btnRow.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            btnHlg.spacing = 14f;
            btnHlg.childAlignment = TextAnchor.MiddleCenter;
            btnHlg.childControlWidth = true;
            btnHlg.childControlHeight = true;
            btnHlg.childForceExpandWidth = true;
            btnHlg.childForceExpandHeight = false;
            var btnRowLe = btnRow.GetComponent<UnityEngine.UI.LayoutElement>();
            btnRowLe.minHeight = 44f;
            btnRowLe.preferredHeight = 44f;

            _sheetReplayNightBtn = CreateSheetButton(btnRow.transform, "[ Переиграть ночь ]", font, out _sheetReplayNightLabel, () =>
            {
                PlayUiTick(1.02f, 0.65f);
                OnRestartRequested?.Invoke();
                _onRestartCallback?.Invoke();
            });

            _sheetRestartAllBtn = CreateSheetButton(btnRow.transform, "[ Начать заново ]", font, out _, () =>
            {
                PlayUiTick(0.95f, 0.65f);
                if (_onSecondaryRestartCallback != null)
                {
                    _onSecondaryRestartCallback.Invoke();
                }
                else
                {
                    GameplayInputGate.ReleaseBlock(this);
                    SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                }
            });

            _sheetQuitBtn = CreateSheetButton(btnRow.transform, "[ Выход ]", font, out _, () =>
            {
                PlayUiTick(0.86f, 0.65f);
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });

            _journalSheetRoot.SetActive(false);
        }

        private static void CreateSheetRule(Transform parent, Color color)
        {
            GameObject rule = new GameObject("Rule", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.LayoutElement));
            rule.transform.SetParent(parent, false);
            var img = rule.GetComponent<UnityEngine.UI.Image>();
            img.sprite = null;
            img.color = color;
            img.raycastTarget = false;
            var le = rule.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minHeight = 1f;
            le.preferredHeight = 1f;
        }

        private static UnityEngine.UI.Button CreateSheetButton(
            Transform parent,
            string text,
            TMP_FontAsset font,
            out TMP_Text labelOut,
            Action onClick)
        {
            GameObject go = new GameObject(
                $"SheetBtn_{text}",
                typeof(RectTransform),
                typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.Button),
                typeof(UnityEngine.UI.LayoutElement),
                typeof(JournalSheetButtonHover));
            go.transform.SetParent(parent, false);

            var borderImg = go.GetComponent<UnityEngine.UI.Image>();
            borderImg.sprite = null;
            borderImg.color = SheetBtnBorder;

            var le = go.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minHeight = 42f;
            le.preferredHeight = 42f;
            le.flexibleWidth = 1f;

            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            fillGo.transform.SetParent(go.transform, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = new Vector2(1.5f, 1.5f);
            fillRt.offsetMax = new Vector2(-1.5f, -1.5f);
            var fillImg = fillGo.GetComponent<UnityEngine.UI.Image>();
            fillImg.sprite = null;
            fillImg.color = SheetBtnBg;
            fillImg.raycastTarget = false;

            GameObject lblGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(fillGo.transform, false);
            var lblRt = lblGo.GetComponent<RectTransform>();
            lblRt.anchorMin = Vector2.zero;
            lblRt.anchorMax = Vector2.one;
            lblRt.offsetMin = new Vector2(8f, 2f);
            lblRt.offsetMax = new Vector2(-8f, -2f);

            var tmp = lblGo.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = 15.5f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.characterSpacing = 1.6f;
            tmp.color = SheetInkMain;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            labelOut = tmp;

            var btn = go.GetComponent<UnityEngine.UI.Button>();
            btn.transition = UnityEngine.UI.Selectable.Transition.None;
            btn.targetGraphic = borderImg;
            btn.onClick.AddListener(() => onClick?.Invoke());

            var hover = go.GetComponent<JournalSheetButtonHover>();
            hover.Configure(fillImg, borderImg, tmp, SheetBtnBg, SheetBtnHoverBg, SheetBtnBorder, SheetFrameOuter, SheetInkMain, new Color(1f, 0.94f, 0.78f, 1f));

            return btn;
        }

        private TMP_FontAsset ResolveUiFont()
        {
            if (journalRowsText != null && journalRowsText.font != null) return journalRowsText.font;
            if (endingTitleText != null && endingTitleText.font != null) return endingTitleText.font;
            if (typewriterText != null && typewriterText.font != null) return typewriterText.font;
            return TMP_Settings.defaultFontAsset;
        }

        private void PlayUiTick(float pitch, float volume)
        {
            if (_uiTickSource == null)
            {
                GameObject sfxGo = new GameObject("JournalUiTickSfx");
                sfxGo.transform.SetParent(transform, false);
                _uiTickSource = sfxGo.AddComponent<AudioSource>();
                _uiTickSource.playOnAwake = false;
                _uiTickSource.loop = false;
                _uiTickSource.spatialBlend = 0f;
            }

            AudioClip click = ProceduralRadioAudio.GetRelayClick();
            if (click != null)
            {
                _uiTickSource.pitch = pitch;
                _uiTickSource.PlayOneShot(click, volume);
            }
        }

        private static Sprite GetOrCreateKeroseneVignetteSprite()
        {
            if (_cachedVignetteSprite != null) return _cachedVignetteSprite;

            const int size = 128;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    // Тёплое янтарное свечение керосиновой лампы в центре + глубокая тёмная виньетка по краям
                    float warmCenter = Mathf.Clamp01(1f - r * 1.05f) * 0.14f;
                    float darkEdge = Mathf.SmoothStep(0.55f, 1.38f, r) * 0.78f;
                    if (darkEdge > warmCenter)
                    {
                        pixels[y * size + x] = new Color(0.02f, 0.014f, 0.010f, darkEdge);
                    }
                    else
                    {
                        pixels[y * size + x] = new Color(0.90f, 0.58f, 0.20f, warmCenter);
                    }
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, true);
            _cachedVignetteSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _cachedVignetteSprite;
        }

        private sealed class JournalSheetButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private UnityEngine.UI.Image _bg;
            private UnityEngine.UI.Image _border;
            private TMP_Text _label;
            private Color _normalBg, _hoverBg, _normalBorder, _hoverBorder, _normalText, _hoverText;

            public void Configure(
                UnityEngine.UI.Image bg,
                UnityEngine.UI.Image border,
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

        private static bool WasSkipPressed()
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard kb = Keyboard.current;
            return kb != null && (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame);
#else
            return Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.Return);
#endif
        }
    }
}
