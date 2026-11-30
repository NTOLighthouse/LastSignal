using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using LastSignal.SwitchboardSystem;

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Исполнитель ветвящихся звонков (CallScenarioAsset) для всех ночей.
    /// - Автоподгрузка озвучки из Resources/Voice/{lineId} если voiceClip == null;
    /// - Строгая синхронизация скорости печати субтитров с clip.length * 0.94f (с учётом знаков препинания);
    /// - 1-й клик во время речи допечатывает строку не обрывая голос, 2-й клик останавливает клип и идёт дальше;
    /// - Поддержка подстройки радио с динамическими помехами в субтитрах (2.3 Тополь, 2.7 Сорока);
    /// - Мульти-портовые окна исходящих вызовов (2.3, 2.4, 2.10) и входящие обратные звонки (WaitIncomingRingAnswer);
    /// - Сцены кульминаций: гибель «Берёзы» (1.6), ранняя концовка «Адрес» (2.9), обстрел Крутояра (2.12);
    /// - ContextMenu ExportVoiceScriptList для экспорта voice_lines_manifest.txt.
    /// </summary>
    public sealed class DialogueRunner : MonoBehaviour
    {
        private static readonly Color LarinColor = new Color(0.84f, 0.90f, 0.95f, 1f);
        private static readonly Color ZharovColor = new Color(0.95f, 0.64f, 0.36f, 1f);
        private static readonly Color DeminColor = new Color(0.96f, 0.78f, 0.44f, 1f);

        [Header("Ссылки на системы ядра")]
        [SerializeField] private StoryFlagsState flagsState;
        [SerializeField] private SwitchboardLineRouter lineRouter;
        [SerializeField] private SubtitleDialogueUI subtitleUI;
        [SerializeField] private RoomAtmosphereController roomAtmosphere;
        [SerializeField] private RadioSignalMixer radioSignalMixer;
        [SerializeField] private DeskClockController deskClock;
        [SerializeField] private IntermissionAndEndingUI intermissionUI;

        [Header("Ссылки на предметы комнаты")]
        [SerializeField] private BookInspectController bookInspect;
        [SerializeField] private LetterInteraction letterInteraction;
        [SerializeField] private LogbookSubscribersPage subscribersPage;
        [SerializeField] private LogbookNotesPage notesPage;
        [SerializeField] private LogbookPencilAnimator pencilAnimator;
        [SerializeField] private LogbookSpreadController spreadController;

        [Header("Источники звука эфира")]
        [SerializeField] private AudioSource voiceAudioSource;
        [SerializeField] private AudioSource callerAmbientSource;
        [SerializeField] private AudioSource secondaryAmbientSource;
        [SerializeField] private AudioSource climaxSfxSource;
        [SerializeField, Range(0f, 1f)] private float voiceVolume = 0.92f;

        [Header("Текстовый режим без озвучки")]
        [Tooltip("Скорость чтения субтитров (символов/сек), если voiceClip не назначен и в Resources/Voice его нет.")]
        [SerializeField, Min(10f)] private float readingCharsPerSecond = 26f;

        [Header("Отладка текущего звонка (только чтение)")]
        [SerializeField] private CallScenarioAsset activeCall;
        [SerializeField] private string activeNodeId = string.Empty;
        [SerializeField] private bool isPausedByDisconnect;
        [SerializeField] private bool isWaitingForPlayerChoice;
        [SerializeField] private DialogueWaitAction activeWaitAction = DialogueWaitAction.None;

        private Coroutine _callCoroutine;
        private int _runToken;
        private int _selectedChoiceIndex = -1;
        private bool _waitConditionSatisfied;
        private bool _advanceLineRequested;
        private bool _primaryLineHungUp;
        private bool _isInScriptedClimax;
        private bool _requirePrimaryForPatch;
        private SubscriberId _expectedSubscriber;
        private SubscriberId _activeSecondaryPort = SubscriberId.None;
        private SubscriberId _pausedRequiredPort = SubscriberId.None;
        private string _activeWrongPortHint = string.Empty;
        private readonly List<string> _requiredKeywordsToWait = new List<string>();
        private readonly List<DialogueChoiceData> _visibleChoiceData = new List<DialogueChoiceData>();

        // Состояние мульти-портового окна действий (WaitOutgoingPortChoice)
        private readonly List<OutgoingPortRouteData> _activePortRoutes = new List<OutgoingPortRouteData>();
        private OutgoingPortRouteData _triggeredPortRoute;
        private float _sharedActionWindowRemaining = -1f;
        private string _sharedActionWindowOwnerNodeId = string.Empty;

        // Входящий обратный звонок внутри сценария (WaitIncomingRingAnswer)
        private SubscriberId _pendingInternalRingPort = SubscriberId.None;

        private bool _fireMissionSubmitted;
        private string _fireMissionSquare;
        private bool _fireMissionOneShell;
        private int _keywordJotRowCounter;

        public bool IsRunning => activeCall != null;
        public bool IsPausedByDisconnect => isPausedByDisconnect;
        public CallScenarioAsset ActiveCall => activeCall;

        public event Action<CallScenarioAsset, bool> OnCallFinished;
        public event Action<EndingType> OnEndingRequested;
        public event Action<AudioClip> OnAddressEarlyEndingTriggered;

        private void Awake()
        {
            if (letterInteraction == null) letterInteraction = FindFirstObjectByType<LetterInteraction>();
            if (deskClock == null) deskClock = FindFirstObjectByType<DeskClockController>();
            if (intermissionUI == null) intermissionUI = FindFirstObjectByType<IntermissionAndEndingUI>();

            EnsureAudioSources();
            if (radioSignalMixer != null)
            {
                radioSignalMixer.BindVoiceSource(voiceAudioSource, callerAmbientSource);
            }
        }

        private void OnEnable()
        {
            if (subtitleUI != null)
            {
                subtitleUI.OnKeywordClicked += HandleKeywordClicked;
                subtitleUI.OnChoiceSelected += HandleChoiceSelected;
                subtitleUI.OnSubtitleAdvanceClicked += HandleSubtitleAdvanceClicked;
            }

            if (subscribersPage != null)
            {
                subscribersPage.OnSubscriberClicked += HandleBookSubscriberClicked;
            }

            if (lineRouter != null)
            {
                lineRouter.OnAnyPortConnected += HandleAnyPortConnected;
                lineRouter.OnAnyPortDisconnected += HandleAnyPortDisconnected;
            }
        }

        private void OnDisable()
        {
            if (subtitleUI != null)
            {
                subtitleUI.OnKeywordClicked -= HandleKeywordClicked;
                subtitleUI.OnChoiceSelected -= HandleChoiceSelected;
                subtitleUI.OnSubtitleAdvanceClicked -= HandleSubtitleAdvanceClicked;
            }

            if (subscribersPage != null)
            {
                subscribersPage.OnSubscriberClicked -= HandleBookSubscriberClicked;
            }

            if (lineRouter != null)
            {
                lineRouter.OnAnyPortConnected -= HandleAnyPortConnected;
                lineRouter.OnAnyPortDisconnected -= HandleAnyPortDisconnected;
            }

            StopCurrentCall(notifyFinished: false);
        }

        private void Update()
        {
            if (activeCall != null && subtitleUI != null)
            {
                float clarity = (activeCall.requiresRadioTuning && radioSignalMixer != null && !_primaryLineHungUp)
                    ? radioSignalMixer.SignalClarity01
                    : 1f;
                subtitleUI.SetRadioClarity(clarity);
            }
        }

        public void StartCall(CallScenarioAsset call, string startFromNodeId = null)
        {
            if (call == null)
            {
                return;
            }

            StopCurrentCall(notifyFinished: false);

            activeCall = call;
            activeNodeId = string.Empty;
            isPausedByDisconnect = false;
            _primaryLineHungUp = false;
            _isInScriptedClimax = false;
            _requirePrimaryForPatch = false;
            _activeSecondaryPort = SubscriberId.None;
            _pausedRequiredPort = SubscriberId.None;
            _advanceLineRequested = false;
            _sharedActionWindowRemaining = -1f;
            _sharedActionWindowOwnerNodeId = string.Empty;
            _pendingInternalRingPort = SubscriberId.None;
            _runToken++;

            StartCallerAmbient(call);

            if (radioSignalMixer != null)
            {
                float targetFreq = call.targetRadioFrequency01;
                if (call.requiresRadioTuning && call.randomizeRadioFrequency)
                {
                    var tuner = FindFirstObjectByType<RadioTunerController>();
                    float currentKnob = tuner != null ? tuner.NormalizedTuning : 0.5f;
                    targetFreq = PickDistinctRadioFrequency(currentKnob);
                }

                radioSignalMixer.SetCallTuningProfile(
                    call.requiresRadioTuning,
                    targetFreq,
                    call.radioTuningTolerance);
            }

            _callCoroutine = StartCoroutine(RunCallRoutine(call, _runToken, startFromNodeId));
        }

        public void StopCurrentCall(bool notifyFinished = false, bool hungUpEarly = false)
        {
            CallScenarioAsset finished = activeCall;
            _runToken++;

            if (_callCoroutine != null)
            {
                StopCoroutine(_callCoroutine);
                _callCoroutine = null;
            }

            if (lineRouter != null)
            {
                if (finished != null) lineRouter.SetPortOnPausedHold(finished.subscriberPort, false);
                if (_activeSecondaryPort != SubscriberId.None) lineRouter.SetPortOnPausedHold(_activeSecondaryPort, false);
                if (_pausedRequiredPort != SubscriberId.None) lineRouter.SetPortOnPausedHold(_pausedRequiredPort, false);
                if (_pendingInternalRingPort != SubscriberId.None) lineRouter.SetPortOnPausedHold(_pendingInternalRingPort, false);
                lineRouter.ClearAllTransientPortStates();
            }
            _pendingInternalRingPort = SubscriberId.None;

            if (_isInScriptedClimax && roomAtmosphere != null)
            {
                roomAtmosphere.SetTotalSilence(false);
            }

            activeCall = null;
            activeNodeId = string.Empty;
            isPausedByDisconnect = false;
            isWaitingForPlayerChoice = false;
            activeWaitAction = DialogueWaitAction.None;
            _primaryLineHungUp = false;
            _isInScriptedClimax = false;
            _requirePrimaryForPatch = false;
            _activeSecondaryPort = SubscriberId.None;
            _pausedRequiredPort = SubscriberId.None;
            _selectedChoiceIndex = -1;
            _waitConditionSatisfied = false;
            _advanceLineRequested = false;
            _activeWrongPortHint = string.Empty;
            _requiredKeywordsToWait.Clear();
            _activePortRoutes.Clear();
            _triggeredPortRoute = null;
            _sharedActionWindowRemaining = -1f;
            _sharedActionWindowOwnerNodeId = string.Empty;

            StopSource(voiceAudioSource);
            StopSource(callerAmbientSource);
            StopSource(secondaryAmbientSource);
            StopSource(climaxSfxSource);

            if (radioSignalMixer != null)
            {
                radioSignalMixer.ClearCallTuningProfile();
            }

            if (subtitleUI != null)
            {
                subtitleUI.SetRadioClarity(1f);
                subtitleUI.HideAll();
            }

            if (notifyFinished && finished != null)
            {
                OnCallFinished?.Invoke(finished, hungUpEarly);
            }
        }

        /// <summary>
        /// Полный сброс состояния диалогов и счётчиков обучения при чистом старте / «Начать заново».
        /// </summary>
        public void ResetRunState()
        {
            StopCurrentCall(notifyFinished: false);
            _fireMissionSubmitted = false;
            _fireMissionSquare = null;
            _fireMissionOneShell = false;
            _keywordJotRowCounter = 0;
            subtitleUI?.ResetTutorialHints();
        }

        /// <summary>
        /// Экспортирует полный список всех озвучиваемых реплик Ночи 1 и Ночи 2 в корень проекта
        /// в файл voice_lines_manifest.txt формата: lineId | speaker | text
        /// </summary>
        [ContextMenu("ExportVoiceScriptList")]
        public void ExportVoiceScriptList()
        {
            var calls = new List<CallScenarioAsset>();

#if UNITY_EDITOR
            string[] guids = UnityEditor.AssetDatabase.FindAssets("t:CallScenarioAsset");
            for (int i = 0; i < guids.Length; i++)
            {
                string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guids[i]);
                CallScenarioAsset asset = UnityEditor.AssetDatabase.LoadAssetAtPath<CallScenarioAsset>(path);
                if (asset != null) calls.Add(asset);
            }
#else
            var nsm = FindFirstObjectByType<NightSessionManager>();
            if (nsm != null && nsm.CurrentSchedule != null && nsm.CurrentSchedule.calls != null)
            {
                calls.AddRange(nsm.CurrentSchedule.calls);
            }
#endif

            calls.Sort((a, b) =>
            {
                int cmpNight = a.nightNumber.CompareTo(b.nightNumber);
                if (cmpNight != 0) return cmpNight;
                return CompareCallIds(a.callId, b.callId);
            });

            var sb = new StringBuilder();
            sb.AppendLine("# Last Signal — Voice Lines Manifest");
            sb.AppendLine("# Format: lineId | speaker | text");
            sb.AppendLine("# Place generated .wav/.ogg files into Assets/Resources/Voice/<lineId>.wav");
            sb.AppendLine();

            int lineCount = 0;
            var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int c = 0; c < calls.Count; c++)
            {
                CallScenarioAsset call = calls[c];
                if (call == null || call.nodes == null) continue;

                sb.AppendLine($"=== {call.callTitle} (Night {call.nightNumber}) ===");
                for (int n = 0; n < call.nodes.Count; n++)
                {
                    DialogueNodeData node = call.nodes[n];
                    if (node == null) continue;

                    if (!string.IsNullOrWhiteSpace(node.subtitleText))
                    {
                        string id = !string.IsNullOrWhiteSpace(node.lineId)
                            ? node.lineId.Trim()
                            : $"{call.callId}_{n + 1:00}_{SanitizeSpeakerKey(node.speakerName)}";
                        string cleanText = StripKeywordMarkup(node.subtitleText).Replace("\r", " ").Replace("\n", " ");
                        if (seenIds.Add(id))
                        {
                            sb.AppendLine($"{id} | {node.speakerName} | {cleanText}");
                            lineCount++;
                        }
                    }

                    if (node.fireMissionVoiceVariants != null && node.fireMissionVoiceVariants.Count > 0)
                    {
                        for (int v = 0; v < node.fireMissionVoiceVariants.Count; v++)
                        {
                            var vr = node.fireMissionVoiceVariants[v];
                            if (vr == null) continue;
                            string sqWords = SquareCodeToWords(vr.squareCode);
                            string ammoLarin = vr.oneShell ? "один снаряд" : "три снаряда";
                            string ammoZharov = vr.oneShell ? "один" : "три";

                            if (!string.IsNullOrWhiteSpace(vr.larinLineId) && seenIds.Add(vr.larinLineId))
                            {
                                sb.AppendLine($"{vr.larinLineId} | ЛАРИН («Маяк») | Гром, я Маяк. Пристрелочный, квадрат {sqWords}, {ammoLarin}.");
                                lineCount++;
                            }
                            if (!string.IsNullOrWhiteSpace(vr.zharovLineId) && seenIds.Add(vr.zharovLineId))
                            {
                                sb.AppendLine($"{vr.zharovLineId} | ЖАРОВ («Гром») | Повторяю: {sqWords}, {ammoZharov}, пристрелочный. Так? Даю!");
                                lineCount++;
                            }
                        }
                    }

                    if (node.berezaClimax != null && node.berezaClimax.enabled)
                    {
                        string id = !string.IsNullOrWhiteSpace(node.berezaClimax.deminCutOffLineId)
                            ? node.berezaClimax.deminCutOffLineId
                            : "1.6_07_demin";
                        if (seenIds.Add(id))
                        {
                            sb.AppendLine($"{id} | ДЁМИН («Берёза») | …Маяк! Маяк, по нам…");
                            lineCount++;
                        }
                    }

                    if (node.triggerAddressEndingClimax)
                    {
                        string id = !string.IsNullOrWhiteSpace(node.addressEndingZimaLineId)
                            ? node.addressEndingZimaLineId
                            : "2.9_04_zima";
                        if (seenIds.Add(id))
                        {
                            sb.AppendLine($"{id} | ЗИМА | Попали. Запишите время.");
                            lineCount++;
                        }
                    }
                }
                sb.AppendLine();
            }

            // Добавляем все реплики 5 основных эпилогов Ночи 3
            sb.AppendLine("=== ЭПИЛОГИ НОЧИ 3 (5 КОНЦОВОК) ===");
            (string id, string spk, string txt)[] epilogueLines =
            {
                ("ep_mayak_01_velsky",  "ВЕЛЬСКИЙ («Сокол-2»)", "Маяк, Сокол-два. Время ноль шесть десять. Прямые линии восстановлены. Узел «Маяк» переводится в резерв. Замечаний нет. Отметьте время."),
                ("ep_mayak_02_kobra",   "КОБРА",                "Маяк, Маяк, я Кобра. К тебе идёт смена. Сдашь книгу — и спать. Это приказ. Спасибо, Ларин. Конец связи."),
                ("ep_mayak_03_vera",    "ВЕРА («Сорока»)",      "Маяк… Маяк, это Сорока. Митя говорит, батарея садится. У нас тихо. Заречные ушли ночью. Мы выходим из подвала. Тут… рассвет."),
                ("ep_orders_01_velsky", "ВЕЛЬСКИЙ («Сокол-2»)", "Маяк, Сокол-два. Мост уничтожен вовремя. Заречные остановлены на реке. Командир дивизии представил вас к награде."),
                ("ep_orders_02_kostrov","КОСТРОВ («Ёж»)",       "…Маяк… как понял…"),
                ("ep_orders_03_velsky", "ВЕЛЬСКИЙ («Сокол-2»)", "Маяк. Вы всё сделали правильно. Я бы хотел, чтобы это что-нибудь меняло. Отметьте время."),
                ("ep_fire_01_mayak2",   "МАЯК-2",               "Гром, Гром, я Маяк-два. Проверка связи. Как слышно?"),
                ("ep_fire_02_zharov",   "ЖАРОВ («Гром»)",       "…Слышу хорошо, Маяк. Тут до тебя Матвей сидел. Хорошо работал. Слышу хорошо."),
                ("ep_silence_01_kostrov","КОСТРОВ («Ёж»)",      "Маяк! Маяк, ответь!"),
                ("ep_silence_02_lisina", "ЛИСИНА («Ромашка»)",  "Маяк, пожалуйста…"),
                ("ep_silence_03_zharov", "ЖАРОВ («Гром»)",      "МАЯК!"),
                ("ep_silence_04_kobra",  "КОБРА",               "Маяк, Маяк, я Кобра. Маяк…"),
                ("ep_silence_05_zima",   "ЗИМА",                "…Маяк? …Ушёл. Жаль."),
                ("ep_foreign_01_zima",   "ЗИМА",                "Маяк. Вы меня слышите? Хорошо. Хочу, чтобы вы знали: майора Зимы не существует. Вы выполняли приказы противника. Не казните себя: книга у вас была хорошая. Вы просто не слушали голоса. Оставайтесь на месте. За вами придут. Вопрос только — кто раньше.")
            };
            for (int e = 0; e < epilogueLines.Length; e++)
            {
                if (seenIds.Add(epilogueLines[e].id))
                {
                    sb.AppendLine($"{epilogueLines[e].id} | {epilogueLines[e].spk} | {epilogueLines[e].txt}");
                    lineCount++;
                }
            }

            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string outputPath = Path.Combine(projectRoot, "voice_lines_manifest.txt");
            File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            Debug.Log($"[DialogueRunner] Экспортировано {lineCount} реплик в {outputPath}", this);
        }

        private IEnumerator RunCallRoutine(CallScenarioAsset call, int token, string startFromNodeId)
        {
            DialogueNodeData current = !string.IsNullOrWhiteSpace(startFromNodeId)
                ? (call.FindNode(startFromNodeId) ?? call.GetEntryNode())
                : call.GetEntryNode();

            while (current != null && token == _runToken)
            {
                yield return WaitWhilePausedByDisconnect(token);
                if (token != _runToken) yield break;

                activeNodeId = current.nodeId;

                if (flagsState != null && !flagsState.CheckCondition(current.conditionRequiredFlag, current.conditionForbiddenFlag, null))
                {
                    current = call.FindNode(current.skipToNodeId);
                    continue;
                }

                // Обновление часов на столе (если задано узлом).
                if (current.setClockHour >= 0 && current.setClockMinute >= 0 && deskClock != null)
                {
                    deskClock.SetClock(current.setClockHour, current.setClockMinute, 0.45f);
                }

                // Пауза до реплики (если задана).
                if (current.preLineDelay > 0.01f)
                {
                    yield return WaitPausableSeconds(current.preLineDelay, token);
                    if (token != _runToken) yield break;
                }

                // 0A. Кульминация гибели «Берёзы» (Звонок 1.6).
                if (current.berezaClimax != null && current.berezaClimax.enabled)
                {
                    yield return RunBerezaDeathClimaxRoutine(current.berezaClimax, token);
                    if (token != _runToken) yield break;
                    current = call.FindNode(current.autoNextNodeId);
                    continue;
                }

                // 0B. Ранняя концовка «Адрес» (Звонок 2.9).
                if (current.triggerAddressEndingClimax)
                {
                    yield return RunAddressEarlyEndingClimaxRoutine(current, token);
                    yield break;
                }

                // 0C. Заскриптованный обстрел Крутояра (Звонок 2.12).
                if (current.triggerKrutoyarShellingClimax)
                {
                    yield return RunKrutoyarShellingClimaxRoutine(token);
                    if (token != _runToken) yield break;
                    current = call.FindNode(current.autoNextNodeId);
                    continue;
                }

                // 0D. Обстрел 04:36 Ночи 3 -> керосинка гаснет, красный аварийный свет, половина ламп мертва.
                if (current.trigger0436ShellingClimax)
                {
                    yield return Run0436ShellingClimaxRoutine(token);
                    if (token != _runToken) yield break;
                    current = call.FindNode(current.autoNextNodeId);
                    continue;
                }

                // 0E. Жёсткая проверка физического подключения линии перед любой репликой по коммутатору.
                SubscriberId requiredPort = ResolveRequiredPortForNode(call, current);
                if (requiredPort != SubscriberId.None && lineRouter != null && !lineRouter.IsPortDamaged(requiredPort))
                {
                    if (!lineRouter.IsPortConnected(requiredPort))
                    {
                        PauseActiveCallByDisconnect(requiredPort, BuildConnectPortHint(current, requiredPort));
                        yield return WaitWhilePausedByDisconnect(token);
                        if (token != _runToken) yield break;
                    }

                    if (requiredPort == call.subscriberPort)
                    {
                        _primaryLineHungUp = false;
                    }
                    else
                    {
                        _activeSecondaryPort = requiredPort;
                    }
                }

                // 1. Показываем субтитры и подгружаем озвучку (explicit voiceClip -> Resources/Voice/{lineId} -> fallback).
                AudioClip resolvedClip = ResolveVoiceClip(current.voiceClip, current.lineId);
                bool hasSubtitle = !string.IsNullOrWhiteSpace(current.subtitleText);

                if (subtitleUI != null && hasSubtitle)
                {
                    subtitleUI.HideChoices();
                    subtitleUI.HideFireMissionAssembly();
                    float revealDuration = (resolvedClip != null && resolvedClip.length > 0.05f)
                        ? Mathf.Max(0.25f, resolvedClip.length * 0.94f)
                        : ComputeFallbackLineDuration(current);

                    subtitleUI.ShowLine(
                        current.speakerName,
                        current.speakerColor,
                        current.subtitleText,
                        id => flagsState != null && flagsState.HasKeyword(id),
                        targetRevealDuration: revealDuration,
                        isItalic: current.isItalic,
                        hasVoiceClip: resolvedClip != null && resolvedClip.length > 0.05f,
                        callId: call != null ? call.callId : null,
                        nodeId: current.nodeId,
                        lineId: current.lineId);
                }

                // 2. Проигрываем озвучку (или ждём скорость чтения с поддержкой кликов).
                if (hasSubtitle || resolvedClip != null)
                {
                    yield return PlayVoiceOrWaitRoutine(current, resolvedClip, token);
                    if (token != _runToken) yield break;
                }

                // 3. Применяем немедленные последствия узла (пометки в книге, флаги, отбой линий, эффекты комнаты).
                ApplyNodeEffects(current);

                if (current.endingToTrigger != EndingType.None)
                {
                    EndingType ending = current.endingToTrigger;
                    StopCurrentCall(notifyFinished: false);
                    OnEndingRequested?.Invoke(ending);
                    yield break;
                }

                // 4A. Специальный режим сборки сообщения для «Грома» (Звонок 1.3).
                if (current.waitAction == DialogueWaitAction.WaitFireMissionAssembly)
                {
                    string nextAfterFireMission = null;
                    yield return RunFireMissionAssemblyRoutine(current, token, nextId => nextAfterFireMission = nextId);
                    if (token != _runToken) yield break;
                    current = call.FindNode(nextAfterFireMission);
                    continue;
                }

                // 4B. Мульти-портовое окно исходящих действий (Звонки 2.3, 2.4, 2.10).
                if (current.waitAction == DialogueWaitAction.WaitOutgoingPortChoice)
                {
                    string nextAfterHub = null;
                    yield return RunOutgoingPortChoiceHubRoutine(current, token, nextId => nextAfterHub = nextId);
                    if (token != _runToken) yield break;
                    current = call.FindNode(nextAfterHub);
                    continue;
                }

                // 4C. Внутренний входящий звонок прямо посреди сценария (2.4 Ромашка, 2.10 Кобра, 2.12 Сокол-2).
                if (current.waitAction == DialogueWaitAction.WaitIncomingRingAnswer)
                {
                    yield return WaitForInternalIncomingRingRoutine(current, token);
                    if (token != _runToken) yield break;
                }
                // 5. Обычное ожидание игрового действия (книга, штекер, радио, ключевые слова, отключение всех шнуров).
                else if (current.waitAction != DialogueWaitAction.None)
                {
                    yield return WaitForGameplayActionRoutine(current, token);
                    if (token != _runToken) yield break;

                    if (current.waitAction == DialogueWaitAction.WaitConnectPort)
                    {
                        if (current.expectedSubscriber != SubscriberId.None)
                        {
                            _activeSecondaryPort = current.expectedSubscriber;
                        }
                        if (current.secondaryAmbientClip != null || current.secondaryAmbientProfile != SubscriberAmbientProfile.None)
                        {
                            StartSecondaryAmbient(current.secondaryAmbientClip, current.secondaryAmbientProfile, current.secondaryAmbientVolume);
                        }
                    }
                }

                // 6. Варианты ответа Ларина (с опциональным видимым таймером, например 20с в 3.9).
                if (current.choices != null && current.choices.Count > 0)
                {
                    DialogueChoiceData chosen = null;
                    bool timedOut = false;
                    yield return WaitForPlayerChoiceRoutine(
                        current.choices,
                        token,
                        current.choiceTimeoutSeconds,
                        current.choiceTimeoutHintPrefix,
                        c => chosen = c,
                        () => timedOut = true);
                    if (token != _runToken) yield break;

                    if (timedOut && !string.IsNullOrWhiteSpace(current.choiceTimeoutNextNodeId))
                    {
                        current = call.FindNode(current.choiceTimeoutNextNodeId);
                        continue;
                    }

                    if (chosen != null)
                    {
                        ApplyChoiceEffects(chosen);

                        if (chosen.endingToTrigger != EndingType.None)
                        {
                            EndingType ending = chosen.endingToTrigger;
                            StopCurrentCall(notifyFinished: false);
                            OnEndingRequested?.Invoke(ending);
                            yield break;
                        }

                        current = call.FindNode(chosen.nextNodeId);
                        continue;
                    }

                    current = null;
                    continue;
                }

                // 7. Короткая пауза перед следующей репликой.
                if (current.postLineDelay > 0.01f)
                {
                    yield return WaitPausableSeconds(current.postLineDelay, token);
                    if (token != _runToken) yield break;
                }

                current = call.FindNode(current.autoNextNodeId);
            }

            if (token == _runToken)
            {
                if (flagsState != null)
                {
                    flagsState.MarkCallCompleted(call.callId);
                }

                StopCurrentCall(notifyFinished: true, hungUpEarly: false);
            }
        }

        private static AudioClip ResolveVoiceClip(AudioClip explicitClip, string lineId)
        {
            if (explicitClip != null)
            {
                return explicitClip;
            }

            if (!string.IsNullOrWhiteSpace(lineId))
            {
                return Resources.Load<AudioClip>("Voice/" + lineId.Trim());
            }

            return null;
        }

        private float ComputeFallbackLineDuration(DialogueNodeData node)
        {
            if (node.fallbackDuration > 0.1f)
            {
                return node.fallbackDuration;
            }

            string raw = StripKeywordMarkup(node.subtitleText ?? string.Empty);
            float autoSec = raw.Length / Mathf.Max(10f, readingCharsPerSecond) + 1.15f;
            return Mathf.Clamp(autoSec, 2.0f, 11.5f);
        }

        private IEnumerator WaitWhilePausedByDisconnect(int token)
        {
            while (isPausedByDisconnect && token == _runToken)
            {
                yield return null;
            }
        }

        private IEnumerator PlayVoiceOrWaitRoutine(DialogueNodeData node, AudioClip resolvedClip, int token)
        {
            _advanceLineRequested = false;

            if (resolvedClip != null && resolvedClip.length > 0.05f && voiceAudioSource != null)
            {
                yield return PlayAudioClipSyncedRoutine(resolvedClip, token, allowDisconnectPause: !_isInScriptedClimax, allowClickSkip: !_isInScriptedClimax);
                yield break;
            }

            // Текстовый режим (если озвучка не назначена и не найдена в Resources/Voice):
            if (!string.IsNullOrWhiteSpace(node.subtitleText))
            {
                float remaining = ComputeFallbackLineDuration(node);
                while (token == _runToken)
                {
                    if (!isPausedByDisconnect)
                    {
                        bool revealDone = subtitleUI == null || subtitleUI.IsLineRevealFinished;
                        if (_advanceLineRequested && revealDone)
                        {
                            _advanceLineRequested = false;
                            break;
                        }

                        remaining -= Time.deltaTime;
                        bool manual = ManualAdvanceActive;
                        subtitleUI?.SetAwaitingAdvance(manual && revealDone && remaining <= 0f);
                        if (!manual && remaining <= 0f && revealDone)
                        {
                            break;
                        }
                    }

                    yield return null;
                }
                subtitleUI?.SetAwaitingAdvance(false);
            }
        }

        /// <summary>
        /// Реплика ждёт подтверждения игрока (ЛКМ по титрам / ПКМ по титрам / Пробел).
        /// В скриптовых кульминациях (обстрелы, ракета «Адрес», мост) автопродолжение сохраняется.
        /// </summary>
        private bool ManualAdvanceActive => subtitleUI != null && !_isInScriptedClimax;

        /// <summary>
        /// Воспроизводит AudioClip через радио-AudioSource и ждёт СТРОГО завершения И печати субтитров, И аудиоклипа.
        /// 1-й клик во время речи мгновенно показывает строку (обрабатывается в SubtitleDialogueUI без прерывания голоса),
        /// 2-й клик (когда строка уже полностью показана) останавливает клип и переходит дальше.
        /// </summary>
        private IEnumerator PlayAudioClipSyncedRoutine(AudioClip clip, int token, bool allowDisconnectPause, bool allowClickSkip)
        {
            if (clip == null || voiceAudioSource == null)
            {
                yield break;
            }

            voiceAudioSource.Stop();
            voiceAudioSource.clip = clip;
            voiceAudioSource.volume = voiceVolume;
            voiceAudioSource.Play();

            float duration = clip.length;
            float elapsed = 0f;
            bool started = false;

            while (token == _runToken)
            {
                if ((allowDisconnectPause && isPausedByDisconnect) || AudioListener.pause || !Application.isFocused)
                {
                    yield return null;
                    continue;
                }

                bool revealDone = subtitleUI == null || subtitleUI.IsLineRevealFinished;
                if (allowClickSkip && _advanceLineRequested && revealDone)
                {
                    _advanceLineRequested = false;
                    break;
                }

                bool clipDone = false;
                if (voiceAudioSource.isPlaying)
                {
                    started = true;
                    elapsed += Time.unscaledDeltaTime;
                    if (elapsed >= duration + 0.15f)
                    {
                        clipDone = true;
                    }
                }
                else
                {
                    if (started)
                    {
                        clipDone = true;
                    }
                    else
                    {
                        elapsed += Time.unscaledDeltaTime;
                        if (elapsed >= Mathf.Max(0.25f, duration))
                        {
                            clipDone = true;
                        }
                    }
                }

                bool manualClip = allowClickSkip && ManualAdvanceActive;
                subtitleUI?.SetAwaitingAdvance(manualClip && clipDone && revealDone);
                if (clipDone && revealDone && !manualClip)
                {
                    break;
                }

                yield return null;
            }
            subtitleUI?.SetAwaitingAdvance(false);

            if (token == _runToken && voiceAudioSource != null)
            {
                voiceAudioSource.Stop();
                voiceAudioSource.clip = null;
            }
        }

        private IEnumerator PlayQuickSpokenLineRoutine(
            string speaker,
            Color color,
            string text,
            AudioClip explicitClip,
            string lineId,
            int token,
            bool isItalic = false)
        {
            _advanceLineRequested = false;
            AudioClip clip = ResolveVoiceClip(explicitClip, lineId);
            float revealDur = (clip != null && clip.length > 0.05f)
                ? Mathf.Max(0.25f, clip.length * 0.94f)
                : Mathf.Clamp((text ?? string.Empty).Length / Mathf.Max(10f, readingCharsPerSecond) + 1.0f, 2.0f, 8.0f);

            if (subtitleUI != null)
            {
                subtitleUI.ShowLine(
                    speaker,
                    color,
                    text,
                    id => flagsState != null && flagsState.HasKeyword(id),
                    targetRevealDuration: revealDur,
                    isItalic: isItalic,
                    hasVoiceClip: clip != null && clip.length > 0.05f,
                    callId: activeCall != null ? activeCall.callId : null,
                    nodeId: activeNodeId,
                    lineId: lineId);
            }

            if (clip != null && clip.length > 0.05f && voiceAudioSource != null)
            {
                yield return PlayAudioClipSyncedRoutine(clip, token, allowDisconnectPause: !_isInScriptedClimax, allowClickSkip: !_isInScriptedClimax);
            }
            else
            {
                float rem = revealDur;
                while (token == _runToken)
                {
                    if (!isPausedByDisconnect || _isInScriptedClimax)
                    {
                        bool revealDone = subtitleUI == null || subtitleUI.IsLineRevealFinished;
                        if (_advanceLineRequested && revealDone)
                        {
                            _advanceLineRequested = false;
                            break;
                        }
                        rem -= Time.deltaTime;
                        bool manualQ = ManualAdvanceActive;
                        subtitleUI?.SetAwaitingAdvance(manualQ && revealDone && rem <= 0f);
                        if (!manualQ && rem <= 0f && revealDone)
                        {
                            break;
                        }
                    }
                    yield return null;
                }
                subtitleUI?.SetAwaitingAdvance(false);
            }

            if (token == _runToken)
            {
                yield return WaitPausableSeconds(0.35f, token);
            }
        }

        private IEnumerator RunOutgoingPortChoiceHubRoutine(DialogueNodeData node, int token, Action<string> onNextResolved)
        {
            activeWaitAction = DialogueWaitAction.WaitOutgoingPortChoice;
            _triggeredPortRoute = null;
            _activePortRoutes.Clear();

            if (node.outgoingPortRoutes != null)
            {
                for (int i = 0; i < node.outgoingPortRoutes.Count; i++)
                {
                    OutgoingPortRouteData r = node.outgoingPortRoutes[i];
                    if (r == null || r.port == SubscriberId.None) continue;
                    if (flagsState != null && !flagsState.CheckCondition(r.requiredFlag, r.forbiddenFlag, null)) continue;
                    _activePortRoutes.Add(r);
                }
            }

            // Если это общий таймер и больше не осталось доступных портов — сразу идём к следующему этапу!
            if (node.shareActionWindowTimer && _activePortRoutes.Count == 0)
            {
                activeWaitAction = DialogueWaitAction.None;
                onNextResolved?.Invoke(node.timeoutNextNodeId);
                yield break;
            }

            float timer = -1f;
            if (node.actionWindowSeconds > 0.1f)
            {
                if (node.shareActionWindowTimer && _sharedActionWindowOwnerNodeId == node.nodeId && _sharedActionWindowRemaining >= 0f)
                {
                    timer = _sharedActionWindowRemaining;
                }
                else
                {
                    timer = node.actionWindowSeconds;
                    if (node.shareActionWindowTimer)
                    {
                        _sharedActionWindowOwnerNodeId = node.nodeId;
                        _sharedActionWindowRemaining = timer;
                    }
                }
            }

            // Показываем доступные кнопки (например, «Отказать Тополю», «Дождаться удара», «Отказаться передавать»).
            _visibleChoiceData.Clear();
            var views = new List<SubtitleChoiceView>();
            if (node.choices != null)
            {
                for (int i = 0; i < node.choices.Count; i++)
                {
                    DialogueChoiceData ch = node.choices[i];
                    if (ch == null) continue;
                    bool flagsOk = flagsState == null || flagsState.CheckCondition(ch.requiredFlag, ch.forbiddenFlag, null);
                    if (!flagsOk) continue;
                    bool kwOk = flagsState == null || flagsState.HasKeyword(ch.requiredKeywordId);
                    if (!kwOk && !ch.showLockedWhenMissingKeyword) continue;

                    int idx = _visibleChoiceData.Count;
                    _visibleChoiceData.Add(ch);
                    views.Add(new SubtitleChoiceView
                    {
                        Index = idx,
                        Text = ch.choiceText,
                        Interactable = kwOk,
                        LockedReason = kwOk ? string.Empty : "не записано в журнал"
                    });
                }
            }

            _selectedChoiceIndex = -1;
            isWaitingForPlayerChoice = views.Count > 0;
            if (subtitleUI != null)
            {
                if (views.Count > 0) subtitleUI.ShowChoices(views);
                if (!string.IsNullOrWhiteSpace(node.actionHintText)) subtitleUI.ShowActionHint(node.actionHintText);
            }

            int lastShownSec = -1;
            while (token == _runToken && _triggeredPortRoute == null && _selectedChoiceIndex < 0)
            {
                if (timer >= 0f)
                {
                    timer -= Time.deltaTime;
                    if (node.shareActionWindowTimer) _sharedActionWindowRemaining = Mathf.Max(0f, timer);

                    int sec = Mathf.CeilToInt(Mathf.Max(0f, timer));
                    if (sec != lastShownSec && subtitleUI != null && !string.IsNullOrWhiteSpace(node.actionHintText))
                    {
                        lastShownSec = sec;
                        subtitleUI.ShowActionHint($"{node.actionHintText}  ({sec}с)");
                    }

                    if (timer <= 0f)
                    {
                        break;
                    }
                }

                yield return null;
            }

            activeWaitAction = DialogueWaitAction.None;
            isWaitingForPlayerChoice = false;
            _activePortRoutes.Clear();

            if (subtitleUI != null)
            {
                subtitleUI.HideChoices();
                subtitleUI.HideActionHint();
            }

            if (token != _runToken) yield break;

            if (_triggeredPortRoute != null)
            {
                OutgoingPortRouteData chosenRoute = _triggeredPortRoute;
                _triggeredPortRoute = null;
                _activeSecondaryPort = chosenRoute.port;
                if (chosenRoute.ambientClip != null || chosenRoute.ambientProfile != SubscriberAmbientProfile.None)
                {
                    StartSecondaryAmbient(chosenRoute.ambientClip, chosenRoute.ambientProfile, chosenRoute.ambientVolume);
                }
                onNextResolved?.Invoke(chosenRoute.targetNodeId);
                yield break;
            }

            if (_selectedChoiceIndex >= 0 && _selectedChoiceIndex < _visibleChoiceData.Count)
            {
                DialogueChoiceData ch = _visibleChoiceData[_selectedChoiceIndex];
                ApplyChoiceEffects(ch);
                if (ch.endingToTrigger != EndingType.None)
                {
                    EndingType ending = ch.endingToTrigger;
                    StopCurrentCall(notifyFinished: false);
                    OnEndingRequested?.Invoke(ending);
                    yield break;
                }
                onNextResolved?.Invoke(ch.nextNodeId);
                yield break;
            }

            onNextResolved?.Invoke(node.timeoutNextNodeId);
        }

        private IEnumerator WaitForInternalIncomingRingRoutine(DialogueNodeData node, int token)
        {
            SubscriberId port = node.expectedSubscriber;
            if (port == SubscriberId.None) yield break;

            activeWaitAction = DialogueWaitAction.WaitIncomingRingAnswer;
            _expectedSubscriber = port;
            _pendingInternalRingPort = port;
            _waitConditionSatisfied = lineRouter != null && lineRouter.IsPortConnected(port);

            if (!_waitConditionSatisfied && lineRouter != null)
            {
                // Заставляем нужную лампу мигать со щелчком реле, пока игрок не воткнёт шнур.
                lineRouter.SetPortRemoteHangUp(port, false, playClick: false);
                lineRouter.SetPortOnPausedHold(port, true);
                lineRouter.PlayRelayClick(0.98f, 1.08f);
            }

            if (!_waitConditionSatisfied && subtitleUI != null)
            {
                subtitleUI.HideAll();
                if (!string.IsNullOrWhiteSpace(node.actionHintText))
                {
                    subtitleUI.ShowActionHint(node.actionHintText);
                }
            }

            while (!_waitConditionSatisfied && token == _runToken)
            {
                yield return null;
            }

            if (lineRouter != null)
            {
                lineRouter.SetPortOnPausedHold(port, false);
            }
            _pendingInternalRingPort = SubscriberId.None;
            activeWaitAction = DialogueWaitAction.None;

            if (subtitleUI != null)
            {
                subtitleUI.HideActionHint();
            }

            if (token == _runToken)
            {
                if (activeCall != null && port == activeCall.subscriberPort)
                {
                    _primaryLineHungUp = false;
                }
                else
                {
                    _activeSecondaryPort = port;
                }

                if (node.secondaryAmbientClip != null || node.secondaryAmbientProfile != SubscriberAmbientProfile.None)
                {
                    StartSecondaryAmbient(node.secondaryAmbientClip, node.secondaryAmbientProfile, node.secondaryAmbientVolume);
                }
            }
        }

        private IEnumerator WaitForGameplayActionRoutine(DialogueNodeData node, int token)
        {
            activeWaitAction = node.waitAction;
            _expectedSubscriber = node.expectedSubscriber;
            _requirePrimaryForPatch = node.waitAction == DialogueWaitAction.WaitConnectPort && node.requirePrimaryConnectedForPatch && !_primaryLineHungUp;
            _activeWrongPortHint = node.wrongPortHintText ?? string.Empty;
            _requiredKeywordsToWait.Clear();
            if (node.requiredKeywordIds != null)
            {
                for (int i = 0; i < node.requiredKeywordIds.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(node.requiredKeywordIds[i]))
                    {
                        _requiredKeywordsToWait.Add(node.requiredKeywordIds[i].Trim());
                    }
                }
            }

            _waitConditionSatisfied = CheckImmediateWaitCondition(node.waitAction, node.expectedSubscriber);

            if (!_waitConditionSatisfied && subtitleUI != null)
            {
                if (node.waitAction == DialogueWaitAction.WaitAllPlugsDisconnected)
                {
                    subtitleUI.HideAll();
                }

                if (!string.IsNullOrWhiteSpace(node.actionHintText))
                {
                    subtitleUI.ShowActionHint(node.actionHintText);
                }
            }

            while (!_waitConditionSatisfied && token == _runToken)
            {
                if (!isPausedByDisconnect || activeWaitAction == DialogueWaitAction.WaitAllPlugsDisconnected)
                {
                    if (activeWaitAction == DialogueWaitAction.WaitOpenBook &&
                        bookInspect != null && bookInspect.IsInspecting)
                    {
                        _waitConditionSatisfied = true;
                    }
                    else if (activeWaitAction == DialogueWaitAction.WaitTuneRadio &&
                             radioSignalMixer != null && radioSignalMixer.IsTunedIn)
                    {
                        _waitConditionSatisfied = true;
                    }
                    else if (activeWaitAction == DialogueWaitAction.WaitAllPlugsDisconnected &&
                             (lineRouter == null || lineRouter.AreAllPlugsAtBase()))
                    {
                        _waitConditionSatisfied = true;
                    }
                    else if (activeWaitAction == DialogueWaitAction.WaitRecordKeywords &&
                             AreAllRequiredKeywordsRecorded())
                    {
                        _waitConditionSatisfied = true;
                    }
                    else if (activeWaitAction == DialogueWaitAction.WaitConnectPort &&
                             CheckConnectPortSatisfied(_expectedSubscriber))
                    {
                        _waitConditionSatisfied = true;
                    }
                }

                yield return null;
            }

            activeWaitAction = DialogueWaitAction.None;
            _requirePrimaryForPatch = false;
            _activeWrongPortHint = string.Empty;
            _requiredKeywordsToWait.Clear();
            if (subtitleUI != null)
            {
                subtitleUI.HideActionHint();
            }
        }

        private bool CheckConnectPortSatisfied(SubscriberId expected)
        {
            if (lineRouter == null) return true;
            bool targetConnected = expected == SubscriberId.None || lineRouter.IsPortConnected(expected);
            if (!targetConnected) return false;
            if (_requirePrimaryForPatch && activeCall != null)
            {
                return lineRouter.IsPortConnected(activeCall.subscriberPort);
            }
            return true;
        }

        private bool CheckImmediateWaitCondition(DialogueWaitAction action, SubscriberId expected)
        {
            return action switch
            {
                DialogueWaitAction.WaitOpenBook => bookInspect != null && bookInspect.IsInspecting,
                DialogueWaitAction.WaitConnectPort => CheckConnectPortSatisfied(expected),
                DialogueWaitAction.WaitDisconnectPort => lineRouter != null && !lineRouter.IsPortConnected(expected),
                DialogueWaitAction.WaitTuneRadio => radioSignalMixer != null && radioSignalMixer.IsTunedIn,
                DialogueWaitAction.WaitRecordKeywords => AreAllRequiredKeywordsRecorded(),
                DialogueWaitAction.WaitAllPlugsDisconnected => lineRouter == null || lineRouter.AreAllPlugsAtBase(),
                _ => false
            };
        }

        private bool AreAllRequiredKeywordsRecorded()
        {
            if (_requiredKeywordsToWait.Count == 0)
            {
                return true;
            }
            if (flagsState == null)
            {
                return false;
            }

            for (int i = 0; i < _requiredKeywordsToWait.Count; i++)
            {
                if (!flagsState.HasKeyword(_requiredKeywordsToWait[i]))
                {
                    return false;
                }
            }
            return true;
        }

        private IEnumerator RunFireMissionAssemblyRoutine(DialogueNodeData node, int token, Action<string> onNextNodeResolved)
        {
            _fireMissionSubmitted = false;
            _fireMissionSquare = null;
            _fireMissionOneShell = true;

            bool hasSquare = flagsState != null && flagsState.HasKeyword("sq_16b");
            bool hasAmmo = flagsState != null && flagsState.HasKeyword("ammo_1");

            if (subtitleUI != null)
            {
                subtitleUI.ShowFireMissionAssembly(hasSquare, hasAmmo, (sq, oneShell) =>
                {
                    _fireMissionSquare = sq;
                    _fireMissionOneShell = oneShell;
                    _fireMissionSubmitted = true;
                });
            }

            while (!_fireMissionSubmitted && token == _runToken)
            {
                yield return null;
            }

            if (token != _runToken)
            {
                yield break;
            }

            string sqCode = _fireMissionSquare ?? "16-Б";
            bool oneShell = _fireMissionOneShell;

            string sqWords = SquareCodeToWords(sqCode);
            string ammoLarinWords = oneShell ? "один снаряд" : "три снаряда";
            string ammoZharovWords = oneShell ? "один" : "три";

            FireMissionVoiceVariant variant = FindFireMissionVariant(node, sqCode, oneShell);

            string larinLine = $"Гром, я Маяк. Пристрелочный, квадрат {sqWords}, {ammoLarinWords}.";
            yield return PlayQuickSpokenLineRoutine("ЛАРИН («Маяк»)", LarinColor, larinLine, variant?.larinClip, variant?.larinLineId, token);
            if (token != _runToken) yield break;

            string zharovLine = $"Повторяю: {sqWords}, {ammoZharovWords}, пристрелочный. Так? Даю!";
            yield return PlayQuickSpokenLineRoutine("ЖАРОВ («Гром»)", ZharovColor, zharovLine, variant?.zharovClip, variant?.zharovLineId, token);
            if (token != _runToken) yield break;

            if (roomAtmosphere != null)
            {
                yield return roomAtmosphere.PlayArtilleryShotThenImpactRoutine();
            }
            else
            {
                yield return WaitPausableSeconds(1.1f, token);
            }

            if (token != _runToken) yield break;

            yield return WaitPausableSeconds(0.55f, token);
            if (token != _runToken) yield break;

            bool isCorrect = string.Equals(sqCode, "16-Б", StringComparison.OrdinalIgnoreCase) && oneShell;
            onNextNodeResolved?.Invoke(isCorrect ? node.fireMissionSuccessNodeId : node.fireMissionFailureNodeId);
        }

        private static FireMissionVoiceVariant FindFireMissionVariant(DialogueNodeData node, string sqCode, bool oneShell)
        {
            if (node.fireMissionVoiceVariants == null) return null;
            for (int i = 0; i < node.fireMissionVoiceVariants.Count; i++)
            {
                var v = node.fireMissionVoiceVariants[i];
                if (v != null && string.Equals(v.squareCode, sqCode, StringComparison.OrdinalIgnoreCase) && v.oneShell == oneShell)
                {
                    return v;
                }
            }
            return null;
        }

        private IEnumerator RunBerezaDeathClimaxRoutine(BerezaDeathClimaxData climax, int token)
        {
            _isInScriptedClimax = true;
            _primaryLineHungUp = true;
            isPausedByDisconnect = false;

            SoftCloseBookAndLetter();

            if (deskClock != null) deskClock.SetClock(0, 17, 0f);
            if (subtitleUI != null) subtitleUI.HideAll();

            yield return WaitUnscaledSeconds(0.45f, token);
            if (token != _runToken) yield break;

            float whistleDur = Mathf.Max(0.5f, climax.whistleDuration);
            AudioClip whistleClip = climax.shellWhistleClip != null
                ? climax.shellWhistleClip
                : ProceduralRadioAudio.GetIncomingShellWhistle(whistleDur);
            PlayClimaxOneShot(whistleClip, 0.85f);

            yield return WaitUnscaledSeconds(whistleDur, token);
            if (token != _runToken) yield break;

            AudioClip impactClip = climax.impactAndCrackleClip != null
                ? climax.impactAndCrackleClip
                : ProceduralRadioAudio.GetImpactAndRadioCrackle();
            if (roomAtmosphere != null)
            {
                roomAtmosphere.PlayFrontOneShot(impactClip, 0.92f, 1f);
                roomAtmosphere.TriggerBerezaImpactVisuals();
            }
            else
            {
                PlayClimaxOneShot(impactClip, 0.92f);
            }

            yield return WaitUnscaledSeconds(0.28f, token);
            if (token != _runToken) yield break;

            AudioClip deminClip = ResolveVoiceClip(climax.deminCutOffClip, climax.deminCutOffLineId);
            if (subtitleUI != null)
            {
                float cutDur = (deminClip != null && deminClip.length > 0.05f) ? Mathf.Max(0.25f, deminClip.length * 0.94f) : 1.35f;
                subtitleUI.ShowLine(
                    "ДЁМИН («Берёза»)",
                    DeminColor,
                    "…Маяк! Маяк, по нам…",
                    null,
                    targetRevealDuration: cutDur,
                    hasVoiceClip: deminClip != null && deminClip.length > 0.05f,
                    callId: activeCall != null ? activeCall.callId : null,
                    nodeId: activeNodeId,
                    lineId: climax.deminCutOffLineId);
            }

            if (deminClip != null && deminClip.length > 0.05f)
            {
                yield return PlayAudioClipSyncedRoutine(deminClip, token, allowDisconnectPause: false, allowClickSkip: false);
            }
            else
            {
                yield return WaitUnscaledSeconds(1.4f, token);
            }
            if (token != _runToken) yield break;

            StopSource(callerAmbientSource);
            StopSource(secondaryAmbientSource);

            AudioClip noiseClip = climax.whiteNoiseClip != null
                ? climax.whiteNoiseClip
                : ProceduralRadioAudio.GetWhiteNoiseLoop();
            if (climaxSfxSource != null && noiseClip != null)
            {
                climaxSfxSource.Stop();
                climaxSfxSource.clip = noiseClip;
                climaxSfxSource.loop = true;
                climaxSfxSource.volume = 0.62f;
                climaxSfxSource.Play();
            }

            yield return WaitUnscaledSeconds(Mathf.Max(0.5f, climax.whiteNoiseDuration), token);
            if (token != _runToken) yield break;

            StopSource(climaxSfxSource);
            StopSource(voiceAudioSource);
            if (subtitleUI != null) subtitleUI.HideAll();

            lineRouter?.SetBlackout(true);
            flagsState?.MarkBerezaDestroyed();
            roomAtmosphere?.SetTotalSilence(true);

            yield return WaitUnscaledSeconds(Mathf.Max(1f, climax.absoluteSilenceDuration), token);
            if (token != _runToken) yield break;

            roomAtmosphere?.SetTotalSilence(false);
            lineRouter?.FlashAllAliveLamps();

            yield return WaitUnscaledSeconds(Mathf.Max(0.5f, climax.allLampsBlinkDuration), token);
            if (token != _runToken) yield break;

            _isInScriptedClimax = false;
        }

        /// <summary>
        /// Звонок 2.9: Ранняя концовка «Адрес» (ракета на слове «вре—», дёрганье ламп, удар + сильная тряска, белая вспышка -> чёрный экран).
        /// </summary>
        private IEnumerator RunAddressEarlyEndingClimaxRoutine(DialogueNodeData node, int token)
        {
            _isInScriptedClimax = true;
            _primaryLineHungUp = true;
            isPausedByDisconnect = false;

            SoftCloseBookAndLetter();

            // 1. Реплика Вельского, обрывающаяся на слове «вре—».
            AudioClip velskyClip = ResolveVoiceClip(node.voiceClip, node.lineId);
            if (subtitleUI != null && !string.IsNullOrWhiteSpace(node.subtitleText))
            {
                float dur = (velskyClip != null && velskyClip.length > 0.05f)
                    ? Mathf.Max(0.25f, velskyClip.length * 0.94f)
                    : ComputeFallbackLineDuration(node);
                subtitleUI.ShowLine(
                    node.speakerName,
                    node.speakerColor,
                    node.subtitleText,
                    null,
                    targetRevealDuration: dur,
                    hasVoiceClip: velskyClip != null && velskyClip.length > 0.05f,
                    callId: activeCall != null ? activeCall.callId : null,
                    nodeId: node.nodeId,
                    lineId: node.lineId);
            }

            if (velskyClip != null && velskyClip.length > 0.05f)
            {
                yield return PlayAudioClipSyncedRoutine(velskyClip, token, allowDisconnectPause: false, allowClickSkip: false);
            }
            else
            {
                yield return WaitUnscaledSeconds(ComputeFallbackLineDuration(node), token);
            }
            if (token != _runToken) yield break;

            // 2. Свист ракеты, все лампы коммутатора дёргаются разом, обрыв голоса и белый шум.
            PlayClimaxOneShot(ProceduralRadioAudio.GetIncomingShellWhistle(1.05f), 0.95f);
            lineRouter?.FlashAllAliveLamps();
            yield return WaitUnscaledSeconds(0.65f, token);
            if (token != _runToken) yield break;

            StopSource(callerAmbientSource);
            StopSource(secondaryAmbientSource);
            StopSource(voiceAudioSource);
            if (subtitleUI != null) subtitleUI.HideAll();

            if (climaxSfxSource != null)
            {
                climaxSfxSource.Stop();
                climaxSfxSource.clip = ProceduralRadioAudio.GetWhiteNoiseLoop();
                climaxSfxSource.loop = true;
                climaxSfxSource.volume = 0.72f;
                climaxSfxSource.Play();
            }
            yield return WaitUnscaledSeconds(0.45f, token);
            if (token != _runToken) yield break;

            // 3. Прямое попадание: мощный взрыв, сильная тряска камеры, абсолютная тишина и белая вспышка.
            StopSource(climaxSfxSource);
            roomAtmosphere?.TriggerCloseExplosion(1.0f);
            lineRouter?.SetBlackout(true);
            yield return WaitUnscaledSeconds(0.18f, token);
            if (token != _runToken) yield break;

            roomAtmosphere?.SetTotalSilence(true);
            AudioClip zimaClip = ResolveVoiceClip(node.addressEndingZimaClip, node.addressEndingZimaLineId);
            StopCurrentCall(notifyFinished: false);
            OnAddressEarlyEndingTriggered?.Invoke(zimaClip);
        }

        /// <summary>
        /// Звонок 2.12: 10–12 секундный обстрел Крутояра -> отметка ранения Ларина (LarinInjured = true).
        /// </summary>
        private IEnumerator RunKrutoyarShellingClimaxRoutine(int token)
        {
            _isInScriptedClimax = true;
            _primaryLineHungUp = true;
            isPausedByDisconnect = false;

            SoftCloseBookAndLetter();
            if (deskClock != null) deskClock.SetClock(4, 52, 0.25f);
            if (subtitleUI != null) subtitleUI.HideAll();

            if (roomAtmosphere != null)
            {
                yield return roomAtmosphere.PlayKrutoyarShellingClimaxRoutine(() =>
                {
                    intermissionUI?.PulseMomentaryBlackout(0.75f);
                });
            }
            else
            {
                yield return WaitUnscaledSeconds(4.0f, token);
            }

            if (token != _runToken) yield break;

            flagsState?.SetFlag(StoryFlag.LarinInjured, true);
            _isInScriptedClimax = false;
        }

        private IEnumerator Run0436ShellingClimaxRoutine(int token)
        {
            _isInScriptedClimax = true;
            _primaryLineHungUp = true;
            isPausedByDisconnect = false;

            SoftCloseBookAndLetter();
            if (deskClock != null) deskClock.SetClock(4, 36, 0.35f);
            if (subtitleUI != null) subtitleUI.HideAll();

            if (roomAtmosphere != null)
            {
                yield return roomAtmosphere.Play0436ShellingTransitionRoutine(() =>
                {
                    intermissionUI?.PulseMomentaryBlackout(0.85f);
                });
            }
            else
            {
                yield return WaitUnscaledSeconds(4.0f, token);
            }

            if (token != _runToken) yield break;
            _isInScriptedClimax = false;
        }

        private void SoftCloseBookAndLetter()
        {
            if (bookInspect != null && (bookInspect.IsInspecting || bookInspect.IsPickUpPending))
            {
                bookInspect.PutBookBack();
            }
            if (letterInteraction != null && letterInteraction.IsActive)
            {
                letterInteraction.BeginClose();
            }
        }

        private void PlayClimaxOneShot(AudioClip clip, float volume)
        {
            EnsureAudioSources();
            if (climaxSfxSource != null && clip != null)
            {
                climaxSfxSource.Stop();
                climaxSfxSource.loop = false;
                climaxSfxSource.clip = clip;
                climaxSfxSource.volume = volume;
                climaxSfxSource.Play();
            }
        }

        private IEnumerator WaitForPlayerChoiceRoutine(
            List<DialogueChoiceData> choices,
            int token,
            float timeoutSeconds,
            string timeoutHintPrefix,
            Action<DialogueChoiceData> onChosen,
            Action onTimedOut)
        {
            _visibleChoiceData.Clear();
            var views = new List<SubtitleChoiceView>();

            for (int i = 0; i < choices.Count; i++)
            {
                DialogueChoiceData ch = choices[i];
                if (ch == null) continue;

                bool flagsOk = flagsState == null || flagsState.CheckCondition(ch.requiredFlag, ch.forbiddenFlag, null);
                if (!flagsOk) continue;

                bool keywordOk = flagsState == null || flagsState.HasKeyword(ch.requiredKeywordId);
                if (!keywordOk && !ch.showLockedWhenMissingKeyword) continue;

                int viewIndex = _visibleChoiceData.Count;
                _visibleChoiceData.Add(ch);
                views.Add(new SubtitleChoiceView
                {
                    Index = viewIndex,
                    Text = ch.choiceText,
                    Interactable = keywordOk,
                    LockedReason = keywordOk ? string.Empty : "не записано в журнал"
                });
            }

            if (views.Count == 0)
            {
                onChosen?.Invoke(null);
                yield break;
            }

            isWaitingForPlayerChoice = true;
            _selectedChoiceIndex = -1;

            if (subtitleUI != null)
            {
                subtitleUI.ShowChoices(views);
            }

            float remaining = timeoutSeconds > 0.1f ? timeoutSeconds : -1f;
            int lastShownSec = -1;

            while (_selectedChoiceIndex < 0 && token == _runToken)
            {
                if (remaining >= 0f && !isPausedByDisconnect)
                {
                    remaining -= Time.deltaTime;
                    int sec = Mathf.CeilToInt(Mathf.Max(0f, remaining));
                    if (sec != lastShownSec && subtitleUI != null)
                    {
                        lastShownSec = sec;
                        string prefix = string.IsNullOrWhiteSpace(timeoutHintPrefix) ? "Время на решение" : timeoutHintPrefix;
                        subtitleUI.ShowActionHint($"{prefix}: {sec}с");
                    }

                    if (remaining <= 0f)
                    {
                        isWaitingForPlayerChoice = false;
                        if (subtitleUI != null)
                        {
                            subtitleUI.HideChoices();
                            subtitleUI.HideActionHint();
                        }
                        onTimedOut?.Invoke();
                        yield break;
                    }
                }

                yield return null;
            }

            isWaitingForPlayerChoice = false;
            if (subtitleUI != null)
            {
                subtitleUI.HideChoices();
                if (timeoutSeconds > 0.1f) subtitleUI.HideActionHint();
            }

            if (token == _runToken && _selectedChoiceIndex >= 0 && _selectedChoiceIndex < _visibleChoiceData.Count)
            {
                onChosen?.Invoke(_visibleChoiceData[_selectedChoiceIndex]);
            }
        }

        private void PauseActiveCallByDisconnect(SubscriberId disconnectedPort, string customHint = null)
        {
            if (isPausedByDisconnect || activeCall == null || _isInScriptedClimax)
            {
                return;
            }

            isPausedByDisconnect = true;
            _pausedRequiredPort = disconnectedPort;

            if (voiceAudioSource != null && voiceAudioSource.isPlaying) voiceAudioSource.Pause();
            if (callerAmbientSource != null && callerAmbientSource.isPlaying) callerAmbientSource.Pause();
            if (secondaryAmbientSource != null && secondaryAmbientSource.isPlaying) secondaryAmbientSource.Pause();

            string portName = SubscriberIdUtility.ToDisplayName(disconnectedPort);
            string hint = !string.IsNullOrWhiteSpace(customHint)
                ? customHint
                : $"Связь прервана — подключите линию «{portName}» (порт {(int)disconnectedPort})";

            subtitleUI?.SetDisconnectedPauseHint(true, hint);
            lineRouter?.SetPortRemoteHangUp(disconnectedPort, false, playClick: false);
            lineRouter?.SetPortOnPausedHold(disconnectedPort, true);
            lineRouter?.PlayRelayClick(0.92f, 1.02f);
        }

        private void ResumeActiveCallAfterReconnect()
        {
            if (!isPausedByDisconnect || activeCall == null)
            {
                return;
            }

            isPausedByDisconnect = false;
            SubscriberId resumedPort = _pausedRequiredPort != SubscriberId.None ? _pausedRequiredPort : activeCall.subscriberPort;
            _pausedRequiredPort = SubscriberId.None;

            lineRouter?.SetPortOnPausedHold(resumedPort, false);
            if (voiceAudioSource != null && voiceAudioSource.clip != null) voiceAudioSource.UnPause();
            if (callerAmbientSource != null && callerAmbientSource.clip != null) callerAmbientSource.UnPause();
            if (secondaryAmbientSource != null && secondaryAmbientSource.clip != null) secondaryAmbientSource.UnPause();
            subtitleUI?.SetDisconnectedPauseHint(false, string.Empty);

            // Если это было соединение двух абонентов и второй шнур уже воткнут — сразу продолжаем!
            if (activeWaitAction == DialogueWaitAction.WaitConnectPort && CheckConnectPortSatisfied(_expectedSubscriber))
            {
                _waitConditionSatisfied = true;
            }
        }

        private void ApplyNodeEffects(DialogueNodeData node)
        {
            if (flagsState != null && node.flagToSet != StoryFlag.None)
            {
                flagsState.SetFlag(node.flagToSet, node.flagValue);
            }

            if (notesPage != null && !string.IsNullOrWhiteSpace(node.logbookNoteToAdd))
            {
                notesPage.AddNote(node.logbookNoteToAdd);
            }

            if (node.stopSecondaryAmbient)
            {
                StopSource(secondaryAmbientSource);
                _activeSecondaryPort = SubscriberId.None;
            }

            if (node.remoteHangUpPorts != null && node.remoteHangUpPorts.Count > 0 && lineRouter != null)
            {
                for (int i = 0; i < node.remoteHangUpPorts.Count; i++)
                {
                    SubscriberId p = node.remoteHangUpPorts[i];
                    if (p == SubscriberId.None) continue;
                    lineRouter.SetPortRemoteHangUp(p, true, playClick: true);
                    if (p == _activeSecondaryPort)
                    {
                        _activeSecondaryPort = SubscriberId.None;
                        StopSource(secondaryAmbientSource);
                    }
                    if (activeCall != null && p == activeCall.subscriberPort)
                    {
                        _primaryLineHungUp = true;
                        StopSource(callerAmbientSource);
                    }
                }
            }

            if (node.hangUpPrimaryLine && activeCall != null)
            {
                _primaryLineHungUp = true;
                StopSource(callerAmbientSource);
                lineRouter?.SetPortRemoteHangUp(activeCall.subscriberPort, true, playClick: true);
                if (activeCall.requiresRadioTuning)
                {
                    radioSignalMixer?.ClearCallTuningProfile();
                    subtitleUI?.SetRadioClarity(1f);
                }
            }

            if (roomAtmosphere != null && node.roomEffect != RoomEventEffect.None)
            {
                roomAtmosphere.ExecuteRoomEffect(node.roomEffect);
            }
        }

        private void ApplyChoiceEffects(DialogueChoiceData choice)
        {
            if (flagsState != null && choice.flagToSet != StoryFlag.None)
            {
                flagsState.SetFlag(choice.flagToSet, choice.flagValue);
            }

            if (notesPage != null && !string.IsNullOrWhiteSpace(choice.logbookNoteToAdd))
            {
                notesPage.AddNote(choice.logbookNoteToAdd);
            }
        }

        private void HandleKeywordClicked(string keywordId, string displayText)
        {
            if (flagsState == null || isPausedByDisconnect)
            {
                return;
            }

            bool newlyRecorded = flagsState.RecordKeyword(keywordId, displayText);
            if (!newlyRecorded)
            {
                return;
            }

            // Особые записи журнала/книги по ключевым словам Ночей 2 и 3:
            if (string.Equals(keywordId, "courier_skvorets", StringComparison.OrdinalIgnoreCase) && notesPage != null)
            {
                notesPage.AddNote("Гонец с конвертом — „Скворец“");
            }
            else if (string.Equals(keywordId, "kobra_offline_30m", StringComparison.OrdinalIgnoreCase) && notesPage != null)
            {
                notesPage.AddNote("Кобра вне связи 30 мин — до 03:50");
            }
            else
            {
                TriggerQuickPencilJot();
            }

            spreadController?.RefreshSpread2();
            subtitleUI?.RefreshRecordedKeywords(id => flagsState.HasKeyword(id));

            if (activeWaitAction == DialogueWaitAction.WaitRecordKeywords && AreAllRequiredKeywordsRecorded())
            {
                _waitConditionSatisfied = true;
            }
        }

        private void TriggerQuickPencilJot()
        {
            if (pencilAnimator == null) return;

            if (!pencilAnimator.IsWriting && notesPage != null)
            {
                int row = _keywordJotRowCounter++ % 5;
                float v = 1f - ((260f + row * 95f) / 1430f);
                float localX = Mathf.Lerp(-0.1075f, 0.1075f, v);
                float localYStart = Mathf.Lerp(0.002f, 0.156f, 0.16f);
                float localYEnd = Mathf.Lerp(0.002f, 0.156f, 0.64f);
                Vector3 localStart = new Vector3(localX, localYStart, LogbookPencilAnimator.SampleCurvedPageSurfaceZ(localYStart));
                Vector3 localEnd = new Vector3(localX, localYEnd, LogbookPencilAnimator.SampleCurvedPageSurfaceZ(localYEnd));

                pencilAnimator.PlayWriteAnimation(notesPage.transform, localStart, localEnd, 0.72f);
            }
            else
            {
                pencilAnimator.PlayShortScratchSound();
            }
        }

        private void HandleChoiceSelected(int choiceIndex)
        {
            if (isWaitingForPlayerChoice && !isPausedByDisconnect)
            {
                _selectedChoiceIndex = choiceIndex;
            }
        }

        private void HandleSubtitleAdvanceClicked()
        {
            if (!isPausedByDisconnect && !isWaitingForPlayerChoice && !_isInScriptedClimax)
            {
                _advanceLineRequested = true;
            }
        }

        private void HandleBookSubscriberClicked(string subscriberBookKey, string displayName)
        {
            if (isPausedByDisconnect || activeWaitAction != DialogueWaitAction.WaitClickSubscriberInBook)
            {
                return;
            }

            string expectedKey = SubscriberIdUtility.ToBookKey(_expectedSubscriber);
            if (string.IsNullOrEmpty(expectedKey) ||
                string.Equals(subscriberBookKey, expectedKey, StringComparison.OrdinalIgnoreCase))
            {
                _waitConditionSatisfied = true;
            }
        }

        private void HandleAnyPortConnected(SubscriberId port)
        {
            // 1. Возврат шнура в оборванную линию -> плавно продолжаем ровно с места обрыва!
            if (activeCall != null && isPausedByDisconnect)
            {
                SubscriberId needed = _pausedRequiredPort != SubscriberId.None ? _pausedRequiredPort : activeCall.subscriberPort;
                if (port == needed)
                {
                    ResumeActiveCallAfterReconnect();
                    return;
                }

                // Если игрок пытается подключить адресата при выдернутом звонящем — напоминаем!
                if (_requirePrimaryForPatch)
                {
                    subtitleUI?.SetDisconnectedPauseHint(true, "Сначала оставьте звонящего на линии и соедините вторым шнуром");
                }
                else
                {
                    string neededName = SubscriberIdUtility.ToDisplayName(needed);
                    subtitleUI?.SetDisconnectedPauseHint(true, $"Связь прервана — подключите линию «{neededName}» (порт {(int)needed})");
                }
                return;
            }

            // 2. Мульти-портовый исходящий хаб (2.3, 2.4, 2.10)
            if (activeWaitAction == DialogueWaitAction.WaitOutgoingPortChoice)
            {
                for (int i = 0; i < _activePortRoutes.Count; i++)
                {
                    if (_activePortRoutes[i].port == port)
                    {
                        _triggeredPortRoute = _activePortRoutes[i];
                        return;
                    }
                }

                // Неверное гнездо — даём ясную подсказку без софтлока!
                if (_activePortRoutes.Count > 0 && subtitleUI != null)
                {
                    var names = new List<string>();
                    for (int i = 0; i < _activePortRoutes.Count; i++)
                    {
                        names.Add($"«{SubscriberIdUtility.ToDisplayName(_activePortRoutes[i].port)}»");
                    }
                    subtitleUI.ShowActionHint($"Неверное гнездо — подключите {string.Join(" или ", names)}");
                }
                return;
            }

            // 3. Внутренний входящий вызов (2.4 Ромашка, 2.10 Кобра, 2.12 Сокол-2)
            if (activeWaitAction == DialogueWaitAction.WaitIncomingRingAnswer)
            {
                if (port == _expectedSubscriber)
                {
                    _waitConditionSatisfied = true;
                }
                else if (subtitleUI != null && _expectedSubscriber != SubscriberId.None)
                {
                    string targetName = SubscriberIdUtility.ToDisplayName(_expectedSubscriber);
                    subtitleUI.ShowActionHint($"Ответьте на мигающую линию «{targetName}»");
                }
                return;
            }

            // 4. Ожидание соединения / исходящего вызова (WaitConnectPort)
            if (!isPausedByDisconnect && activeWaitAction == DialogueWaitAction.WaitConnectPort)
            {
                if (_expectedSubscriber == SubscriberId.None || port == _expectedSubscriber)
                {
                    if (CheckConnectPortSatisfied(_expectedSubscriber))
                    {
                        _waitConditionSatisfied = true;
                    }
                    else if (_requirePrimaryForPatch)
                    {
                        subtitleUI?.ShowActionHint("Сначала оставьте звонящего на линии и соедините вторым шнуром");
                    }
                }
                else if (activeCall != null && port != activeCall.subscriberPort)
                {
                    string hint = !string.IsNullOrWhiteSpace(_activeWrongPortHint)
                        ? _activeWrongPortHint
                        : $"Нужно подключить «{SubscriberIdUtility.ToDisplayName(_expectedSubscriber)}»";
                    subtitleUI?.ShowActionHint(hint);
                }
            }
        }

        private void HandleAnyPortDisconnected(SubscriberId port)
        {
            if (activeWaitAction == DialogueWaitAction.WaitDisconnectPort &&
                (_expectedSubscriber == SubscriberId.None || port == _expectedSubscriber))
            {
                _waitConditionSatisfied = true;
                return;
            }

            if (activeWaitAction == DialogueWaitAction.WaitAllPlugsDisconnected)
            {
                if (lineRouter == null || lineRouter.AreAllPlugsAtBase())
                {
                    _waitConditionSatisfied = true;
                }
                return;
            }

            if (activeCall == null || _isInScriptedClimax)
            {
                return;
            }

            // Если игрок преждевременно выдернул активную ВТОРУЮ/исходящую линию (Кобра, Гром, Якорь, Ромашка и т.д.)
            if (_activeSecondaryPort != SubscriberId.None && port == _activeSecondaryPort)
            {
                PauseActiveCallByDisconnect(_activeSecondaryPort);
                return;
            }

            if (port != activeCall.subscriberPort || _primaryLineHungUp)
            {
                return;
            }

            // В исходящем вызове 1.3 («Ёж» -> «Гром») разрешаем освободить шнур «Ежа» для подключения «Грома» без паузы,
            // но для строгого patch-соединения (1.2, 1.4, 1.5, 2.6) показываем точное предупреждение и ставим на паузу!
            if (activeWaitAction == DialogueWaitAction.WaitConnectPort && !_requirePrimaryForPatch)
            {
                return;
            }

            if (activeCall.pauseAndResumeOnDisconnect)
            {
                string patchHint = _requirePrimaryForPatch
                    ? "Сначала оставьте звонящего на линии и соедините вторым шнуром"
                    : null;
                PauseActiveCallByDisconnect(activeCall.subscriberPort, patchHint);
                return;
            }

            if (activeCall.treatHangUpAsRefusal)
            {
                if (flagsState != null && activeCall.flagOnHangUp != StoryFlag.None)
                {
                    flagsState.SetFlag(activeCall.flagOnHangUp, activeCall.flagOnHangUpValue);
                }

                flagsState?.MarkCallCompleted(activeCall.callId);
                StopCurrentCall(notifyFinished: true, hungUpEarly: true);
            }
        }

        private void StartCallerAmbient(CallScenarioAsset call)
        {
            if (callerAmbientSource == null) return;
            callerAmbientSource.Stop();
            if (!call.autoStartWithoutRinging && lineRouter != null && !lineRouter.IsPortConnected(call.subscriberPort))
            {
                return;
            }
            AudioClip clip = call.callerAmbientLoop != null
                ? call.callerAmbientLoop
                : ProceduralRadioAudio.GetCallerAmbient(call.proceduralAmbientProfile);
            if (clip != null)
            {
                callerAmbientSource.clip = clip;
                callerAmbientSource.loop = true;
                callerAmbientSource.volume = call.callerAmbientVolume;
                callerAmbientSource.Play();
            }
        }

        private SubscriberId ResolveRequiredPortForNode(CallScenarioAsset call, DialogueNodeData node)
        {
            if (_isInScriptedClimax || call == null || node == null)
            {
                return SubscriberId.None;
            }

            if (string.IsNullOrWhiteSpace(node.subtitleText))
            {
                return SubscriberId.None;
            }

            if ((node.berezaClimax != null && node.berezaClimax.enabled) ||
                node.triggerAddressEndingClimax ||
                node.triggerKrutoyarShellingClimax ||
                node.trigger0436ShellingClimax)
            {
                return SubscriberId.None;
            }

            if (IsLarinSpeaker(node.speakerName))
            {
                if (TryResolveAddressedSubscriber(node.subtitleText, out SubscriberId addressed))
                {
                    return addressed;
                }

                if (_activeSecondaryPort != SubscriberId.None)
                {
                    return _activeSecondaryPort;
                }

                return !_primaryLineHungUp ? call.subscriberPort : SubscriberId.None;
            }

            if (TryResolveSpeakerSubscriber(node.speakerName, out SubscriberId speakerPort))
            {
                return speakerPort;
            }

            if (_activeSecondaryPort != SubscriberId.None)
            {
                return _activeSecondaryPort;
            }

            return !_primaryLineHungUp ? call.subscriberPort : SubscriberId.None;
        }

        private static string BuildConnectPortHint(DialogueNodeData node, SubscriberId requiredPort)
        {
            string portName = SubscriberIdUtility.ToDisplayName(requiredPort);
            int portNum = (int)requiredPort;
            if (node != null && IsLarinSpeaker(node.speakerName))
            {
                return $"Подключите линию «{portName}» (порт {portNum}), чтобы ответить";
            }

            return $"Связь прервана — подключите линию «{portName}» (порт {portNum})";
        }

        private static bool IsLarinSpeaker(string speaker)
        {
            if (string.IsNullOrWhiteSpace(speaker)) return false;
            string low = speaker.ToLowerInvariant();
            return low.Contains("ларин") || low.Contains("маяк");
        }

        private static bool TryResolveSpeakerSubscriber(string speaker, out SubscriberId port)
        {
            port = SubscriberId.None;
            if (string.IsNullOrWhiteSpace(speaker)) return false;
            string low = speaker.ToLowerInvariant();
            if (low.Contains("берёз") || low.Contains("берез") || low.Contains("дёмин") || low.Contains("демин")) { port = SubscriberId.Bereza; return true; }
            if (low.Contains("сокол") || low.Contains("вельский")) { port = SubscriberId.Sokol2; return true; }
            if (low.Contains("кобр")) { port = SubscriberId.Kobra; return true; }
            if (low.Contains("гром") || low.Contains("жаров")) { port = SubscriberId.Grom; return true; }
            if (low.Contains("ёж") || low.Contains("еж") || low.Contains("костров")) { port = SubscriberId.Yozh; return true; }
            if (low.Contains("шил") || low.Contains("мальцев")) { port = SubscriberId.Shilo; return true; }
            if (low.Contains("ромашк") || low.Contains("лисин")) { port = SubscriberId.Romashka; return true; }
            if (low.Contains("кузниц") || low.Contains("бойко")) { port = SubscriberId.Kuznitsa; return true; }
            if (low.Contains("якор") || low.Contains("рудой")) { port = SubscriberId.Yakor; return true; }
            if (low.Contains("топол") || low.Contains("гулько") || low.Contains("зима") ||
                low.Contains("сорок") || low.Contains("митя") || low.Contains("вера") || low.Contains("скворец"))
            {
                port = SubscriberId.OpenChannel;
                return true;
            }
            return false;
        }

        private static bool TryResolveAddressedSubscriber(string subtitleText, out SubscriberId port)
        {
            port = SubscriberId.None;
            if (string.IsNullOrWhiteSpace(subtitleText)) return false;

            string trimmed = StripKeywordMarkup(subtitleText).TrimStart(' ', '\t', '\r', '\n', '…', '.', '—', '-', '«', '"');
            string low = trimmed.ToLowerInvariant();

            if (StartsWithCallsign(low, "берёза") || StartsWithCallsign(low, "береза") || StartsWithCallsign(low, "берёзе")) { port = SubscriberId.Bereza; return true; }
            if (StartsWithCallsign(low, "сокол-2") || StartsWithCallsign(low, "сокол-два") || StartsWithCallsign(low, "соколу-2") || StartsWithCallsign(low, "соколу-два")) { port = SubscriberId.Sokol2; return true; }
            if (StartsWithCallsign(low, "кобра") || StartsWithCallsign(low, "кобре")) { port = SubscriberId.Kobra; return true; }
            if (StartsWithCallsign(low, "гром") || StartsWithCallsign(low, "грому")) { port = SubscriberId.Grom; return true; }
            if (StartsWithCallsign(low, "ёж") || StartsWithCallsign(low, "еж") || StartsWithCallsign(low, "ёжу") || StartsWithCallsign(low, "ежу")) { port = SubscriberId.Yozh; return true; }
            if (StartsWithCallsign(low, "шило") || StartsWithCallsign(low, "шилу")) { port = SubscriberId.Shilo; return true; }
            if (StartsWithCallsign(low, "ромашка") || StartsWithCallsign(low, "ромашке")) { port = SubscriberId.Romashka; return true; }
            if (StartsWithCallsign(low, "кузница") || StartsWithCallsign(low, "кузнице")) { port = SubscriberId.Kuznitsa; return true; }
            if (StartsWithCallsign(low, "якорь") || StartsWithCallsign(low, "якорю")) { port = SubscriberId.Yakor; return true; }
            return false;
        }

        private static bool StartsWithCallsign(string lowerText, string token)
        {
            if (!lowerText.StartsWith(token, StringComparison.Ordinal)) return false;
            if (lowerText.Length == token.Length) return true;
            char next = lowerText[token.Length];
            return !char.IsLetterOrDigit(next);
        }

        private void StartSecondaryAmbient(AudioClip customClip, SubscriberAmbientProfile profile, float volume)
        {
            EnsureAudioSources();
            if (secondaryAmbientSource == null) return;
            secondaryAmbientSource.Stop();
            AudioClip clip = customClip != null ? customClip : ProceduralRadioAudio.GetCallerAmbient(profile);
            if (clip != null)
            {
                secondaryAmbientSource.clip = clip;
                secondaryAmbientSource.loop = true;
                secondaryAmbientSource.volume = Mathf.Clamp01(volume);
                secondaryAmbientSource.Play();
            }
        }

        private IEnumerator WaitPausableSeconds(float seconds, int token)
        {
            float remaining = seconds;
            while (remaining > 0f && token == _runToken)
            {
                if (!isPausedByDisconnect || _isInScriptedClimax)
                {
                    remaining -= Time.deltaTime;
                }
                yield return null;
            }
        }

        private IEnumerator WaitUnscaledSeconds(float seconds, int token)
        {
            float remaining = seconds;
            while (remaining > 0f && token == _runToken)
            {
                remaining -= Time.unscaledDeltaTime;
                yield return null;
            }
        }

        private static float PickDistinctRadioFrequency(float currentKnob)
        {
            for (int attempt = 0; attempt < 10; attempt++)
            {
                float candidate = UnityEngine.Random.Range(0.15f, 0.85f);
                if (Mathf.Abs(candidate - currentKnob) >= 0.22f)
                {
                    return candidate;
                }
            }
            return currentKnob < 0.5f ? 0.78f : 0.22f;
        }

        private static string SquareCodeToWords(string sqCode)
        {
            return sqCode switch
            {
                "16-Б" => "шестнадцать-Б",
                "16-В" => "шестнадцать-В",
                "15-Б" => "пятнадцать-Б",
                _ => sqCode
            };
        }

        private static string StripKeywordMarkup(string raw)
        {
            return System.Text.RegularExpressions.Regex.Replace(raw ?? string.Empty, @"\[([^|\]]+)\|([^\]]+)\]", "$1");
        }

        private static string SanitizeSpeakerKey(string speaker)
        {
            if (string.IsNullOrWhiteSpace(speaker)) return "narrator";
            string low = speaker.ToLowerInvariant();
            if (low.Contains("дёмин")) return "demin";
            if (low.Contains("ларин")) return "larin";
            if (low.Contains("бойко")) return "boiko";
            if (low.Contains("кобра")) return "kobra";
            if (low.Contains("костров")) return "kostrov";
            if (low.Contains("жаров")) return "zharov";
            if (low.Contains("мальцев")) return "malcev";
            if (low.Contains("лисина")) return "lisina";
            if (low.Contains("рудой")) return "rudoi";
            if (low.Contains("вельский")) return "velsky";
            if (low.Contains("гулько")) return "gulko";
            if (low.Contains("зима")) return "zima";
            if (low.Contains("митя")) return "mitya";
            if (low.Contains("вера")) return "vera";
            if (low.Contains("скворец")) return "skvorets";
            return "voice";
        }

        private static int CompareCallIds(string a, string b)
        {
            string[] pa = (a ?? string.Empty).Split('.');
            string[] pb = (b ?? string.Empty).Split('.');
            int len = Mathf.Max(pa.Length, pb.Length);
            for (int i = 0; i < len; i++)
            {
                int va = (i < pa.Length && int.TryParse(pa[i], out int ia)) ? ia : 0;
                int vb = (i < pb.Length && int.TryParse(pb[i], out int ib)) ? ib : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return string.CompareOrdinal(a, b);
        }

        private static void StopSource(AudioSource src)
        {
            if (src != null)
            {
                src.Stop();
                src.clip = null;
            }
        }

        private void EnsureAudioSources()
        {
            if (voiceAudioSource == null) voiceAudioSource = gameObject.AddComponent<AudioSource>();
            voiceAudioSource.playOnAwake = false;
            voiceAudioSource.loop = false;
            voiceAudioSource.spatialBlend = 0f;

            if (callerAmbientSource == null) callerAmbientSource = gameObject.AddComponent<AudioSource>();
            callerAmbientSource.playOnAwake = false;
            callerAmbientSource.loop = true;
            callerAmbientSource.spatialBlend = 0f;

            if (secondaryAmbientSource == null)
            {
                GameObject secGo = new GameObject("SecondaryCallerAmbientSource");
                secGo.transform.SetParent(transform, false);
                secondaryAmbientSource = secGo.AddComponent<AudioSource>();
                var hp = secGo.AddComponent<AudioHighPassFilter>();
                hp.cutoffFrequency = 320f;
                var lp = secGo.AddComponent<AudioLowPassFilter>();
                lp.cutoffFrequency = 3100f;
            }
            secondaryAmbientSource.playOnAwake = false;
            secondaryAmbientSource.loop = true;
            secondaryAmbientSource.spatialBlend = 0f;

            if (climaxSfxSource == null)
            {
                GameObject sfxGo = new GameObject("ClimaxRadioSfxSource");
                sfxGo.transform.SetParent(transform, false);
                climaxSfxSource = sfxGo.AddComponent<AudioSource>();
            }
            climaxSfxSource.playOnAwake = false;
            climaxSfxSource.loop = false;
            climaxSfxSource.spatialBlend = 0f;
        }
    }
}
