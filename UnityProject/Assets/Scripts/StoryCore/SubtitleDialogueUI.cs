using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Модель отображения одного варианта ответа Ларина в UI субтитров.
    /// </summary>
    public sealed class SubtitleChoiceView
    {
        public int Index;
        public string Text;
        public bool Interactable;
        public string LockedReason;
    }

    /// <summary>
    /// Компактный атмосферный UI субтитров в духе Metro 2033:
    /// - полупрозрачное дымчатое тёмное облако без жёстких рамок в самом низу экрана (не перекрывает книгу);
    /// - посимвольное появление ВСЕХ текстов (имя говорящего, реплика, подсказка действия, варианты ответа);
    /// - кликабельные подсвеченные слова ([текст|id]) через нативные TMP-ссылки;
    /// - мгновенное скрытие/возврат без потери прогресса при паузе выдёргиванием штекера.
    /// </summary>
    public sealed class SubtitleDialogueUI : MonoBehaviour, IPointerClickHandler
    {
        private static readonly Regex KeywordTokenRegex = new Regex(@"\[([^|\]]+)\|([^\]]+)\]", RegexOptions.Compiled);

        [Header("Ссылки на элементы UI (uGUI + TMP)")]
        [SerializeField] private UnityEngine.CanvasGroup rootCanvasGroup;
        [SerializeField] private UnityEngine.GameObject subtitlePanel;
        [SerializeField] private TMP_Text speakerNameText;
        [SerializeField] private TMP_Text subtitleBodyText;

        [Header("Подсказка действия")]
        [SerializeField] private UnityEngine.GameObject actionHintPanel;
        [SerializeField] private TMP_Text actionHintText;

        [Header("Панель выборов Ларина")]
        [SerializeField] private UnityEngine.Transform choicesContainer;
        [SerializeField] private UnityEngine.UI.Button choiceButtonTemplate;

        [Header("Посимвольное появление текста (Typewriter)")]
        [Tooltip("Базовая скорость печати субтитров (символов в секунду), если реплика без озвучки.")]
        [SerializeField, Min(8f)] private float defaultCharactersPerSecond = 44f;
        [SerializeField, Min(15f)] private float choiceCharactersPerSecond = 85f;
        [SerializeField, Min(15f)] private float hintCharactersPerSecond = 55f;

        [Header("Цвета кликабельных слов в субтитрах")]
        [SerializeField] private string keywordHighlightHex = "#F5C257";
        [SerializeField] private string keywordRecordedHex = "#9AD69A";

        [Header("Плавность проявления облака")]
        [SerializeField, Min(1f)] private float fadeSpeed = 12f;

        [Header("Процедурные радио-бипы (если нет voiceClip)")]
        [SerializeField] private RadioVoiceBlipSynth voiceBlipSynth;

        private readonly Dictionary<string, string> _currentLineKeywords = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<UnityEngine.UI.Button> _spawnedChoiceButtons = new List<UnityEngine.UI.Button>();
        private readonly List<TMP_Text> _spawnedChoiceLabels = new List<TMP_Text>();

        private string _lastRawSubtitle = string.Empty;
        private bool _lastIsItalic;
        private Func<string, bool> _lastKeywordRecordedCheck;
        private float _radioClarity01 = 1f;
        private int _lastGarbleBucket = 10;
        private float _targetAlpha;
        private bool _pausedHidden;
        private bool _savedSubtitleVisibleBeforePause;
        private bool _savedChoicesVisibleBeforePause;
        private bool _savedFireMissionVisibleBeforePause;
        private string _savedActionHintBeforePause = string.Empty;
        private bool _savedActionHintVisibleBeforePause;
        private Canvas _parentCanvas;
        private AudioSource _uiSfxSource;

        // Состояние радио-бипов текущей реплики
        private bool _currentLineHasVoiceClip;
        private RadioVoiceBlipSynth.VoiceProfileId _currentVoiceProfile = RadioVoiceBlipSynth.VoiceProfileId.Default;
        private int _blipCharCounter;
        private int _blipNextStep = 2;

        // UI сборки сообщения для «Грома» (Звонок 1.3 — бланк корректировки огня)
        private GameObject _fireMissionPanel;
        private readonly List<(string code, UnityEngine.UI.Button btn, UnityEngine.UI.Image bg, UnityEngine.UI.Image border, TMP_Text label, FireMissionButtonHover hover)> _squareButtons = new List<(string, UnityEngine.UI.Button, UnityEngine.UI.Image, UnityEngine.UI.Image, TMP_Text, FireMissionButtonHover)>();
        private readonly List<(bool oneShell, UnityEngine.UI.Button btn, UnityEngine.UI.Image bg, UnityEngine.UI.Image border, TMP_Text label, FireMissionButtonHover hover)> _ammoButtons = new List<(bool, UnityEngine.UI.Button, UnityEngine.UI.Image, UnityEngine.UI.Image, TMP_Text, FireMissionButtonHover)>();
        private UnityEngine.UI.Button _fireMissionSubmitBtn;
        private UnityEngine.UI.Image _fireMissionSubmitBg;
        private UnityEngine.UI.Image _fireMissionSubmitBorder;
        private TMP_Text _fireMissionSubmitLabel;
        private FireMissionButtonHover _fireMissionSubmitHover;
        private string _selectedSquareCode;
        private bool? _selectedOneShell;
        private Action<string, bool> _onFireMissionSubmitted;

        // Текущее состояние посимвольной печати (с учётом весов знаков препинания под длину AudioClip)
        private float[] _charCumulativeTimes;
        private float _bodyElapsedTime;
        private float _bodyRevealDuration;
        private int _bodyVisibleChars;
        private int _bodyTotalChars;

        private float _speakerRevealProgress;
        private int _speakerTotalChars;

        private float _hintRevealProgress;
        private int _hintTotalChars;

        private float _choicesRevealTime;

        public bool IsLineRevealFinished => _bodyTotalChars <= 0 || _bodyVisibleChars >= _bodyTotalChars;

        /// <summary>Вызывается при клике игрока по подсвеченному слову в субтитрах (keywordId, displayText).</summary>
        public event Action<string, string> OnKeywordClicked;

        /// <summary>Вызывается при выборе кнопки ответа Ларина (index).</summary>
        public event Action<int> OnChoiceSelected;

        /// <summary>Вызывается при клике по субтитрам, когда строка уже полностью напечатана (для пропуска без озвучки).</summary>
        public event Action OnSubtitleAdvanceClicked;

        private void Awake()
        {
            _parentCanvas = GetComponentInParent<Canvas>();
            EnsureVoiceBlipSynth();
            EnsureUiSfxSource();

            if (choiceButtonTemplate != null)
            {
                choiceButtonTemplate.gameObject.SetActive(false);
            }

            if (speakerNameText != null)
            {
                speakerNameText.raycastTarget = false;
            }

            if (actionHintText != null)
            {
                actionHintText.raycastTarget = false;
            }

            if (actionHintPanel != null)
            {
                foreach (var g in actionHintPanel.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                {
                    g.raycastTarget = false;
                }
            }

            SetSubtitleRaycasts(false);
            HideAll();
            if (rootCanvasGroup != null)
            {
                rootCanvasGroup.alpha = 0f;
                rootCanvasGroup.blocksRaycasts = false;
                rootCanvasGroup.interactable = false;
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;

            if (rootCanvasGroup != null)
            {
                bool hasPauseHint = _pausedHidden && actionHintPanel != null && actionHintPanel.activeSelf;
                float desiredAlpha = (_pausedHidden && !hasPauseHint) ? 0f : _targetAlpha;
                if (!Mathf.Approximately(rootCanvasGroup.alpha, desiredAlpha))
                {
                    rootCanvasGroup.alpha = Mathf.MoveTowards(rootCanvasGroup.alpha, desiredAlpha, dt * fadeSpeed);
                }

                bool interactive = !_pausedHidden && rootCanvasGroup.alpha > 0.05f;
                rootCanvasGroup.blocksRaycasts = interactive;
                rootCanvasGroup.interactable = interactive;
            }

            if (_pausedHidden)
            {
                return;
            }

            UpdateTypewriterReveals(dt);
            UpdateAdvanceInput();
            UpdateAdvanceIndicator(dt);
        }

        // ---------- Продолжение диалога по запросу игрока ----------
        private const int HintMaxShows = 3;
        private static readonly Color AdvanceAmber = new Color(0.898f, 0.604f, 0.220f, 1f); // #E59A38

        private bool _awaitingAdvance;
        private TMP_Text _advanceIndicator;
        private float _indicatorPhase;
        private int _advanceHintShownCount;
        private bool _hintCountedThisLine;
        private bool _showTeachHintThisLine;

        /// <summary>Сбрасывает счётчики подсказок обучения (для нового старта / «Начать заново»).</summary>
        public void ResetTutorialHints()
        {
            _advanceHintShownCount = 0;
            _hintCountedThisLine = false;
            _showTeachHintThisLine = false;
            _awaitingAdvance = false;
            _indicatorPhase = 0f;
        }

        /// <summary>Включает/выключает индикатор «▸» и приём Пробела/ПКМ как продолжения.</summary>
        public void SetAwaitingAdvance(bool awaiting)
        {
            if (_awaitingAdvance == awaiting) return;
            _awaitingAdvance = awaiting;
            if (awaiting)
            {
                _indicatorPhase = 0f;
                if (!_hintCountedThisLine)
                {
                    _hintCountedThisLine = true;
                    _showTeachHintThisLine = _advanceHintShownCount < HintMaxShows;
                    if (_showTeachHintThisLine) _advanceHintShownCount++;
                }
            }
        }

        private void SetSubtitleRaycasts(bool on)
        {
            if (subtitleBodyText != null) subtitleBodyText.raycastTarget = on;
            if (subtitlePanel != null)
            {
                foreach (UnityEngine.UI.Graphic g in subtitlePanel.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
                {
                    if (g == _advanceIndicator) continue;
                    if (g == speakerNameText) { g.raycastTarget = false; continue; }
                    g.raycastTarget = on;
                }
            }
            if (_advanceIndicator != null) _advanceIndicator.raycastTarget = false;
        }

        private void EnsureAdvanceIndicator()
        {
            if (_advanceIndicator != null || subtitlePanel == null || subtitleBodyText == null) return;
            var go = new GameObject("AdvanceIndicator", typeof(RectTransform));
            go.transform.SetParent(subtitlePanel.transform, false);
            _advanceIndicator = go.AddComponent<TextMeshProUGUI>();
            _advanceIndicator.font = subtitleBodyText.font;
            _advanceIndicator.fontSize = 22f;
            _advanceIndicator.alignment = TextAlignmentOptions.BottomRight;
            _advanceIndicator.richText = true;
            _advanceIndicator.raycastTarget = false;
            _advanceIndicator.color = new Color(AdvanceAmber.r, AdvanceAmber.g, AdvanceAmber.b, 0f);
            RectTransform rt = _advanceIndicator.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-18f, 8f);
            rt.sizeDelta = new Vector2(320f, 30f);
            _advanceIndicator.text = "▸";
        }

        private void UpdateAdvanceIndicator(float dt)
        {
            bool show = _awaitingAdvance && subtitlePanel != null && subtitlePanel.activeSelf && IsLineRevealFinished;
            if (show) EnsureAdvanceIndicator();
            if (_advanceIndicator == null) return;

            if (!show)
            {
                if (_advanceIndicator.color.a > 0f)
                {
                    Color c = _advanceIndicator.color; c.a = 0f; _advanceIndicator.color = c;
                }
                return;
            }

            _indicatorPhase += dt;
            float pulse = 0.55f + 0.45f * Mathf.Sin(_indicatorPhase * 4.2f);
            _advanceIndicator.color = new Color(AdvanceAmber.r, AdvanceAmber.g, AdvanceAmber.b, pulse);
            string hint = _showTeachHintThisLine && _indicatorPhase < 4f
                ? "<size=75%><color=#E8DEC8>ЛКМ по титрам — далее</color></size>  ▸"
                : "▸";
            if (_advanceIndicator.text != hint) _advanceIndicator.text = hint;
        }

        private void UpdateAdvanceInput()
        {
            if (!_awaitingAdvance && IsLineRevealFinished) return;
            if (subtitlePanel == null || !subtitlePanel.activeSelf) return;
            if (_spawnedChoiceButtons.Count > 0 || (_fireMissionPanel != null && _fireMissionPanel.activeSelf)) return;
            if (GameplayInputGate.IsBlocked) return;

            bool pressed = false;
#if ENABLE_INPUT_SYSTEM
            var kb = UnityEngine.InputSystem.Keyboard.current;
            var mouse = UnityEngine.InputSystem.Mouse.current;
            if (kb != null && kb.spaceKey.wasPressedThisFrame) pressed = true;
            // ПКМ — только когда курсор над плашкой титров (иначе ПКМ выходит из фокуса книги/письма/шнура).
            if (!pressed && mouse != null && mouse.rightButton.wasPressedThisFrame)
            {
                RectTransform rt = subtitlePanel.transform as RectTransform;
                Camera cam = (_parentCanvas != null && _parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay) ? _parentCanvas.worldCamera : null;
                if (rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, mouse.position.ReadValue(), cam)) pressed = true;
            }
#else
            if (Input.GetKeyDown(KeyCode.Space)) pressed = true;
            if (!pressed && Input.GetMouseButtonDown(1))
            {
                RectTransform rt = subtitlePanel.transform as RectTransform;
                if (rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, Input.mousePosition, null)) pressed = true;
            }
#endif
            if (!pressed) return;

            if (!IsLineRevealFinished) CompleteLineRevealImmediate();
            else OnSubtitleAdvanceClicked?.Invoke();
        }

        /// <summary>
        /// Показывает реплику абонента с плавным посимвольным появлением (адаптирует скорость под длительность озвучки).
        /// </summary>
        public void ShowLine(
            string speakerName,
            Color speakerColor,
            string rawSubtitleText,
            Func<string, bool> isKeywordRecorded,
            float targetRevealDuration = 0f,
            bool isItalic = false,
            bool hasVoiceClip = false,
            string callId = null,
            string nodeId = null,
            string lineId = null)
        {
            _lastRawSubtitle = rawSubtitleText ?? string.Empty;
            _lastIsItalic = isItalic;
            _lastKeywordRecordedCheck = isKeywordRecorded;
            _currentLineHasVoiceClip = hasVoiceClip;
            _currentVoiceProfile = RadioVoiceBlipSynth.ResolveProfile(speakerName, callId, nodeId, lineId);
            _blipCharCounter = 0;
            _blipNextStep = 2;
            _targetAlpha = 1f;
            _awaitingAdvance = false;
            _hintCountedThisLine = false;
            _showTeachHintThisLine = false;

            if (subtitlePanel != null)
            {
                subtitlePanel.SetActive(true);
            }
            SetSubtitleRaycasts(true);

            if (speakerNameText != null)
            {
                string cleanSpeaker = string.IsNullOrWhiteSpace(speakerName) ? string.Empty : $"·  {speakerName.ToUpperInvariant()}";
                speakerNameText.text = cleanSpeaker;
                speakerNameText.color = speakerColor;
                speakerNameText.gameObject.SetActive(!string.IsNullOrWhiteSpace(speakerName));
                speakerNameText.ForceMeshUpdate();
                _speakerTotalChars = speakerNameText.textInfo.characterCount;
                _speakerRevealProgress = 0f;
                speakerNameText.maxVisibleCharacters = 0;
            }

            RenderFormattedSubtitle(isKeywordRecorded, resetTypewriter: true, targetRevealDuration: targetRevealDuration);
        }

        /// <summary>
        /// Задаёт текущую разборчивость радиосигнала (0..1). При низкой разборчивости часть букв
        /// в субтитрах заменяется на помехи («…» / «—»), а при подстройке радио текст плавно проясняется.
        /// </summary>
        public void SetRadioClarity(float clarity01)
        {
            float clamped = Mathf.Clamp01(clarity01);
            int bucket = clamped >= 0.85f ? 10 : Mathf.FloorToInt(clamped * 10f);
            _radioClarity01 = clamped;

            if (bucket != _lastGarbleBucket)
            {
                _lastGarbleBucket = bucket;
                if (!string.IsNullOrEmpty(_lastRawSubtitle))
                {
                    RenderFormattedSubtitle(_lastKeywordRecordedCheck, resetTypewriter: false, targetRevealDuration: 0f);
                }
            }
        }

        /// <summary>
        /// Мгновенно допечатывает текущую строку субтитров целиком (не обрывая голос).
        /// </summary>
        public void CompleteLineRevealImmediate()
        {
            if (speakerNameText != null)
            {
                _speakerRevealProgress = _speakerTotalChars;
                speakerNameText.maxVisibleCharacters = _speakerTotalChars;
            }

            if (subtitleBodyText != null)
            {
                _bodyElapsedTime = _bodyRevealDuration;
                _bodyVisibleChars = _bodyTotalChars;
                subtitleBodyText.maxVisibleCharacters = _bodyTotalChars;
            }
        }

        /// <summary>
        /// Временно прячет или возвращает UI субтитров при выдёргивании/обратном подключении штекера
        /// без сброса текста, выбора и прогресса печати.
        /// </summary>
        public void SetPausedHidden(bool hidden)
        {
            SetDisconnectedPauseHint(hidden, string.Empty);
        }

        /// <summary>
        /// Ставит UI субтитров на паузу при обрыве линии, показывая понятную подсказку о возврате шнура
        /// и полностью восстанавливая состояние (субтитры, кнопки выбора, панель сборки) при возврате.
        /// </summary>
        public void SetDisconnectedPauseHint(bool paused, string reconnectHintText)
        {
            if (paused)
            {
                if (!_pausedHidden)
                {
                    _savedSubtitleVisibleBeforePause = subtitlePanel != null && subtitlePanel.activeSelf;
                    _savedChoicesVisibleBeforePause = choicesContainer != null && choicesContainer.gameObject.activeSelf;
                    _savedFireMissionVisibleBeforePause = _fireMissionPanel != null && _fireMissionPanel.activeSelf;
                    _savedActionHintVisibleBeforePause = actionHintPanel != null && actionHintPanel.activeSelf;
                    _savedActionHintBeforePause = actionHintText != null ? actionHintText.text : string.Empty;
                }

                _pausedHidden = true;

                if (subtitlePanel != null) subtitlePanel.SetActive(false);
                SetSubtitleRaycasts(false);
                if (choicesContainer != null) choicesContainer.gameObject.SetActive(false);
                if (_fireMissionPanel != null) _fireMissionPanel.SetActive(false);

                if (!string.IsNullOrWhiteSpace(reconnectHintText))
                {
                    _targetAlpha = 1f;
                    ShowActionHintImmediate(reconnectHintText);
                }
            }
            else
            {
                if (!_pausedHidden) return;
                _pausedHidden = false;

                if (subtitlePanel != null) subtitlePanel.SetActive(_savedSubtitleVisibleBeforePause);
                SetSubtitleRaycasts(_savedSubtitleVisibleBeforePause);
                if (choicesContainer != null) choicesContainer.gameObject.SetActive(_savedChoicesVisibleBeforePause);
                if (_fireMissionPanel != null) _fireMissionPanel.SetActive(_savedFireMissionVisibleBeforePause);

                if (_savedActionHintVisibleBeforePause && !string.IsNullOrWhiteSpace(_savedActionHintBeforePause))
                {
                    ShowActionHintImmediate(_savedActionHintBeforePause);
                }
                else
                {
                    HideActionHint();
                }
            }
        }

        private void ShowActionHintImmediate(string text)
        {
            if (actionHintPanel == null || actionHintText == null) return;
            actionHintPanel.SetActive(true);
            actionHintText.text = text;
            actionHintText.ForceMeshUpdate();
            _hintTotalChars = actionHintText.textInfo.characterCount;
            _hintRevealProgress = _hintTotalChars;
            actionHintText.maxVisibleCharacters = _hintTotalChars;
        }

        /// <summary>
        /// Обновляет цвет кликабельного слова (жёлтое -> записанное зелёное) без перезапуска печати текста.
        /// </summary>
        public void RefreshRecordedKeywords(Func<string, bool> isKeywordRecorded)
        {
            if (!string.IsNullOrEmpty(_lastRawSubtitle))
            {
                RenderFormattedSubtitle(isKeywordRecorded, resetTypewriter: false, targetRevealDuration: 0f);
            }
        }

        public void ShowChoices(IReadOnlyList<SubtitleChoiceView> choices)
        {
            HideChoices();
            if (choices == null || choices.Count == 0 || choicesContainer == null || choiceButtonTemplate == null)
            {
                return;
            }

            _targetAlpha = 1f;
            _choicesRevealTime = 0f;
            choicesContainer.gameObject.SetActive(true);

            for (int i = 0; i < choices.Count; i++)
            {
                SubtitleChoiceView view = choices[i];
                UnityEngine.UI.Button btn = Instantiate(choiceButtonTemplate, choicesContainer);
                btn.gameObject.name = $"ChoiceBtn_{i}";
                btn.gameObject.SetActive(true);
                btn.interactable = view.Interactable;

                TMP_Text label = btn.GetComponentInChildren<TMP_Text>(true);
                if (label != null)
                {
                    label.text = view.Interactable
                        ? $"—  {view.Text}"
                        : $"[×]  {view.Text}  <color=#9E8B74><i>({view.LockedReason})</i></color>";
                    label.color = view.Interactable
                        ? new Color(0.96f, 0.91f, 0.80f, 1f)
                        : new Color(0.62f, 0.56f, 0.48f, 0.78f);
                    label.ForceMeshUpdate();
                    label.maxVisibleCharacters = 0;
                    _spawnedChoiceLabels.Add(label);
                }

                int capturedIndex = view.Index;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => OnChoiceSelected?.Invoke(capturedIndex));
                _spawnedChoiceButtons.Add(btn);
            }
        }

        public void HideChoices()
        {
            for (int i = 0; i < _spawnedChoiceButtons.Count; i++)
            {
                if (_spawnedChoiceButtons[i] != null)
                {
                    Destroy(_spawnedChoiceButtons[i].gameObject);
                }
            }
            _spawnedChoiceButtons.Clear();
            _spawnedChoiceLabels.Clear();

            if (choicesContainer != null)
            {
                choicesContainer.gameObject.SetActive(false);
            }
        }

        public void ShowActionHint(string hintText)
        {
            if (actionHintPanel == null || actionHintText == null)
            {
                return;
            }

            bool hasHint = !string.IsNullOrWhiteSpace(hintText);
            actionHintPanel.SetActive(hasHint);
            if (hasHint)
            {
                _targetAlpha = 1f;
                actionHintText.text = hintText;
                actionHintText.ForceMeshUpdate();
                _hintTotalChars = actionHintText.textInfo.characterCount;
                _hintRevealProgress = 0f;
                actionHintText.maxVisibleCharacters = 0;
            }
        }

        public void HideActionHint()
        {
            if (actionHintPanel != null)
            {
                actionHintPanel.SetActive(false);
            }
        }

        public void ShowFireMissionAssembly(
            bool hasSquareInJournal,
            bool hasAmmoInJournal,
            Action<string, bool> onSubmitted)
        {
            EnsureFireMissionPanelBuilt();
            if (_fireMissionPanel == null)
            {
                return;
            }

            _onFireMissionSubmitted = onSubmitted;
            _selectedSquareCode = null;
            _selectedOneShell = null;
            _targetAlpha = 1f;

            for (int i = 0; i < _squareButtons.Count; i++)
            {
                var item = _squareButtons[i];
                bool inJournal = item.code == "16-Б" && hasSquareInJournal;
                item.label.text = inJournal
                    ? $"{item.code}  <color={keywordRecordedHex}>[в журнале]</color>"
                    : item.code;
            }

            for (int i = 0; i < _ammoButtons.Count; i++)
            {
                var item = _ammoButtons[i];
                string baseText = item.oneShell ? "Один снаряд" : "Три снаряда";
                bool inJournal = item.oneShell && hasAmmoInJournal;
                item.label.text = inJournal
                    ? $"{baseText}  <color={keywordRecordedHex}>[в журнале]</color>"
                    : baseText;
            }

            RefreshFireMissionVisuals();
            _fireMissionPanel.SetActive(true);
        }

        public void HideFireMissionAssembly()
        {
            _onFireMissionSubmitted = null;
            if (_fireMissionPanel != null)
            {
                _fireMissionPanel.SetActive(false);
            }
        }

        public void HideAll()
        {
            _targetAlpha = 0f;
            _pausedHidden = false;
            _lastRawSubtitle = string.Empty;
            _lastIsItalic = false;
            _lastKeywordRecordedCheck = null;
            _radioClarity01 = 1f;
            _lastGarbleBucket = 10;
            _currentLineKeywords.Clear();
            HideChoices();
            HideFireMissionAssembly();
            HideActionHint();

            _awaitingAdvance = false;
            if (subtitlePanel != null)
            {
                subtitlePanel.SetActive(false);
            }
            SetSubtitleRaycasts(false);
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (_pausedHidden || subtitleBodyText == null)
            {
                return;
            }

            // Не перехватываем клики по кнопкам выборов или панели сборки сообщения.
            GameObject hitGo = eventData.pointerCurrentRaycast.gameObject;
            if (hitGo != null)
            {
                if (choicesContainer != null && hitGo.transform.IsChildOf(choicesContainer))
                {
                    return;
                }
                if (_fireMissionPanel != null && hitGo.transform.IsChildOf(_fireMissionPanel.transform))
                {
                    return;
                }
            }

            if (_currentLineKeywords.Count > 0)
            {
                Camera uiCamera = (_parentCanvas != null && _parentCanvas.renderMode != RenderMode.ScreenSpaceOverlay)
                    ? _parentCanvas.worldCamera
                    : null;

                int linkIndex = TMP_TextUtilities.FindIntersectingLink(subtitleBodyText, eventData.position, uiCamera);
                if (linkIndex >= 0)
                {
                    TMP_LinkInfo linkInfo = subtitleBodyText.textInfo.linkInfo[linkIndex];
                    string keywordId = linkInfo.GetLinkID();
                    if (!string.IsNullOrEmpty(keywordId))
                    {
                        string display = _currentLineKeywords.TryGetValue(keywordId, out string cached)
                            ? cached
                            : linkInfo.GetLinkText();
                        OnKeywordClicked?.Invoke(keywordId, display);
                    }
                    return;
                }
            }

            // Клик по самой строке субтитров: 1-й клик мгновенно допечатывает, 2-й пропускает строку без озвучки.
            if (!IsLineRevealFinished)
            {
                CompleteLineRevealImmediate();
            }
            else
            {
                OnSubtitleAdvanceClicked?.Invoke();
            }
        }

        private void UpdateTypewriterReveals(float dt)
        {
            if (speakerNameText != null && _speakerRevealProgress < _speakerTotalChars)
            {
                _speakerRevealProgress = Mathf.Min(_speakerTotalChars, _speakerRevealProgress + dt * 75f);
                speakerNameText.maxVisibleCharacters = Mathf.CeilToInt(_speakerRevealProgress);
            }

            if (subtitleBodyText != null && _bodyVisibleChars < _bodyTotalChars)
            {
                int prevVisible = _bodyVisibleChars;
                _bodyElapsedTime += dt;
                if (_charCumulativeTimes != null && _charCumulativeTimes.Length >= _bodyTotalChars + 1)
                {
                    while (_bodyVisibleChars < _bodyTotalChars && _charCumulativeTimes[_bodyVisibleChars + 1] <= _bodyElapsedTime)
                    {
                        _bodyVisibleChars++;
                    }
                }
                else
                {
                    float frac = _bodyRevealDuration > 0.01f ? Mathf.Clamp01(_bodyElapsedTime / _bodyRevealDuration) : 1f;
                    _bodyVisibleChars = Mathf.Clamp(Mathf.CeilToInt(frac * _bodyTotalChars), 0, _bodyTotalChars);
                }

                subtitleBodyText.maxVisibleCharacters = _bodyVisibleChars;

                // Процедурные радио-бипы: СТРОГО ТОЛЬКО если у реплики нет озвучки (voiceClip == null).
                if (!_currentLineHasVoiceClip && _bodyVisibleChars > prevVisible && voiceBlipSynth != null)
                {
                    TMP_CharacterInfo[] charInfos = subtitleBodyText.textInfo.characterInfo;
                    int maxLen = charInfos != null ? charInfos.Length : 0;
                    for (int i = prevVisible; i < _bodyVisibleChars; i++)
                    {
                        if (i < 0 || i >= maxLen) continue;
                        char ch = charInfos[i].character;
                        if (!char.IsLetterOrDigit(ch)) continue;

                        _blipCharCounter++;
                        if (_blipCharCounter >= _blipNextStep)
                        {
                            _blipCharCounter = 0;
                            _blipNextStep = _blipNextStep == 2 ? 3 : 2;
                            voiceBlipSynth.PlayBlip(_currentVoiceProfile, _radioClarity01, ch);
                        }
                    }
                }
            }

            if (actionHintText != null && actionHintPanel != null && actionHintPanel.activeSelf && _hintRevealProgress < _hintTotalChars)
            {
                _hintRevealProgress = Mathf.Min(_hintTotalChars, _hintRevealProgress + dt * hintCharactersPerSecond);
                actionHintText.maxVisibleCharacters = Mathf.CeilToInt(_hintRevealProgress);
            }

            if (_spawnedChoiceLabels.Count > 0)
            {
                _choicesRevealTime += dt;
                for (int i = 0; i < _spawnedChoiceLabels.Count; i++)
                {
                    TMP_Text lbl = _spawnedChoiceLabels[i];
                    if (lbl == null) continue;
                    float localTime = Mathf.Max(0f, _choicesRevealTime - i * 0.08f);
                    int total = lbl.textInfo.characterCount;
                    int vis = Mathf.Clamp(Mathf.CeilToInt(localTime * choiceCharactersPerSecond), 0, total);
                    if (lbl.maxVisibleCharacters != vis)
                    {
                        lbl.maxVisibleCharacters = vis;
                    }
                }
            }
        }

        private void RenderFormattedSubtitle(Func<string, bool> isKeywordRecorded, bool resetTypewriter, float targetRevealDuration)
        {
            _currentLineKeywords.Clear();
            if (subtitleBodyText == null)
            {
                return;
            }

            bool isGarbled = _radioClarity01 < 0.85f;
            string formatted = KeywordTokenRegex.Replace(_lastRawSubtitle, match =>
            {
                string visibleWord = match.Groups[1].Value.Trim();
                string keywordId = match.Groups[2].Value.Trim();
                _currentLineKeywords[keywordId] = visibleWord;

                bool recorded = isKeywordRecorded != null && isKeywordRecorded(keywordId);
                string hex = recorded ? keywordRecordedHex : keywordHighlightHex;
                string suffix = recorded ? " [+]" : string.Empty;
                string displayWord = isGarbled ? GarblePlainText(visibleWord, _radioClarity01, match.Index) : visibleWord;
                return $"<link=\"{keywordId}\"><color={hex}><u><b>{displayWord}{suffix}</b></u></color></link>";
            });

            if (isGarbled)
            {
                formatted = GarblePreservingRichTags(formatted, _radioClarity01);
            }

            bool wasComplete = !resetTypewriter && IsLineRevealFinished;
            float prevFraction = (!resetTypewriter && _bodyRevealDuration > 0.01f)
                ? Mathf.Clamp01(_bodyElapsedTime / _bodyRevealDuration)
                : 0f;

            subtitleBodyText.text = _lastIsItalic ? $"<i>{formatted}</i>" : formatted;
            subtitleBodyText.ForceMeshUpdate();
            _bodyTotalChars = subtitleBodyText.textInfo.characterCount;

            if (resetTypewriter)
            {
                _bodyElapsedTime = 0f;
                _bodyVisibleChars = 0;
                subtitleBodyText.maxVisibleCharacters = 0;

                float fallbackDur = _bodyTotalChars > 0
                    ? Mathf.Max(0.4f, _bodyTotalChars / Mathf.Max(8f, defaultCharactersPerSecond))
                    : 0.4f;
                _bodyRevealDuration = targetRevealDuration > 0.05f ? targetRevealDuration : fallbackDur;
                BuildPunctuationWeightedSchedule(_bodyRevealDuration);
            }
            else if (wasComplete)
            {
                BuildPunctuationWeightedSchedule(Mathf.Max(0.25f, _bodyRevealDuration));
                _bodyElapsedTime = _bodyRevealDuration;
                _bodyVisibleChars = _bodyTotalChars;
                subtitleBodyText.maxVisibleCharacters = _bodyTotalChars;
            }
            else
            {
                BuildPunctuationWeightedSchedule(Mathf.Max(0.25f, _bodyRevealDuration));
                _bodyElapsedTime = prevFraction * _bodyRevealDuration;
                _bodyVisibleChars = Mathf.Clamp(Mathf.CeilToInt(prevFraction * _bodyTotalChars), 0, _bodyTotalChars);
                subtitleBodyText.maxVisibleCharacters = _bodyVisibleChars;
            }
        }

        private void BuildPunctuationWeightedSchedule(float totalDuration)
        {
            if (_bodyTotalChars <= 0 || subtitleBodyText == null)
            {
                _charCumulativeTimes = null;
                return;
            }

            _charCumulativeTimes = new float[_bodyTotalChars + 1];
            _charCumulativeTimes[0] = 0f;

            TMP_CharacterInfo[] charInfos = subtitleBodyText.textInfo.characterInfo;
            float totalWeight = 0f;

            for (int i = 0; i < _bodyTotalChars; i++)
            {
                char ch = (charInfos != null && i < charInfos.Length) ? charInfos[i].character : 'a';
                float w = GetCharacterTimingWeight(ch);
                totalWeight += w;
                _charCumulativeTimes[i + 1] = totalWeight;
            }

            float invTotal = totalWeight > 0.001f ? (totalDuration / totalWeight) : 0f;
            for (int i = 1; i <= _bodyTotalChars; i++)
            {
                _charCumulativeTimes[i] *= invTotal;
            }
        }

        private static float GetCharacterTimingWeight(char ch)
        {
            if (char.IsWhiteSpace(ch)) return 0.55f;
            return ch switch
            {
                ',' or ';' or ':' => 3.2f,
                '.' or '?' or '!' or '…' or '—' => 5.5f,
                _ => 1.0f
            };
        }

        private static string GarblePreservingRichTags(string richText, float clarity01)
        {
            if (string.IsNullOrEmpty(richText)) return richText;
            var sb = new System.Text.StringBuilder(richText.Length);
            bool insideTag = false;
            int visibleIdx = 0;
            float garbleProb = Mathf.Clamp01((0.85f - clarity01) / 0.85f) * 0.72f;

            for (int i = 0; i < richText.Length; i++)
            {
                char c = richText[i];
                if (c == '<')
                {
                    insideTag = true;
                    sb.Append(c);
                    continue;
                }
                if (c == '>')
                {
                    insideTag = false;
                    sb.Append(c);
                    continue;
                }
                if (insideTag || !char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                    continue;
                }

                visibleIdx++;
                int hash = ((visibleIdx * 73856093) ^ 19349663) & 0x7FFFFFFF;
                float roll = (hash % 1000) / 1000f;
                if (roll < garbleProb)
                {
                    sb.Append((hash & 3) == 0 ? '—' : ((hash & 3) == 1 ? '…' : '·'));
                }
                else
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static string GarblePlainText(string text, float clarity01, int seedOffset)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var chars = text.ToCharArray();
            float garbleProb = Mathf.Clamp01((0.85f - clarity01) / 0.85f) * 0.72f;
            for (int i = 0; i < chars.Length; i++)
            {
                if (!char.IsLetterOrDigit(chars[i])) continue;
                int hash = (((i + seedOffset + 1) * 73856093) ^ 83492791) & 0x7FFFFFFF;
                if ((hash % 1000) / 1000f < garbleProb)
                {
                    chars[i] = (hash & 1) == 0 ? '…' : '—';
                }
            }
            return new string(chars);
        }

        private void EnsureVoiceBlipSynth()
        {
            if (voiceBlipSynth == null)
            {
                voiceBlipSynth = GetComponent<RadioVoiceBlipSynth>();
            }
            if (voiceBlipSynth == null)
            {
                voiceBlipSynth = FindFirstObjectByType<RadioVoiceBlipSynth>();
            }
            if (voiceBlipSynth == null)
            {
                voiceBlipSynth = gameObject.AddComponent<RadioVoiceBlipSynth>();
            }
        }

        private void EnsureUiSfxSource()
        {
            if (_uiSfxSource != null)
            {
                return;
            }

            GameObject sfxObj = new GameObject("SubtitleUISfx");
            sfxObj.transform.SetParent(transform, false);
            _uiSfxSource = sfxObj.AddComponent<AudioSource>();
            _uiSfxSource.playOnAwake = false;
            _uiSfxSource.loop = false;
            _uiSfxSource.spatialBlend = 0f;
            _uiSfxSource.volume = 0.65f;
        }

        private void PlayRelayClick(float pitch = 1f, float volumeScale = 0.72f)
        {
            EnsureUiSfxSource();
            if (_uiSfxSource == null) return;
            AudioClip click = ProceduralRadioAudio.GetRelayClick();
            if (click == null) return;
            _uiSfxSource.pitch = pitch;
            _uiSfxSource.PlayOneShot(click, volumeScale);
        }

        // Палитра «Тёплая тревога» для военного бланка корректировки огня
        private static readonly Color FmBunkerBg       = new Color(0.082f, 0.071f, 0.059f, 0.92f); // #15120F @ 0.92
        private static readonly Color FmAmberBorder    = new Color(0.898f, 0.604f, 0.220f, 0.95f); // #E59A38
        private static readonly Color FmCrimsonAccent  = new Color(0.788f, 0.251f, 0.220f, 0.98f); // #C94038
        private static readonly Color FmCrimsonStripBg = new Color(0.320f, 0.095f, 0.085f, 0.92f);
        private static readonly Color FmBtnNormalBg    = new Color(0.125f, 0.106f, 0.088f, 0.96f);
        private static readonly Color FmBtnHoverBg     = new Color(0.240f, 0.178f, 0.100f, 0.98f);
        private static readonly Color FmBtnSelectedBg  = new Color(0.330f, 0.225f, 0.095f, 0.98f);
        private static readonly Color FmBtnDimBorder   = new Color(0.420f, 0.310f, 0.170f, 0.65f);
        private static readonly Color FmSubmitIdleBg   = new Color(0.145f, 0.118f, 0.105f, 0.72f);
        private static readonly Color FmSubmitReadyBg  = new Color(0.560f, 0.165f, 0.145f, 0.98f);
        private static readonly Color FmSubmitHoverBg  = new Color(0.740f, 0.225f, 0.195f, 1.00f);
        private static readonly Color FmTextPrimary    = new Color(0.955f, 0.905f, 0.805f, 1.00f);
        private static readonly Color FmTextMuted      = new Color(0.760f, 0.680f, 0.560f, 0.92f);
        private static readonly Color FmTextDisabled   = new Color(0.550f, 0.490f, 0.430f, 0.65f);

        private void EnsureFireMissionPanelBuilt()
        {
            if (_fireMissionPanel != null)
            {
                return;
            }

            TMP_FontAsset font = subtitleBodyText != null ? subtitleBodyText.font : TMP_Settings.defaultFontAsset;

            // Внешняя тонкая янтарная рамка (#E59A38) вокруг полупрозрачной подложки бункера (#15120F)
            _fireMissionPanel = new GameObject(
                "FireMissionAssemblyPanel",
                typeof(RectTransform),
                typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.VerticalLayoutGroup),
                typeof(UnityEngine.UI.LayoutElement));
            _fireMissionPanel.transform.SetParent(transform, false);
            _fireMissionPanel.transform.SetAsFirstSibling();

            var outerBorderImg = _fireMissionPanel.GetComponent<UnityEngine.UI.Image>();
            outerBorderImg.sprite = null;
            outerBorderImg.color = FmAmberBorder;
            outerBorderImg.raycastTarget = true;

            var outerVlg = _fireMissionPanel.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            outerVlg.padding = new RectOffset(2, 2, 2, 2);
            outerVlg.spacing = 0f;
            outerVlg.childAlignment = TextAnchor.MiddleCenter;
            outerVlg.childControlWidth = true;
            outerVlg.childControlHeight = true;
            outerVlg.childForceExpandWidth = true;
            outerVlg.childForceExpandHeight = true;

            var le = _fireMissionPanel.GetComponent<UnityEngine.UI.LayoutElement>();
            le.preferredWidth = 780f;

            // Внутренняя подложка бункера (#15120F, альфа 0.92)
            GameObject innerGo = new GameObject(
                "BunkerBody",
                typeof(RectTransform),
                typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.VerticalLayoutGroup));
            innerGo.transform.SetParent(_fireMissionPanel.transform, false);

            var panelBg = innerGo.GetComponent<UnityEngine.UI.Image>();
            panelBg.sprite = null;
            panelBg.color = FmBunkerBg;
            panelBg.raycastTarget = true;

            var vlg = innerGo.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            vlg.padding = new RectOffset(22, 22, 16, 18);
            vlg.spacing = 12f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Красная полоса заголовка (#C94038) — «КОРРЕКТИРОВКА ОГНЯ / ВЫБОР КВАДРАТА»
            CreateFireMissionHeaderBanner(innerGo.transform, font);

            // Тонкий янтарный разделитель
            CreateHairlineDivider(innerGo.transform, new Color(FmAmberBorder.r, FmAmberBorder.g, FmAmberBorder.b, 0.35f));

            // Строка выбора квадрата
            Transform sqRow = CreateAssemblyRow(innerGo.transform, "КВАДРАТ", font);
            string[] squares = { "16-Б", "16-В", "15-Б" };
            _squareButtons.Clear();
            for (int i = 0; i < squares.Length; i++)
            {
                string sq = squares[i];
                CreateOptionButton(
                    sqRow,
                    sq,
                    font,
                    out UnityEngine.UI.Button btn,
                    out UnityEngine.UI.Image bg,
                    out UnityEngine.UI.Image border,
                    out TMP_Text lbl,
                    out FireMissionButtonHover hover,
                    minHeight: 42f);
                btn.onClick.AddListener(() =>
                {
                    _selectedSquareCode = sq;
                    PlayRelayClick(1.06f, 0.72f);
                    RefreshFireMissionVisuals();
                });
                _squareButtons.Add((sq, btn, bg, border, lbl, hover));
            }

            // Строка выбора расхода снарядов
            Transform ammoRow = CreateAssemblyRow(innerGo.transform, "РАСХОД", font);
            _ammoButtons.Clear();
            CreateOptionButton(
                ammoRow,
                "ОДИН СНАРЯД",
                font,
                out UnityEngine.UI.Button btnOne,
                out UnityEngine.UI.Image bgOne,
                out UnityEngine.UI.Image borderOne,
                out TMP_Text lblOne,
                out FireMissionButtonHover hoverOne,
                minHeight: 42f);
            btnOne.onClick.AddListener(() =>
            {
                _selectedOneShell = true;
                PlayRelayClick(0.98f, 0.72f);
                RefreshFireMissionVisuals();
            });
            _ammoButtons.Add((true, btnOne, bgOne, borderOne, lblOne, hoverOne));

            CreateOptionButton(
                ammoRow,
                "ТРИ СНАРЯДА",
                font,
                out UnityEngine.UI.Button btnThree,
                out UnityEngine.UI.Image bgThree,
                out UnityEngine.UI.Image borderThree,
                out TMP_Text lblThree,
                out FireMissionButtonHover hoverThree,
                minHeight: 42f);
            btnThree.onClick.AddListener(() =>
            {
                _selectedOneShell = false;
                PlayRelayClick(0.92f, 0.72f);
                RefreshFireMissionVisuals();
            });
            _ammoButtons.Add((false, btnThree, bgThree, borderThree, lblThree, hoverThree));

            // Тонкий разделитель перед кнопкой подтверждения
            CreateHairlineDivider(innerGo.transform, new Color(FmCrimsonAccent.r, FmCrimsonAccent.g, FmCrimsonAccent.b, 0.40f));

            // Кнопка подтверждения с красным акцентом (#C94038)
            CreateOptionButton(
                innerGo.transform,
                "ПЕРЕДАТЬ КООРДИНАТЫ «ГРОМУ»",
                font,
                out _fireMissionSubmitBtn,
                out _fireMissionSubmitBg,
                out _fireMissionSubmitBorder,
                out _fireMissionSubmitLabel,
                out _fireMissionSubmitHover,
                minHeight: 46f);
            _fireMissionSubmitLabel.fontStyle = FontStyles.Bold;
            _fireMissionSubmitLabel.characterSpacing = 3.2f;
            _fireMissionSubmitBtn.onClick.AddListener(() =>
            {
                if (!string.IsNullOrEmpty(_selectedSquareCode) && _selectedOneShell.HasValue)
                {
                    PlayRelayClick(0.84f, 0.88f);
                    string sq = _selectedSquareCode;
                    bool one = _selectedOneShell.Value;
                    Action<string, bool> cb = _onFireMissionSubmitted;
                    HideFireMissionAssembly();
                    cb?.Invoke(sq, one);
                }
            });

            _fireMissionPanel.SetActive(false);
        }

        private void RefreshFireMissionVisuals()
        {
            for (int i = 0; i < _squareButtons.Count; i++)
            {
                var item = _squareButtons[i];
                bool selected = item.code == _selectedSquareCode;
                item.hover.SetPalette(
                    normalBg: selected ? FmBtnSelectedBg : FmBtnNormalBg,
                    hoverBg: selected ? FmBtnSelectedBg : FmBtnHoverBg,
                    normalBorder: selected ? FmAmberBorder : FmBtnDimBorder,
                    hoverBorder: FmAmberBorder,
                    interactive: true);
                item.label.color = selected ? new Color(1f, 0.93f, 0.74f, 1f) : FmTextPrimary;
            }

            for (int i = 0; i < _ammoButtons.Count; i++)
            {
                var item = _ammoButtons[i];
                bool selected = _selectedOneShell.HasValue && _selectedOneShell.Value == item.oneShell;
                item.hover.SetPalette(
                    normalBg: selected ? FmBtnSelectedBg : FmBtnNormalBg,
                    hoverBg: selected ? FmBtnSelectedBg : FmBtnHoverBg,
                    normalBorder: selected ? FmAmberBorder : FmBtnDimBorder,
                    hoverBorder: FmAmberBorder,
                    interactive: true);
                item.label.color = selected ? new Color(1f, 0.93f, 0.74f, 1f) : FmTextPrimary;
            }

            bool ready = !string.IsNullOrEmpty(_selectedSquareCode) && _selectedOneShell.HasValue;
            if (_fireMissionSubmitBtn != null)
            {
                _fireMissionSubmitBtn.interactable = ready;
            }
            if (_fireMissionSubmitHover != null)
            {
                _fireMissionSubmitHover.SetPalette(
                    normalBg: ready ? FmSubmitReadyBg : FmSubmitIdleBg,
                    hoverBg: ready ? FmSubmitHoverBg : FmSubmitIdleBg,
                    normalBorder: ready ? FmCrimsonAccent : new Color(FmCrimsonAccent.r, FmCrimsonAccent.g, FmCrimsonAccent.b, 0.30f),
                    hoverBorder: ready ? new Color(1f, 0.42f, 0.36f, 1f) : new Color(FmCrimsonAccent.r, FmCrimsonAccent.g, FmCrimsonAccent.b, 0.30f),
                    interactive: ready);
            }
            if (_fireMissionSubmitLabel != null)
            {
                _fireMissionSubmitLabel.color = ready ? Color.white : FmTextDisabled;
            }
        }

        private static void CreateFireMissionHeaderBanner(Transform parent, TMP_FontAsset font)
        {
            GameObject strip = new GameObject(
                "HeaderStrip",
                typeof(RectTransform),
                typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.HorizontalLayoutGroup),
                typeof(UnityEngine.UI.LayoutElement));
            strip.transform.SetParent(parent, false);

            var stripImg = strip.GetComponent<UnityEngine.UI.Image>();
            stripImg.sprite = null;
            stripImg.color = FmCrimsonStripBg;
            stripImg.raycastTarget = false;

            var stripLe = strip.GetComponent<UnityEngine.UI.LayoutElement>();
            stripLe.minHeight = 38f;
            stripLe.preferredHeight = 38f;

            var hlg = strip.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(0, 14, 0, 0);
            hlg.spacing = 12f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;

            // Красная сигнальная полоса слева (#C94038)
            GameObject bar = new GameObject("RedAccentBar", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.LayoutElement));
            bar.transform.SetParent(strip.transform, false);
            var barImg = bar.GetComponent<UnityEngine.UI.Image>();
            barImg.sprite = null;
            barImg.color = FmCrimsonAccent;
            barImg.raycastTarget = false;
            var barLe = bar.GetComponent<UnityEngine.UI.LayoutElement>();
            barLe.minWidth = 6f;
            barLe.preferredWidth = 6f;

            // Заголовок бланка
            GameObject titleGo = new GameObject("Title", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UnityEngine.UI.LayoutElement));
            titleGo.transform.SetParent(strip.transform, false);
            var tmp = titleGo.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = "КОРРЕКТИРОВКА ОГНЯ  /  ВЫБОР КВАДРАТА";
            tmp.fontSize = 17f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.characterSpacing = 3.0f;
            tmp.color = new Color(0.98f, 0.88f, 0.78f, 1f);
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.raycastTarget = false;
            var titleLe = titleGo.GetComponent<UnityEngine.UI.LayoutElement>();
            titleLe.flexibleWidth = 1f;

            // Метка адресата справа
            GameObject tagGo = new GameObject("CallsignTag", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UnityEngine.UI.LayoutElement));
            tagGo.transform.SetParent(strip.transform, false);
            var tagTmp = tagGo.GetComponent<TextMeshProUGUI>();
            tagTmp.font = font;
            tagTmp.text = "ПОЗЫВНОЙ: ГРОМ";
            tagTmp.fontSize = 13f;
            tagTmp.fontStyle = FontStyles.Bold;
            tagTmp.characterSpacing = 2.0f;
            tagTmp.color = FmAmberBorder;
            tagTmp.alignment = TextAlignmentOptions.MidlineRight;
            tagTmp.raycastTarget = false;
            var tagLe = tagGo.GetComponent<UnityEngine.UI.LayoutElement>();
            tagLe.minWidth = 150f;
        }

        private static void CreateHairlineDivider(Transform parent, Color color)
        {
            GameObject line = new GameObject("Divider", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.LayoutElement));
            line.transform.SetParent(parent, false);
            var img = line.GetComponent<UnityEngine.UI.Image>();
            img.sprite = null;
            img.color = color;
            img.raycastTarget = false;
            var le = line.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minHeight = 1f;
            le.preferredHeight = 1f;
        }

        private static Transform CreateAssemblyRow(Transform parent, string rowTitle, TMP_FontAsset font)
        {
            GameObject row = new GameObject($"Row_{rowTitle}", typeof(RectTransform), typeof(UnityEngine.UI.HorizontalLayoutGroup));
            row.transform.SetParent(parent, false);
            var hlg = row.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = false;

            GameObject lblGo = new GameObject("RowLabel", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(UnityEngine.UI.LayoutElement));
            lblGo.transform.SetParent(row.transform, false);
            var tmp = lblGo.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = rowTitle;
            tmp.fontSize = 15f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.characterSpacing = 2.5f;
            tmp.color = FmTextMuted;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.raycastTarget = false;
            var le = lblGo.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minWidth = 110f;
            le.preferredWidth = 110f;
            le.flexibleWidth = 0f;

            return row.transform;
        }

        private static void CreateOptionButton(
            Transform parent,
            string text,
            TMP_FontAsset font,
            out UnityEngine.UI.Button button,
            out UnityEngine.UI.Image background,
            out UnityEngine.UI.Image border,
            out TMP_Text label,
            out FireMissionButtonHover hover,
            float minHeight = 40f)
        {
            // Внешняя рамка кнопки (никаких дефолтных белых спрайтов Unity!)
            GameObject go = new GameObject(
                $"Btn_{text}",
                typeof(RectTransform),
                typeof(UnityEngine.UI.Image),
                typeof(UnityEngine.UI.Button),
                typeof(UnityEngine.UI.LayoutElement),
                typeof(FireMissionButtonHover));
            go.transform.SetParent(parent, false);

            border = go.GetComponent<UnityEngine.UI.Image>();
            border.sprite = null;
            border.color = FmBtnDimBorder;

            var le = go.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minHeight = minHeight;
            le.preferredHeight = minHeight;
            le.flexibleWidth = 1f;

            // Внутреннее поле кнопки (отступ 1.5px под рамку)
            GameObject fillGo = new GameObject("Fill", typeof(RectTransform), typeof(UnityEngine.UI.Image));
            fillGo.transform.SetParent(go.transform, false);
            var fillRt = fillGo.GetComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = new Vector2(1.5f, 1.5f);
            fillRt.offsetMax = new Vector2(-1.5f, -1.5f);

            background = fillGo.GetComponent<UnityEngine.UI.Image>();
            background.sprite = null;
            background.color = FmBtnNormalBg;
            background.raycastTarget = false;

            button = go.GetComponent<UnityEngine.UI.Button>();
            button.transition = UnityEngine.UI.Selectable.Transition.None;
            button.targetGraphic = border;

            GameObject lblGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(fillGo.transform, false);
            var lblRt = lblGo.GetComponent<RectTransform>();
            lblRt.anchorMin = Vector2.zero;
            lblRt.anchorMax = Vector2.one;
            lblRt.offsetMin = new Vector2(10f, 4f);
            lblRt.offsetMax = new Vector2(-10f, -4f);

            var tmp = lblGo.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = 16f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.characterSpacing = 1.6f;
            tmp.color = FmTextPrimary;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            label = tmp;

            hover = go.GetComponent<FireMissionButtonHover>();
            hover.Bind(background, border);
        }

        private sealed class FireMissionButtonHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
        {
            private UnityEngine.UI.Image _bg;
            private UnityEngine.UI.Image _border;
            private Color _normalBg;
            private Color _hoverBg;
            private Color _normalBorder;
            private Color _hoverBorder;
            private bool _interactive = true;
            private bool _hovered;

            public void Bind(UnityEngine.UI.Image bg, UnityEngine.UI.Image border)
            {
                _bg = bg;
                _border = border;
            }

            public void SetPalette(Color normalBg, Color hoverBg, Color normalBorder, Color hoverBorder, bool interactive)
            {
                _normalBg = normalBg;
                _hoverBg = hoverBg;
                _normalBorder = normalBorder;
                _hoverBorder = hoverBorder;
                _interactive = interactive;
                if (!interactive) _hovered = false;
                Apply();
            }

            public void OnPointerEnter(PointerEventData eventData)
            {
                if (!_interactive) return;
                _hovered = true;
                Apply();
            }

            public void OnPointerExit(PointerEventData eventData)
            {
                _hovered = false;
                Apply();
            }

            private void OnDisable()
            {
                _hovered = false;
                Apply();
            }

            private void Apply()
            {
                if (_bg != null) _bg.color = (_hovered && _interactive) ? _hoverBg : _normalBg;
                if (_border != null) _border.color = (_hovered && _interactive) ? _hoverBorder : _normalBorder;
            }
        }
    }
}
