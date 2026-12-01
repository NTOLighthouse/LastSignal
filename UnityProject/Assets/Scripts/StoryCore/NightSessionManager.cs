using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace LastSignal.StoryCore
{
    /// <summary>
    /// Главный оркестратор смен (Ночь 1, Ночь 2, Ночь 3).
    /// Управляет игровыми часами, расписанием входящих (1–3 параллельные линии) и исходящих звонков,
    /// сохранениями между ночами, титрами переходов и запуском концовок.
    /// </summary>
    public sealed class NightSessionManager : MonoBehaviour
    {
        [Header("Ссылки на модули ядра")]
        [SerializeField] private StoryFlagsState flagsState;
        [SerializeField] private SwitchboardLineRouter lineRouter;
        [SerializeField] private DialogueRunner dialogueRunner;
        [SerializeField] private DeskClockController deskClock;
        [SerializeField] private RoomAtmosphereController roomAtmosphere;
        [SerializeField] private HeadphonesActionController headphonesAction;
        [SerializeField] private IntermissionAndEndingUI intermissionUI;
        [SerializeField] private LogbookSpreadController spreadController;

        [Header("Расписание трёх ночей (ScriptableObject)")]
        [SerializeField] private List<NightScheduleAsset> nightSchedules = new List<NightScheduleAsset>();

        [Header("Параметры запуска")]
        [Tooltip("Автоматически начинать Ночь 1 при нажатии Play.")]
        [SerializeField] private bool autoStartOnPlay = false;
        [SerializeField] private bool showOpeningTitleCard = true;
        [SerializeField, Range(0, 2)] private int startNightIndex = 0;

        [Header("Живое состояние смены (только чтение в Inspector)")]
        [SerializeField] private int activeNightIndex = -1;
        [SerializeField] private string currentClockDisplay = "23:40";
        [SerializeField] private int remainingScheduledCallsCount;
        [SerializeField] private bool nightRunning;

        [Header("События завершения ночей (для подключения следующей смены)")]
        [SerializeField] private UnityEngine.Events.UnityEvent onNight1CompletedEvent = new UnityEngine.Events.UnityEvent();
        [SerializeField] private UnityEngine.Events.UnityEvent onNight2CompletedEvent = new UnityEngine.Events.UnityEvent();

        private readonly List<CallScenarioAsset> _pendingIncomingCalls = new List<CallScenarioAsset>();
        private readonly List<CallScenarioAsset> _availableOutgoingCalls = new List<CallScenarioAsset>();
        private readonly Queue<CallScenarioAsset> _answeredCallQueue = new Queue<CallScenarioAsset>();

        private NightScheduleAsset _currentSchedule;
        private float _sequenceCooldownTimer;
        private bool _endingTriggered;
        private Coroutine _transitionCoroutine;
        private Coroutine _midPauseExplosionCoroutine;

        public NightScheduleAsset CurrentSchedule => _currentSchedule;
        public bool IsNightRunning => nightRunning;
        public bool IsEndingTriggered => _endingTriggered;

        public event Action<NightScheduleAsset> OnNightStarted;
        public event Action<NightScheduleAsset> OnNightCompleted;
        public event Action OnNight1Completed;
        public event Action OnNight2Completed;
        public event Action<EndingType> OnEndingTriggered;

        private void OnEnable()
        {
            if (lineRouter != null)
            {
                lineRouter.OnIncomingCallAnswered += HandleIncomingCallAnswered;
                lineRouter.OnIncomingCallTimedOut += HandleIncomingCallTimedOut;
                lineRouter.OnNonRingingPortConnected += HandleNonRingingPortConnected;
            }

            if (dialogueRunner != null)
            {
                dialogueRunner.OnCallFinished += HandleCallFinished;
                dialogueRunner.OnEndingRequested += TriggerEnding;
                dialogueRunner.OnAddressEarlyEndingTriggered += HandleAddressEarlyEnding;
            }

            if (headphonesAction != null)
            {
                headphonesAction.OnHeadphonesRemoved += HandleHeadphonesRemoved;
            }
        }

        private void OnDisable()
        {
            if (lineRouter != null)
            {
                lineRouter.OnIncomingCallAnswered -= HandleIncomingCallAnswered;
                lineRouter.OnIncomingCallTimedOut -= HandleIncomingCallTimedOut;
                lineRouter.OnNonRingingPortConnected -= HandleNonRingingPortConnected;
            }

            if (dialogueRunner != null)
            {
                dialogueRunner.OnCallFinished -= HandleCallFinished;
                dialogueRunner.OnEndingRequested -= TriggerEnding;
                dialogueRunner.OnAddressEarlyEndingTriggered -= HandleAddressEarlyEnding;
            }

            if (headphonesAction != null)
            {
                headphonesAction.OnHeadphonesRemoved -= HandleHeadphonesRemoved;
            }
        }

        private void Start()
        {
            if (autoStartOnPlay && nightSchedules.Count > 0)
            {
                int clampedStart = Mathf.Clamp(startNightIndex, 0, nightSchedules.Count - 1);
                StartNight(clampedStart);
            }
        }

        private void Update()
        {
            if (deskClock != null)
            {
                currentClockDisplay = deskClock.FormattedTime;
            }

            if (!nightRunning || _endingTriggered || _currentSchedule == null)
            {
                return;
            }

            if (_sequenceCooldownTimer > 0f)
            {
                _sequenceCooldownTimer -= Time.deltaTime;
            }

            TryDispatchScheduledCalls();
            TryStartNextQueuedDialogue();
            CheckNightCompletion();
        }

        [ContextMenu("Запустить Ночь 1")]
        public void StartNight1FromMenu() => StartNight(0);

        [ContextMenu("Запустить Ночь 2")]
        public void StartNight2FromMenu() => StartNight(1);

        [ContextMenu("Запустить Ночь 3")]
        public void StartNight3FromMenu() => StartNight(2);

        /// <summary>
        /// Централизованный полный сброс всего состояния прохождения (сюжетные флаги, история звонков,
        /// комната, книга и все счётчики обучения). Вызывается при чистом старте Ночи 1 и «Начать заново».
        /// </summary>
        public void ResetAllRunState()
        {
            if (_transitionCoroutine != null)
            {
                StopCoroutine(_transitionCoroutine);
                _transitionCoroutine = null;
            }

            if (_midPauseExplosionCoroutine != null)
            {
                StopCoroutine(_midPauseExplosionCoroutine);
                _midPauseExplosionCoroutine = null;
            }

            _endingTriggered = false;
            nightRunning = false;
            activeNightIndex = -1;
            _currentSchedule = null;
            _sequenceCooldownTimer = 0f;
            remainingScheduledCallsCount = 0;

            _pendingIncomingCalls.Clear();
            _availableOutgoingCalls.Clear();
            _answeredCallQueue.Clear();

            dialogueRunner?.ResetRunState();

            SubtitleDialogueUI sub = FindFirstObjectByType<SubtitleDialogueUI>(FindObjectsInactive.Include);
            sub?.ResetTutorialHints();
            sub?.HideAll();

            flagsState?.ResetAll();

            lineRouter?.ClearAllRingingLines();
            lineRouter?.ClearDamagedPorts();
            lineRouter?.ForceReturnAllPlugsHome();

            roomAtmosphere?.ResetToNight1CleanState();
            headphonesAction?.ResetActionState();
            intermissionUI?.HideImmediate();
            spreadController?.ResetRunState();
        }

        /// <summary>
        /// Запускает указанную смену (0 = Ночь 1, 1 = Ночь 2, 2 = Ночь 3) с сохранением контрольной точки.
        /// </summary>
        public void StartNight(int scheduleIndex)
        {
            if (scheduleIndex < 0 || scheduleIndex >= nightSchedules.Count || nightSchedules[scheduleIndex] == null)
            {
                Debug.LogWarning($"[NightSessionManager] Не найден NightScheduleAsset по индексу {scheduleIndex}.", this);
                return;
            }

            if (scheduleIndex == 0)
            {
                ResetAllRunState();
            }

            if (_transitionCoroutine != null)
            {
                StopCoroutine(_transitionCoroutine);
                _transitionCoroutine = null;
            }

            if (_midPauseExplosionCoroutine != null)
            {
                StopCoroutine(_midPauseExplosionCoroutine);
                _midPauseExplosionCoroutine = null;
            }

            PrepareNightState(scheduleIndex);

            if (showOpeningTitleCard && intermissionUI != null && !string.IsNullOrWhiteSpace(_currentSchedule.openingTypewriterText))
            {
                if (_currentSchedule.nightNumber == 1)
                {
                    roomAtmosphere?.PrepareLampUnlitForIntro();
                }
                _transitionCoroutine = StartCoroutine(BeginNightAfterOpeningCardRoutine(_currentSchedule));
            }
            else
            {
                roomAtmosphere?.SetTotalSilence(false);
                ActivateNightGameplay();
            }
        }

        private void PrepareNightState(int scheduleIndex)
        {
            _endingTriggered = false;
            nightRunning = false;
            activeNightIndex = scheduleIndex;
            _currentSchedule = nightSchedules[scheduleIndex];

            dialogueRunner?.StopCurrentCall(notifyFinished: false);
            lineRouter?.ClearAllRingingLines();
            _pendingIncomingCalls.Clear();
            _availableOutgoingCalls.Clear();
            _answeredCallQueue.Clear();

            if (flagsState != null)
            {
                flagsState.SetCurrentNight(_currentSchedule.nightNumber);
                if (_currentSchedule.nightNumber == 3)
                {
                    flagsState.ResetNight3TransientFlags();
                }
                else if (_currentSchedule.nightNumber == 2)
                {
                    // «Зима» выходит в эфир только в Ночь 2: доклад о ней не может быть «унаследован» из прошлых прогонов.
                    flagsState.SetFlag(StoryFlag.ZimaReported, false);
                    if (_currentSchedule.hasReservePassword) flagsState.UnlockReservePasswordTable();
                }
                else if (_currentSchedule.hasReservePassword)
                {
                    flagsState.UnlockReservePasswordTable();
                }
                flagsState.SaveNightCheckpoint(_currentSchedule.nightNumber);
            }

            if (roomAtmosphere != null)
            {
                if (_currentSchedule.nightNumber == 3)
                {
                    roomAtmosphere.ApplyNight3State();
                }
                else if (_currentSchedule.nightNumber == 2)
                {
                    roomAtmosphere.ApplyNight2State();
                }
                else
                {
                    roomAtmosphere.ApplyNightStage(_currentSchedule.initialRoomStage);
                }
            }

            if (headphonesAction != null)
            {
                headphonesAction.ResetActionState();
                headphonesAction.IsRemovalAllowed = _currentSchedule.allowHeadphonesRemovalEnding;
            }

            if (deskClock != null)
            {
                deskClock.SetClock(_currentSchedule.startHour, _currentSchedule.startMinute, _currentSchedule.gameMinutesPerRealSecond);
                deskClock.SetRunning(false);
            }

            if (spreadController != null)
            {
                spreadController.RefreshSpread2();
            }

            BuildCallQueuesForSchedule(_currentSchedule);
        }

        public void DebugJumpToNight1Call(int callIndex, bool startAtBerezaClimax = false)
        {
            DebugJumpToCall(0, callIndex, startAtBerezaClimax ? "bereza_climax" : null);
        }

        /// <summary>
        /// Универсальный отладочный переход на любой звонок любой ночи (nightIndex: 0 = Ночь 1, 1 = Ночь 2).
        /// </summary>
        public void DebugJumpToCall(int nightIndex, int callIndex, string overrideNodeId = null)
        {
            if (nightSchedules == null || nightIndex < 0 || nightIndex >= nightSchedules.Count || nightSchedules[nightIndex] == null)
            {
                Debug.LogWarning($"[NightSessionManager] Расписание ночи {nightIndex + 1} не назначено.", this);
                return;
            }

            NightScheduleAsset schedule = nightSchedules[nightIndex];
            if (schedule.calls == null || callIndex < 0 || callIndex >= schedule.calls.Count)
            {
                Debug.LogWarning($"[NightSessionManager] Звонок с индексом {callIndex} не найден в Ночи {schedule.nightNumber}.", this);
                return;
            }

            if (_transitionCoroutine != null)
            {
                StopCoroutine(_transitionCoroutine);
                _transitionCoroutine = null;
            }

            if (_midPauseExplosionCoroutine != null)
            {
                StopCoroutine(_midPauseExplosionCoroutine);
                _midPauseExplosionCoroutine = null;
            }

            _endingTriggered = false;
            activeNightIndex = nightIndex;
            _currentSchedule = schedule;

            intermissionUI?.HideImmediate();
            dialogueRunner?.StopCurrentCall(notifyFinished: false);
            lineRouter?.ClearAllRingingLines();
            lineRouter?.ForceReturnAllPlugsHome();

            _pendingIncomingCalls.Clear();
            _availableOutgoingCalls.Clear();
            _answeredCallQueue.Clear();

            if (roomAtmosphere != null)
            {
                if (schedule.nightNumber == 3) roomAtmosphere.ApplyNight3State();
                else if (schedule.nightNumber == 2) roomAtmosphere.ApplyNight2State();
                else roomAtmosphere.ApplyNightStage(schedule.initialRoomStage);
                roomAtmosphere.SetTotalSilence(false);
            }

            if (headphonesAction != null)
            {
                headphonesAction.ResetActionState();
                headphonesAction.IsRemovalAllowed = schedule.allowHeadphonesRemovalEnding;
            }

            if (schedule.nightNumber == 3)
            {
                flagsState?.SetCurrentNight(3);
                spreadController?.RefreshSpread2();
            }

            var lampFlicker = FindFirstObjectByType<KeroseneLampFlicker>();
            if (lampFlicker != null) lampFlicker.IntensityMultiplier = 1f;

            flagsState?.SetCurrentNight(schedule.nightNumber);
            deskClock?.SetClock(schedule.calls[callIndex].scheduledHour, schedule.calls[callIndex].scheduledMinute, schedule.gameMinutesPerRealSecond);
            deskClock?.SetRunning(true);

            // Помечаем предыдущие звонки ночи как пройденные (чтобы не блокировали requiredCompletedCallId).
            for (int i = 0; i < callIndex; i++)
            {
                if (schedule.calls[i] != null)
                {
                    flagsState?.MarkCallCompleted(schedule.calls[i].callId);
                }
            }

            for (int i = callIndex; i < schedule.calls.Count; i++)
            {
                CallScenarioAsset c = schedule.calls[i];
                if (c != null)
                {
                    _pendingIncomingCalls.Add(c);
                }
            }
            remainingScheduledCallsCount = _pendingIncomingCalls.Count;
            nightRunning = true;
            _sequenceCooldownTimer = 0f;

            if (!string.IsNullOrWhiteSpace(overrideNodeId) || schedule.calls[callIndex].autoStartWithoutRinging)
            {
                CallScenarioAsset targetCall = _pendingIncomingCalls[0];
                _pendingIncomingCalls.RemoveAt(0);
                remainingScheduledCallsCount = _pendingIncomingCalls.Count;
                dialogueRunner?.StartCall(targetCall, startFromNodeId: overrideNodeId);
                return;
            }

            TryDispatchScheduledCalls();
        }

        private void HandleAddressEarlyEnding(AudioClip zimaVoiceClip)
        {
            if (_endingTriggered) return;
            _endingTriggered = true;
            nightRunning = false;
            deskClock?.SetRunning(false);
            lineRouter?.ClearAllRingingLines();

            OnEndingTriggered?.Invoke(EndingType.Address);

            if (intermissionUI != null)
            {
                intermissionUI.ShowAddressEarlyEnding(zimaVoiceClip, ReplayNight2);
            }
        }

        public void ReplayNight2()
        {
            if (flagsState != null)
            {
                if (!flagsState.LoadNightCheckpoint(2))
                {
                    flagsState.SetFlag(StoryFlag.AddressNotRevealed, true);
                    flagsState.SetFlag(StoryFlag.SorokaAlive, true);
                    flagsState.SetFlag(StoryFlag.TopolSaved, false);
                    flagsState.SetFlag(StoryFlag.TanksDestroyed, false);
                    flagsState.SetFlag(StoryFlag.RomashkaWarned, false);
                    flagsState.SetFlag(StoryFlag.ZimaReported, false);
                    flagsState.SetFlag(StoryFlag.ReportedSkvoretsToHQ, false);
                    flagsState.SetFlag(StoryFlag.HasShiloTankReport, false);
                    flagsState.SetFlag(StoryFlag.KobraTriedIn210, false);
                }
            }

            roomAtmosphere?.SetTotalSilence(false);
            intermissionUI?.HideImmediate();
            lineRouter?.ForceReturnAllPlugsHome();

            if (nightSchedules.Count > 1 && nightSchedules[1] != null)
            {
                StartNight(1);
            }
        }

        /// <summary>
        /// Завершает игру одной из концовок ГДД: проигрывает полный эпилог и открывает лист итогов.
        /// </summary>
        public void TriggerEnding(EndingType ending)
        {
            if (_endingTriggered || ending == EndingType.None)
            {
                return;
            }

            _endingTriggered = true;
            nightRunning = false;
            deskClock?.SetRunning(false);
            dialogueRunner?.StopCurrentCall(notifyFinished: false);
            lineRouter?.ClearAllRingingLines();
            if (headphonesAction != null) headphonesAction.IsRemovalAllowed = false;

            OnEndingTriggered?.Invoke(ending);

            if (intermissionUI != null)
            {
                if (ending == EndingType.Address)
                {
                    intermissionUI.ShowAddressEarlyEnding(null, ReplayNight2);
                }
                else
                {
                    SubtitleDialogueUI sub = FindFirstObjectByType<SubtitleDialogueUI>(FindObjectsInactive.Include);
                    intermissionUI.PlayMainEndingEpilogueAndSummary(
                        ending,
                        flagsState,
                        sub,
                        roomAtmosphere,
                        lineRouter,
                        deskClock,
                        ReplayNight3,
                        RestartFromCurrentNightOrBeginning);
                }
            }
        }

        /// <summary>
        /// Отладочный мгновенный запуск любой из 5 основных концовок с текущими StoryFlags в Inspector.
        /// </summary>
        public void DebugTriggerEnding(EndingType ending)
        {
            _endingTriggered = false;
            intermissionUI?.HideImmediate();
            TriggerEnding(ending);
        }

        public void ReplayNight3()
        {
            if (flagsState != null)
            {
                if (!flagsState.LoadNightCheckpoint(3))
                {
                    flagsState.ResetNight3TransientFlags();
                }
            }

            roomAtmosphere?.StopNight3ContinuousEffects();
            roomAtmosphere?.SetTotalSilence(false);
            intermissionUI?.HideImmediate();
            lineRouter?.ForceReturnAllPlugsHome();

            if (nightSchedules.Count > 2 && nightSchedules[2] != null)
            {
                StartNight(2);
            }
        }

        private IEnumerator BeginNightAfterOpeningCardRoutine(NightScheduleAsset schedule)
        {
            bool finished = false;
            Action onBeforeFade = schedule.nightNumber == 1
                ? () => roomAtmosphere?.PlayMatchStrikeAndIgniteLamp()
                : null;

            intermissionUI.ShowTypewriterCard(
                schedule.openingTypewriterText,
                schedule.openingCardDuration,
                () => finished = true,
                onBeforeFadeOut: onBeforeFade);

            while (!finished)
            {
                yield return null;
            }

            _transitionCoroutine = null;
            ActivateNightGameplay();
        }

        private void ActivateNightGameplay()
        {
            nightRunning = true;
            _sequenceCooldownTimer = (_currentSchedule != null && _currentSchedule.nightNumber == 1) ? 1.5f : 0.5f;
            deskClock?.SetRunning(true);
            OnNightStarted?.Invoke(_currentSchedule);
        }

        private void BuildCallQueuesForSchedule(NightScheduleAsset schedule)
        {
            if (schedule.calls == null)
            {
                return;
            }

            for (int i = 0; i < schedule.calls.Count; i++)
            {
                CallScenarioAsset call = schedule.calls[i];
                if (call == null)
                {
                    continue;
                }

                if (call.isPlayerInitiatedOutgoing)
                {
                    _availableOutgoingCalls.Add(call);
                }
                else
                {
                    _pendingIncomingCalls.Add(call);
                }
            }

            remainingScheduledCallsCount = _pendingIncomingCalls.Count;
        }

        private void TryDispatchScheduledCalls()
        {
            if (_pendingIncomingCalls.Count == 0 || lineRouter == null)
            {
                return;
            }

            int activeLines = lineRouter.RingingCount + (dialogueRunner != null && dialogueRunner.IsRunning ? 1 : 0);
            if (activeLines >= _currentSchedule.maxSimultaneousIncomingLines)
            {
                return;
            }

            for (int i = 0; i < _pendingIncomingCalls.Count; i++)
            {
                CallScenarioAsset candidate = _pendingIncomingCalls[i];
                if (!AreCallPrerequisitesMet(candidate))
                {
                    continue;
                }

                bool canOverlap = candidate.allowOverlapWithActiveCall && activeLines < _currentSchedule.maxSimultaneousIncomingLines;
                bool readyByTime = candidate.startImmediatelyInSequence
                    ? (_sequenceCooldownTimer <= 0f && (activeLines == 0 || canOverlap))
                    : IsClockAtOrPast(candidate.scheduledHour, candidate.scheduledMinute);

                if (!readyByTime)
                {
                    continue;
                }

                // Скриптовое событие без мигающей лампы (например, обстрел Крутояра 2.12).
                if (candidate.autoStartWithoutRinging)
                {
                    if (activeLines > 0) continue;
                    _pendingIncomingCalls.RemoveAt(i);
                    remainingScheduledCallsCount = _pendingIncomingCalls.Count;
                    dialogueRunner?.StartCall(candidate);
                    return;
                }

                if (lineRouter.IsPortRinging(candidate.subscriberPort))
                {
                    continue;
                }

                // Не запускаем перекрывающий звонок на порт, в который уже воткнут шнур (чтобы не авто-ответить и не увести в очередь).
                if (activeLines > 0 && lineRouter.IsPortConnected(candidate.subscriberPort))
                {
                    continue;
                }

                float patience = candidate.patienceOverrideSeconds < 0f
                    ? 0f
                    : (candidate.patienceOverrideSeconds > 0f ? candidate.patienceOverrideSeconds : _currentSchedule.defaultPatienceSeconds);

                _pendingIncomingCalls.RemoveAt(i);
                remainingScheduledCallsCount = _pendingIncomingCalls.Count;
                lineRouter.BeginIncomingRing(candidate, patience);
                return;
            }
        }

        private bool AreCallPrerequisitesMet(CallScenarioAsset call)
        {
            if (flagsState == null)
            {
                return true;
            }

            if (!flagsState.CheckCondition(call.requiredFlag, call.forbiddenFlag, null))
            {
                return false;
            }

            if (!string.IsNullOrWhiteSpace(call.requiredCompletedCallId) &&
                !flagsState.IsCallCompleted(call.requiredCompletedCallId))
            {
                return false;
            }

            return true;
        }

        private bool IsClockAtOrPast(int hour, int minute)
        {
            if (deskClock == null)
            {
                return true;
            }

            float startMin = NormalizeNightMinutes(_currentSchedule.startHour, _currentSchedule.startMinute);
            float targetMin = NormalizeNightMinutes(hour, minute);
            if (targetMin < startMin)
            {
                targetMin += 1440f;
            }

            float currentMin = NormalizeNightMinutes(deskClock.CurrentHour, deskClock.CurrentMinute);
            if (currentMin < startMin)
            {
                currentMin += 1440f;
            }

            return currentMin >= targetMin;
        }

        private static float NormalizeNightMinutes(int hour, int minute)
        {
            return Mathf.Repeat(hour * 60f + minute, 1440f);
        }

        private void HandleIncomingCallAnswered(CallScenarioAsset call, SubscriberId port)
        {
            if (call == null || call.subscriberPort != port)
            {
                return;
            }

            if (lineRouter != null && !lineRouter.IsPortConnected(port))
            {
                return;
            }

            if (dialogueRunner != null && !dialogueRunner.IsRunning)
            {
                dialogueRunner.StartCall(call);
            }
            else
            {
                _answeredCallQueue.Enqueue(call);
            }
        }

        private void HandleIncomingCallTimedOut(CallScenarioAsset call, SubscriberId port)
        {
            if (call == null)
            {
                return;
            }

            // Без софтлоков: сюжетно критичный звонок замолкает на 3 секунды и снова настойчиво мигает!
            if (call.isStoryCritical)
            {
                StartCoroutine(ReRingCriticalCallAfterDelayRoutine(call, 3.0f));
                return;
            }

            if (flagsState != null && call.flagOnHangUp != StoryFlag.None)
            {
                flagsState.SetFlag(call.flagOnHangUp, call.flagOnHangUpValue);
            }

            flagsState?.MarkCallCompleted(call.callId);
            _sequenceCooldownTimer = 1.0f;
        }

        private IEnumerator ReRingCriticalCallAfterDelayRoutine(CallScenarioAsset call, float delaySeconds)
        {
            yield return new WaitForSeconds(delaySeconds);
            if (!nightRunning || _endingTriggered || call == null || lineRouter == null)
            {
                yield break;
            }

            float patience = call.patienceOverrideSeconds < 0f
                ? 0f
                : (call.patienceOverrideSeconds > 0f ? call.patienceOverrideSeconds : (_currentSchedule != null ? _currentSchedule.defaultPatienceSeconds : 30f));

            lineRouter.BeginIncomingRing(call, patience);
        }

        private void HandleNonRingingPortConnected(SubscriberId port)
        {
            if (!nightRunning || _endingTriggered)
            {
                return;
            }

            // Если диалог уже идёт (например, ждёт подключения 2-го шнура) — не перебиваем его исходящим звонком.
            if (dialogueRunner != null && dialogueRunner.IsRunning)
            {
                return;
            }

            // Ищем доступный исходящий сценарий для этого абонента (например, игрок сам звонит Грому, Ромашке или Кобре).
            for (int i = 0; i < _availableOutgoingCalls.Count; i++)
            {
                CallScenarioAsset outgoing = _availableOutgoingCalls[i];
                if (outgoing.subscriberPort == port && AreCallPrerequisitesMet(outgoing))
                {
                    _availableOutgoingCalls.RemoveAt(i);
                    dialogueRunner?.StartCall(outgoing);
                    return;
                }
            }
        }

        private void HandleCallFinished(CallScenarioAsset call, bool hungUpEarly)
        {
            float pause = call != null
                ? (call.postCallPauseSeconds > 0.01f ? call.postCallPauseSeconds : Mathf.Max(0.5f, call.delayBeforeRingingSeconds))
                : 1.0f;
            _sequenceCooldownTimer = pause;

            if (call != null && call.distantExplosionMidPostCallPause && roomAtmosphere != null)
            {
                if (_midPauseExplosionCoroutine != null)
                {
                    StopCoroutine(_midPauseExplosionCoroutine);
                }
                _midPauseExplosionCoroutine = StartCoroutine(PlayMidPauseDistantBoomRoutine(pause * 0.5f));
            }

            TryStartNextQueuedDialogue();
        }

        private IEnumerator PlayMidPauseDistantBoomRoutine(float delaySeconds)
        {
            yield return new WaitForSeconds(Mathf.Max(0.4f, delaySeconds));
            roomAtmosphere?.TriggerSubtleDistantBoom(dustCount: 6f);
            _midPauseExplosionCoroutine = null;
        }

        private void TryStartNextQueuedDialogue()
        {
            if (dialogueRunner == null || dialogueRunner.IsRunning || _answeredCallQueue.Count == 0)
            {
                return;
            }

            while (_answeredCallQueue.Count > 0)
            {
                CallScenarioAsset next = _answeredCallQueue.Dequeue();
                if (next == null)
                {
                    continue;
                }

                // Жёсткая проверка физического подключения линии: если штекер уже выдернут,
                // возвращаем звонок в мигание на его собственный порт, а не запускаем без шнура!
                if (!next.autoStartWithoutRinging && lineRouter != null && !lineRouter.IsPortConnected(next.subscriberPort))
                {
                    float patience = next.patienceOverrideSeconds < 0f
                        ? 0f
                        : (next.patienceOverrideSeconds > 0f
                            ? next.patienceOverrideSeconds
                            : (_currentSchedule != null ? _currentSchedule.defaultPatienceSeconds : 30f));
                    lineRouter.BeginIncomingRing(next, patience);
                    continue;
                }

                dialogueRunner.StartCall(next);
                return;
            }
        }

        /// <summary>
        /// Убирает из очереди взаимоисключающие ветки (например, 2.11a «Тополь спасён» / «Тополь потерян»),
        /// чьё флаговое условие уже не выполнится: иначе невыбранная ветка вечно висит в очереди
        /// и ночь никогда не считается завершённой (переход в следующую ночь не запускается).
        /// </summary>
        private void PruneUnreachableBranchCalls()
        {
            if (flagsState == null || _pendingIncomingCalls.Count == 0 || _currentSchedule == null)
            {
                return;
            }

            for (int i = _pendingIncomingCalls.Count - 1; i >= 0; i--)
            {
                CallScenarioAsset call = _pendingIncomingCalls[i];
                if (call == null)
                {
                    _pendingIncomingCalls.RemoveAt(i);
                    continue;
                }

                bool flagsFail = !flagsState.CheckCondition(call.requiredFlag, call.forbiddenFlag, null);
                bool hasFlagGate = call.requiredFlag != StoryFlag.None || call.forbiddenFlag != StoryFlag.None;
                if (flagsFail && hasFlagGate && IsClockAtOrPast(call.scheduledHour, call.scheduledMinute))
                {
                    _pendingIncomingCalls.RemoveAt(i);
                    flagsState.MarkCallCompleted(call.callId);
                }
            }

            remainingScheduledCallsCount = _pendingIncomingCalls.Count;
        }

        private void CheckNightCompletion()
        {
            PruneUnreachableBranchCalls();

            if (_pendingIncomingCalls.Count > 0 ||
                _answeredCallQueue.Count > 0 ||
                (lineRouter != null && lineRouter.RingingCount > 0) ||
                (dialogueRunner != null && dialogueRunner.IsRunning))
            {
                return;
            }

            nightRunning = false;
            deskClock?.SetRunning(false);
            OnNightCompleted?.Invoke(_currentSchedule);

            _transitionCoroutine = StartCoroutine(FinishNightAndAdvanceRoutine(_currentSchedule));
        }

        private IEnumerator FinishNightAndAdvanceRoutine(NightScheduleAsset finishedSchedule)
        {
            int nextIndex = activeNightIndex + 1;
            bool hasNextNight = nextIndex < nightSchedules.Count && nightSchedules[nextIndex] != null;
            NightScheduleAsset nextSchedule = hasNextNight ? nightSchedules[nextIndex] : null;

            BuildUnifiedNightTransitionTexts(finishedSchedule, nextSchedule, out string mainText, out string subtitleText);

            bool preparedNextInDarkness = false;
            Action prepareNextNightCallback = () =>
            {
                NotifyNightCompletedEvents(finishedSchedule);
                if (hasNextNight)
                {
                    PrepareNightState(nextIndex);
                    roomAtmosphere?.SetTotalSilence(false);
                    preparedNextInDarkness = true;
                }
            };

            if (intermissionUI != null && (!string.IsNullOrWhiteSpace(mainText) || !string.IsNullOrWhiteSpace(subtitleText)))
            {
                bool done = false;
                float subDelay = finishedSchedule != null ? finishedSchedule.closingSubtitleDelay : 2.0f;
                float holdDur = finishedSchedule != null ? finishedSchedule.closingCardDuration : 4.5f;

                intermissionUI.ShowNightClosingCard(
                    mainText,
                    subtitleText,
                    subDelay,
                    holdDur,
                    fadeOutAtEnd: hasNextNight,
                    onFinished: () => done = true,
                    onMidBlackScreen: prepareNextNightCallback);

                while (!done)
                {
                    yield return null;
                }
            }
            else
            {
                prepareNextNightCallback();
            }

            _transitionCoroutine = null;

            if (hasNextNight)
            {
                if (!preparedNextInDarkness)
                {
                    PrepareNightState(nextIndex);
                    roomAtmosphere?.SetTotalSilence(false);
                }

                // Сцена уже перестроена в темноте и проявилась — запускаем геймплей новой ночи сразу, без второго затемнения!
                ActivateNightGameplay();
            }
        }

        private void NotifyNightCompletedEvents(NightScheduleAsset finishedSchedule)
        {
            if (finishedSchedule == null)
            {
                return;
            }

            if (finishedSchedule.nightNumber == 1)
            {
                OnNight1Completed?.Invoke();
                onNight1CompletedEvent?.Invoke();
            }
            else if (finishedSchedule.nightNumber == 2)
            {
                flagsState?.SaveNightCheckpoint(3);
                OnNight2Completed?.Invoke();
                onNight2CompletedEvent?.Invoke();
            }
        }

        /// <summary>
        /// Собирает единую карточку перехода между ночами без дублирования заголовков:
        /// итог завершившейся смены (если он не повторяет заголовок новой ночи) + вводная новой ночи (название, время, пароль).
        /// </summary>
        private static void BuildUnifiedNightTransitionTexts(
            NightScheduleAsset finished,
            NightScheduleAsset next,
            out string mainText,
            out string subtitleText)
        {
            string closingMain = finished != null ? (finished.closingTypewriterText ?? string.Empty).Trim() : string.Empty;
            string closingSub = finished != null ? (finished.closingSubtitleText ?? string.Empty).Trim() : string.Empty;
            string nextOpening = next != null ? (next.openingTypewriterText ?? string.Empty).Trim() : string.Empty;
            string nextTitle = next != null ? (next.nightTitle ?? string.Empty).Trim() : string.Empty;

            if (next == null)
            {
                mainText = closingMain;
                subtitleText = closingSub;
                return;
            }

            // Предпочитаем полную вводную следующей ночи (содержит название, время и пароль) вместо короткого подзаголовка.
            string unifiedNextHeader = !string.IsNullOrWhiteSpace(nextOpening) ? nextOpening : closingSub;

            bool closingDuplicatesNextTitle =
                !string.IsNullOrWhiteSpace(closingMain) &&
                ((!string.IsNullOrWhiteSpace(unifiedNextHeader) &&
                  unifiedNextHeader.StartsWith(closingMain, StringComparison.OrdinalIgnoreCase)) ||
                 (!string.IsNullOrWhiteSpace(nextTitle) &&
                  string.Equals(closingMain, nextTitle, StringComparison.OrdinalIgnoreCase)));

            if (string.IsNullOrWhiteSpace(closingMain) || closingDuplicatesNextTitle)
            {
                mainText = !string.IsNullOrWhiteSpace(unifiedNextHeader) ? unifiedNextHeader : closingMain;
                subtitleText = string.Empty;
            }
            else
            {
                mainText = closingMain;
                subtitleText = unifiedNextHeader;
            }
        }

        private void HandleHeadphonesRemoved()
        {
            if (_currentSchedule != null && _currentSchedule.allowHeadphonesRemovalEnding)
            {
                TriggerEnding(EndingType.Silence);
            }
        }

        private void RestartFromCurrentNightOrBeginning()
        {
            ResetAllRunState();
            if (nightSchedules.Count > 0)
            {
                StartNight(0);
            }
        }
    }
}
