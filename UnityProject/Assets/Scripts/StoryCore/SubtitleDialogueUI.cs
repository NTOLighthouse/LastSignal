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

        // UI сборки сообщения для «Грома» (Звонок 1.3)
        private GameObject _fireMissionPanel;
        private readonly List<(string code, UnityEngine.UI.Button btn, UnityEngine.UI.Image bg, TMP_Text label)> _squareButtons = new List<(string, UnityEngine.UI.Button, UnityEngine.UI.Image, TMP_Text)>();
        private readonly List<(bool oneShell, UnityEngine.UI.Button btn, UnityEngine.UI.Image bg, TMP_Text label)> _ammoButtons = new List<(bool, UnityEngine.UI.Button, UnityEngine.UI.Image, TMP_Text)>();
        private UnityEngine.UI.Button _fireMissionSubmitBtn;
        private UnityEngine.UI.Image _fireMissionSubmitBg;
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

            if (choiceButtonTemplate != null)
            {
                choiceButtonTemplate.gameObject.SetActive(false);
            }

            if (subtitleBodyText != null)
            {
                subtitleBodyText.raycastTarget = true;
            }

            if (subtitlePanel != null)
            {
                UnityEngine.UI.Image backdrop = subtitlePanel.GetComponentInChildren<UnityEngine.UI.Image>(true);
                if (backdrop != null)
                {
                    backdrop.raycastTarget = true;
                }
            }

            HideAll();
            if (rootCanvasGroup != null)
            {
                rootCanvasGroup.alpha = 0f;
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
            bool isItalic = false)
        {
            _lastRawSubtitle = rawSubtitleText ?? string.Empty;
            _lastIsItalic = isItalic;
            _lastKeywordRecordedCheck = isKeywordRecorded;
            _targetAlpha = 1f;

            if (subtitlePanel != null)
            {
                subtitlePanel.SetActive(true);
            }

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

            if (subtitlePanel != null)
            {
                subtitlePanel.SetActive(false);
            }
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

        private void EnsureFireMissionPanelBuilt()
        {
            if (_fireMissionPanel != null)
            {
                return;
            }

            TMP_FontAsset font = subtitleBodyText != null ? subtitleBodyText.font : TMP_Settings.defaultFontAsset;

            _fireMissionPanel = new GameObject("FireMissionAssemblyPanel", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.VerticalLayoutGroup), typeof(UnityEngine.UI.LayoutElement));
            _fireMissionPanel.transform.SetParent(transform, false);
            _fireMissionPanel.transform.SetAsFirstSibling();

            var panelBg = _fireMissionPanel.GetComponent<UnityEngine.UI.Image>();
            panelBg.color = new Color(0.06f, 0.055f, 0.05f, 0.86f);
            panelBg.raycastTarget = true;

            var vlg = _fireMissionPanel.GetComponent<UnityEngine.UI.VerticalLayoutGroup>();
            vlg.padding = new RectOffset(20, 20, 14, 14);
            vlg.spacing = 10f;
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var le = _fireMissionPanel.GetComponent<UnityEngine.UI.LayoutElement>();
            le.preferredWidth = 760f;

            CreateAssemblyHeader(_fireMissionPanel.transform, "ПЕРЕДАЧА КООРДИНАТ «ГРОМУ»", font);

            Transform sqRow = CreateAssemblyRow(_fireMissionPanel.transform, "КВАДРАТ:", font);
            string[] squares = { "16-Б", "16-В", "15-Б" };
            _squareButtons.Clear();
            for (int i = 0; i < squares.Length; i++)
            {
                string sq = squares[i];
                CreateOptionButton(sqRow, sq, font, out UnityEngine.UI.Button btn, out UnityEngine.UI.Image bg, out TMP_Text lbl);
                btn.onClick.AddListener(() =>
                {
                    _selectedSquareCode = sq;
                    RefreshFireMissionVisuals();
                });
                _squareButtons.Add((sq, btn, bg, lbl));
            }

            Transform ammoRow = CreateAssemblyRow(_fireMissionPanel.transform, "РАСХОД:", font);
            _ammoButtons.Clear();
            CreateOptionButton(ammoRow, "Один снаряд", font, out UnityEngine.UI.Button btnOne, out UnityEngine.UI.Image bgOne, out TMP_Text lblOne);
            btnOne.onClick.AddListener(() =>
            {
                _selectedOneShell = true;
                RefreshFireMissionVisuals();
            });
            _ammoButtons.Add((true, btnOne, bgOne, lblOne));

            CreateOptionButton(ammoRow, "Три снаряда", font, out UnityEngine.UI.Button btnThree, out UnityEngine.UI.Image bgThree, out TMP_Text lblThree);
            btnThree.onClick.AddListener(() =>
            {
                _selectedOneShell = false;
                RefreshFireMissionVisuals();
            });
            _ammoButtons.Add((false, btnThree, bgThree, lblThree));

            CreateOptionButton(_fireMissionPanel.transform, "Передать Грому", font, out _fireMissionSubmitBtn, out _fireMissionSubmitBg, out TMP_Text submitLbl, minHeight: 42f);
            submitLbl.fontStyle = FontStyles.Bold;
            _fireMissionSubmitBtn.onClick.AddListener(() =>
            {
                if (!string.IsNullOrEmpty(_selectedSquareCode) && _selectedOneShell.HasValue)
                {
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
            Color normalBg = new Color(0.16f, 0.14f, 0.12f, 0.92f);
            Color selectedBg = new Color(0.42f, 0.31f, 0.14f, 0.98f);

            for (int i = 0; i < _squareButtons.Count; i++)
            {
                var item = _squareButtons[i];
                item.bg.color = item.code == _selectedSquareCode ? selectedBg : normalBg;
            }

            for (int i = 0; i < _ammoButtons.Count; i++)
            {
                var item = _ammoButtons[i];
                bool selected = _selectedOneShell.HasValue && _selectedOneShell.Value == item.oneShell;
                item.bg.color = selected ? selectedBg : normalBg;
            }

            bool ready = !string.IsNullOrEmpty(_selectedSquareCode) && _selectedOneShell.HasValue;
            if (_fireMissionSubmitBtn != null)
            {
                _fireMissionSubmitBtn.interactable = ready;
            }
            if (_fireMissionSubmitBg != null)
            {
                _fireMissionSubmitBg.color = ready
                    ? new Color(0.55f, 0.39f, 0.16f, 0.98f)
                    : new Color(0.14f, 0.13f, 0.12f, 0.65f);
            }
        }

        private static void CreateAssemblyHeader(Transform parent, string title, TMP_FontAsset font)
        {
            GameObject go = new GameObject("Header", typeof(RectTransform), typeof(TextMeshProUGUI));
            go.transform.SetParent(parent, false);
            var tmp = go.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = title;
            tmp.fontSize = 18f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = new Color(0.95f, 0.78f, 0.44f, 1f);
            tmp.alignment = TextAlignmentOptions.Center;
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
            tmp.fontSize = 18f;
            tmp.color = new Color(0.84f, 0.78f, 0.68f, 1f);
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            var le = lblGo.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minWidth = 115f;
            le.preferredWidth = 115f;
            le.flexibleWidth = 0f;

            return row.transform;
        }

        private static void CreateOptionButton(
            Transform parent,
            string text,
            TMP_FontAsset font,
            out UnityEngine.UI.Button button,
            out UnityEngine.UI.Image background,
            out TMP_Text label,
            float minHeight = 36f)
        {
            GameObject go = new GameObject($"Btn_{text}", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button), typeof(UnityEngine.UI.LayoutElement));
            go.transform.SetParent(parent, false);

            background = go.GetComponent<UnityEngine.UI.Image>();
            background.color = new Color(0.16f, 0.14f, 0.12f, 0.92f);

            button = go.GetComponent<UnityEngine.UI.Button>();
            button.targetGraphic = background;

            var le = go.GetComponent<UnityEngine.UI.LayoutElement>();
            le.minHeight = minHeight;
            le.preferredHeight = minHeight;
            le.flexibleWidth = 1f;

            GameObject lblGo = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lblGo.transform.SetParent(go.transform, false);
            var lblRt = lblGo.GetComponent<RectTransform>();
            lblRt.anchorMin = Vector2.zero;
            lblRt.anchorMax = Vector2.one;
            lblRt.offsetMin = new Vector2(8f, 4f);
            lblRt.offsetMax = new Vector2(-8f, -4f);

            var tmp = lblGo.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = 18f;
            tmp.color = new Color(0.96f, 0.91f, 0.80f, 1f);
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;
            label = tmp;
        }
    }
}
