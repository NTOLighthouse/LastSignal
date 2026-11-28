using System;
using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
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
        private Action _onRestartCallback;
        private Action _onSecondaryRestartCallback;
        private bool _isHoldingOpaqueBlack;
        private UnityEngine.UI.Image _flashOverlayImage;
        private AudioSource _endingVoiceSource;
        private UnityEngine.UI.Button _secondaryRestartButton;

        public event Action OnContinueRequested;
        public event Action OnRestartRequested;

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
        /// Показывает финальный титр ночи на чёрном экране: сначала печатает основной текст,
        /// после паузы выводит подзаголовок следующей ночи (например, «Ночь вторая. Чужие голоса»).
        /// </summary>
        public Coroutine ShowNightClosingCard(
            string mainText,
            string subtitleText,
            float subtitleDelaySeconds,
            float holdAfterSubtitleSeconds,
            bool fadeOutAtEnd,
            Action onFinished = null)
        {
            StopActiveRoutine();
            _activeCoroutine = StartCoroutine(NightClosingCardRoutine(
                mainText ?? string.Empty,
                subtitleText ?? string.Empty,
                subtitleDelaySeconds,
                holdAfterSubtitleSeconds,
                fadeOutAtEnd,
                onFinished));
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

            // 4. Экран итогов: лист журнала с одной строкой и кнопка «Переиграть Ночь 2».
            GameplayInputGate.AcquireBlock(this, hideReticle: false);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (summaryGroup != null) summaryGroup.SetActive(true);

            if (endingTitleText != null) endingTitleText.text = "РАННЯЯ КОНЦОВКА · «АДРЕС»";
            if (endingSubtitleText != null) endingSubtitleText.text = "Узел „Маяк“ прекратил работу в 02:43. Ефрейтор Ларин погиб.";
            if (journalRowsText != null)
            {
                journalRowsText.text = "ЛИСТ ЖУРНАЛА СВЯЗИ · УЗЕЛ «МАЯК»\n\nСкворец. Адрес назван. 02:43";
            }

            if (restartButton != null)
            {
                TMP_Text btnLabel = restartButton.GetComponentInChildren<TMP_Text>(true);
                if (btnLabel != null) btnLabel.text = "Переиграть Ночь 2";
            }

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
                subtitleUI.ShowLine(speaker, color, text, null, targetRevealDuration: dur, isItalic: isItalic);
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
            _isHoldingOpaqueBlack = false;
            _onRestartCallback = onReplayNight3;
            _onSecondaryRestartCallback = onRestartNight1;

            GameplayInputGate.AcquireBlock(this, hideReticle: false);

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (summaryGroup != null) summaryGroup.SetActive(true);

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.alpha = 1f;
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
            }

            GetEndingHeader(ending, out string title, out string subtitle);
            if (endingTitleText != null) endingTitleText.text = title;
            if (endingSubtitleText != null) endingSubtitleText.text = subtitle;
            if (journalRowsText != null) journalRowsText.text = BuildJournalSummaryText(ending, flags);

            if (restartButton != null)
            {
                TMP_Text lbl1 = restartButton.GetComponentInChildren<TMP_Text>(true);
                if (lbl1 != null) lbl1.text = "Переиграть Ночь 3";

                EnsureSecondaryRestartButton();
                if (_secondaryRestartButton != null)
                {
                    _secondaryRestartButton.gameObject.SetActive(onRestartNight1 != null);
                }
            }
        }

        private void EnsureSecondaryRestartButton()
        {
            if (_secondaryRestartButton != null || restartButton == null) return;
            _secondaryRestartButton = Instantiate(restartButton, restartButton.transform.parent);
            _secondaryRestartButton.gameObject.name = "RestartNight1Button";
            TMP_Text lbl = _secondaryRestartButton.GetComponentInChildren<TMP_Text>(true);
            if (lbl != null) lbl.text = "Начать с Ночи 1";
            _secondaryRestartButton.onClick.RemoveAllListeners();
            _secondaryRestartButton.onClick.AddListener(() => _onSecondaryRestartCallback?.Invoke());
        }

        public void ShowEndingAndSummary(EndingType ending, StoryFlagsState flags, Action onRestart)
        {
            StopActiveRoutine();
            _isHoldingOpaqueBlack = false;
            _onRestartCallback = onRestart;

            // Блокируем игровой мир, но оставляем прицел/курсор видимым для нажатия кнопки перезапуска.
            GameplayInputGate.AcquireBlock(this, hideReticle: false);

            if (overlayRoot != null) overlayRoot.SetActive(true);
            if (typewriterGroup != null) typewriterGroup.SetActive(false);
            if (summaryGroup != null) summaryGroup.SetActive(true);

            if (overlayCanvasGroup != null)
            {
                overlayCanvasGroup.alpha = 1f;
                overlayCanvasGroup.blocksRaycasts = true;
                overlayCanvasGroup.interactable = true;
            }

            GetEndingHeader(ending, out string title, out string subtitle);
            if (endingTitleText != null) endingTitleText.text = title;
            if (endingSubtitleText != null) endingSubtitleText.text = subtitle;
            if (journalRowsText != null) journalRowsText.text = BuildJournalSummaryText(ending, flags);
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
            Action onFinished)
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
