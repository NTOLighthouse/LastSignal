using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastSignal.Audio
{
    /// <summary>
    /// Режим громкости сквозной фоновой музыки.
    /// </summary>
    public enum MusicVolumeState
    {
        Auto = 0,
        MainMenu = 1,
        Prologue = 2,
        PrologueVoiced = 3,
        PrologueSilent = 4,
        Gameplay = 5,
        IntermissionOrEnding = 6,
        Muted = 7
    }

    /// <summary>
    /// Сквозной контроллер фоновой музыки на все сцены (MainMenu -> Пролог -> SampleScene -> Концовки).
    /// Инициализируется автоматически через RuntimeInitializeOnLoadMethod и живёт через DontDestroyOnLoad.
    /// </summary>
    public sealed class GameMusicController : MonoBehaviour
    {
        [Header("Трек (если пусто — загрузится из Resources/Audio/AUDIO002)")]
        [SerializeField] private AudioClip mainThemeClip;

        [Header("Громкость по фазам игры")]
        [Tooltip("Громкость в Главном меню (MainMenu).")]
        [SerializeField, Range(0f, 1f)] private float menuVolume = 0.28f;

        [Tooltip("Громкость во время пролога, если у письма есть озвучка.")]
        [SerializeField, Range(0f, 1f)] private float prologueVolume = 0.11f;

        [Tooltip("Громкость во время пролога, если озвучки нет.")]
        [SerializeField, Range(0f, 1f)] private float prologueSilentVolume = 0.26f;

        [Tooltip("Мягкий фон во время геймплея Ночей 1–3 (не перебивает эфир и звонки).")]
        [SerializeField, Range(0f, 1f)] private float gameplayVolume = 0.07f;

        [Tooltip("Громкость на экранах переходов между ночами и в концовках.")]
        [SerializeField, Range(0f, 1f)] private float endingVolume = 0.30f;

        [Header("Плавность переходов")]
        [Tooltip("Множитель приглушения при вызове SetDucking(true).")]
        [SerializeField, Range(0.1f, 1f)] private float duckingMultiplier = 0.45f;

        [Tooltip("Скорость плавного изменения громкости (единиц в секунду).")]
        [SerializeField, Min(0.02f)] private float volumeFadeSpeed = 0.18f;

        [Tooltip("Длительность плавного fade-in при первом запуске игры (секунды).")]
        [SerializeField, Min(0.1f)] private float startupFadeInDuration = 1.5f;

        // Пути поиска аудиотрека в Resources (по порядку приоритета)
        private static readonly string[] MusicResourcePaths =
        {
            "Audio/AUDIO002",
            "AUDIO002",
            "Audio/MainTheme"
        };

        private static GameMusicController _instance;

        private AudioSource _audioSource;
        private MusicVolumeState _manualState = MusicVolumeState.Auto;
        private bool _isDucked;
        private float _currentBaseVolume;
        private float _startupFadeElapsed;
        private bool _isMenuScene;
        private float _overrideFadeSpeed = -1f;

        // Кэш ссылок на контроллеры текущей сцены (обновляется при смене сцены)
        private Component _prologueOverlay;
        private Component _intermissionUI;
        private float _pollTimer;
        private bool _cachedPrologueActive;
        private bool _cachedPrologueHasVoice;
        private bool _cachedEndingActive;

        // Кэш FieldInfo для безопасного чтения состояния без жёсткой связности
        private static bool _reflectionInitialized;
        private static Type _prologueType;
        private static FieldInfo _prologueIsRunningField;
        private static FieldInfo _prologueVoiceSourceField;
        private static FieldInfo _prologueVoiceClipField;

        private static Type _intermissionType;
        private static FieldInfo _intermissionOverlayRootField;
        private static FieldInfo _intermissionCanvasGroupField;
        private static FieldInfo _intermissionSummaryGroupField;
        private static FieldInfo _intermissionJournalSheetField;
        private static FieldInfo _intermissionActiveCoroutineField;

        /// <summary>Текущий активный экземпляр контроллера музыки.</summary>
        public static GameMusicController Instance => _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
            _reflectionInitialized = false;
            _prologueType = null;
            _prologueIsRunningField = null;
            _prologueVoiceSourceField = null;
            _prologueVoiceClipField = null;
            _intermissionType = null;
            _intermissionOverlayRootField = null;
            _intermissionCanvasGroupField = null;
            _intermissionSummaryGroupField = null;
            _intermissionJournalSheetField = null;
            _intermissionActiveCoroutineField = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null)
            {
                return;
            }

            GameObject go = new GameObject("GameMusicController");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<GameMusicController>();
        }

        /// <summary>
        /// Принудительно задаёт фазу громкости музыки. Передайте MusicVolumeState.Auto, чтобы вернуть авто-режим.
        /// </summary>
        public static void SetState(MusicVolumeState state)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._manualState = state;
            _instance._overrideFadeSpeed = -1f;
        }

        /// <summary>
        /// Псевдоним для SetState(MusicVolumeState).
        /// </summary>
        public static void SetVolumeState(MusicVolumeState state)
        {
            SetState(state);
        }

        /// <summary>
        /// Включает или выключает плавное дополнительное приглушение музыки (например, во время важных реплик).
        /// </summary>
        public static void SetDucking(bool ducked)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._isDucked = ducked;
        }

        /// <summary>
        /// Плавно уводит громкость музыки в 0 за указанную длительность и переводит контроллер в режим Muted.
        /// </summary>
        public static void FadeOutAndMute(float durationSeconds)
        {
            if (_instance == null)
            {
                return;
            }

            _instance._manualState = MusicVolumeState.Muted;
            float dur = Mathf.Max(0.05f, durationSeconds);
            float current = _instance._audioSource != null
                ? Mathf.Max(_instance._currentBaseVolume, _instance._audioSource.volume)
                : _instance._currentBaseVolume;
            _instance._overrideFadeSpeed = Mathf.Max(_instance.volumeFadeSpeed, (current + 0.02f) / dur);
        }

        /// <summary>
        /// Разрешает или запрещает музыке продолжать звучать/затухать при активном AudioListener.pause (пауза / выход).
        /// </summary>
        public static void SetIgnoreListenerPause(bool ignore)
        {
            if (_instance != null && _instance._audioSource != null)
            {
                _instance._audioSource.ignoreListenerPause = ignore;
            }
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }

            _instance = this;
            DontDestroyOnLoad(gameObject);

            InitReflectionCache();

            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
            }

            _audioSource.loop = true;
            _audioSource.playOnAwake = false;
            _audioSource.spatialBlend = 0f;
            _audioSource.volume = 0f;

            AudioClip clip = mainThemeClip != null ? mainThemeClip : LoadMusicClip();
            if (clip != null)
            {
                _audioSource.clip = clip;
                _audioSource.Play();
            }
            else
            {
                Debug.LogWarning("[GameMusicController] Музыкальный трек не найден в Resources (Audio/AUDIO002, AUDIO002, Audio/MainTheme).");
            }

            HandleSceneContext(SceneManager.GetActiveScene());
            _currentBaseVolume = ComputeTargetVolume();
            _startupFadeElapsed = 0f;
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode == LoadSceneMode.Single)
            {
                _manualState = MusicVolumeState.Auto;
                _isDucked = false;
                _overrideFadeSpeed = -1f;
                if (_audioSource != null)
                {
                    _audioSource.ignoreListenerPause = false;
                }
            }

            HandleSceneContext(scene);
        }

        private void Update()
        {
            if (_audioSource == null || _audioSource.clip == null)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;

            // Периодически проверяем состояние Пролога и экранов концовок/переходов (~5 раз в секунду)
            _pollTimer -= dt;
            if (_pollTimer <= 0f)
            {
                _pollTimer = 0.2f;
                RefreshOverlayStates();
            }

            float targetVolume = ComputeTargetVolume();
            if (_isDucked)
            {
                targetVolume *= duckingMultiplier;
            }

            float activeFadeSpeed = _overrideFadeSpeed > 0f ? _overrideFadeSpeed : volumeFadeSpeed;
            _currentBaseVolume = Mathf.MoveTowards(_currentBaseVolume, targetVolume, activeFadeSpeed * dt);
            if (_overrideFadeSpeed > 0f && Mathf.Abs(_currentBaseVolume - targetVolume) <= 0.0005f)
            {
                _overrideFadeSpeed = -1f;
            }

            float startupFactor = 1f;
            if (_startupFadeElapsed < startupFadeInDuration)
            {
                _startupFadeElapsed += dt;
                float t = Mathf.Clamp01(_startupFadeElapsed / Mathf.Max(0.05f, startupFadeInDuration));
                startupFactor = t * t * (3f - 2f * t);
            }

            _audioSource.volume = Mathf.Clamp01(_currentBaseVolume * startupFactor);
        }

        private void HandleSceneContext(Scene scene)
        {
            string sceneName = scene.IsValid() ? scene.name : string.Empty;
            _isMenuScene = sceneName.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0;

            _prologueOverlay = null;
            _intermissionUI = null;
            _cachedPrologueActive = false;
            _cachedPrologueHasVoice = false;
            _cachedEndingActive = false;
            _pollTimer = 0f;

            ResolveSceneControllers();
            RefreshOverlayStates();
        }

        private void ResolveSceneControllers()
        {
            if (_isMenuScene && _prologueType != null && _prologueOverlay == null)
            {
                UnityEngine.Object found = FindFirstObjectByType(_prologueType, FindObjectsInactive.Include);
                _prologueOverlay = found as Component;
            }

            if (!_isMenuScene && _intermissionType != null && _intermissionUI == null)
            {
                UnityEngine.Object found = FindFirstObjectByType(_intermissionType, FindObjectsInactive.Include);
                _intermissionUI = found as Component;
            }
        }

        private void RefreshOverlayStates()
        {
            _cachedPrologueActive = false;
            _cachedPrologueHasVoice = false;
            _cachedEndingActive = false;

            if (_isMenuScene)
            {
                // PrologueLoadingOverlay может добавляться динамически в момент клика по наушникам
                if (_prologueOverlay == null && _prologueType != null)
                {
                    UnityEngine.Object found = FindFirstObjectByType(_prologueType, FindObjectsInactive.Include);
                    _prologueOverlay = found as Component;
                }

                if (_prologueOverlay != null && _prologueIsRunningField != null)
                {
                    bool isRunning = (bool)_prologueIsRunningField.GetValue(_prologueOverlay);
                    _cachedPrologueActive = isRunning;

                    if (isRunning)
                    {
                        bool hasVoice = false;
                        if (_prologueVoiceSourceField != null)
                        {
                            AudioSource voiceSrc = _prologueVoiceSourceField.GetValue(_prologueOverlay) as AudioSource;
                            if (voiceSrc != null && voiceSrc.clip != null)
                            {
                                hasVoice = true;
                            }
                        }

                        if (!hasVoice && _prologueVoiceClipField != null)
                        {
                            AudioClip clip = _prologueVoiceClipField.GetValue(_prologueOverlay) as AudioClip;
                            if (clip != null)
                            {
                                hasVoice = true;
                            }
                        }

                        _cachedPrologueHasVoice = hasVoice;
                    }
                }
            }
            else
            {
                if (_intermissionUI == null && _intermissionType != null)
                {
                    UnityEngine.Object found = FindFirstObjectByType(_intermissionType, FindObjectsInactive.Include);
                    _intermissionUI = found as Component;
                }

                if (_intermissionUI != null)
                {
                    bool visible = false;

                    if (_intermissionOverlayRootField != null)
                    {
                        GameObject overlayRoot = _intermissionOverlayRootField.GetValue(_intermissionUI) as GameObject;
                        if (overlayRoot != null && overlayRoot.activeInHierarchy)
                        {
                            if (_intermissionCanvasGroupField != null)
                            {
                                CanvasGroup cg = _intermissionCanvasGroupField.GetValue(_intermissionUI) as CanvasGroup;
                                visible = cg == null || cg.alpha > 0.05f;
                            }
                            else
                            {
                                visible = true;
                            }
                        }
                    }

                    if (!visible && _intermissionSummaryGroupField != null)
                    {
                        GameObject summary = _intermissionSummaryGroupField.GetValue(_intermissionUI) as GameObject;
                        if (summary != null && summary.activeInHierarchy)
                        {
                            visible = true;
                        }
                    }

                    if (!visible && _intermissionJournalSheetField != null)
                    {
                        GameObject sheet = _intermissionJournalSheetField.GetValue(_intermissionUI) as GameObject;
                        if (sheet != null && sheet.activeInHierarchy)
                        {
                            visible = true;
                        }
                    }

                    if (!visible && _intermissionActiveCoroutineField != null)
                    {
                        object activeRoutine = _intermissionActiveCoroutineField.GetValue(_intermissionUI);
                        if (activeRoutine != null)
                        {
                            visible = true;
                        }
                    }

                    _cachedEndingActive = visible;
                }
            }
        }

        private float ComputeTargetVolume()
        {
            if (_manualState != MusicVolumeState.Auto)
            {
                switch (_manualState)
                {
                    case MusicVolumeState.MainMenu: return menuVolume;
                    case MusicVolumeState.Prologue: return _cachedPrologueHasVoice ? prologueVolume : prologueSilentVolume;
                    case MusicVolumeState.PrologueVoiced: return prologueVolume;
                    case MusicVolumeState.PrologueSilent: return prologueSilentVolume;
                    case MusicVolumeState.Gameplay: return gameplayVolume;
                    case MusicVolumeState.IntermissionOrEnding: return endingVolume;
                    case MusicVolumeState.Muted: return 0f;
                }
            }

            if (_isMenuScene)
            {
                if (_cachedPrologueActive)
                {
                    return _cachedPrologueHasVoice ? prologueVolume : prologueSilentVolume;
                }

                return menuVolume;
            }

            return _cachedEndingActive ? endingVolume : gameplayVolume;
        }

        private static AudioClip LoadMusicClip()
        {
            for (int i = 0; i < MusicResourcePaths.Length; i++)
            {
                AudioClip clip = Resources.Load<AudioClip>(MusicResourcePaths[i]);
                if (clip != null)
                {
                    return clip;
                }
            }

            return null;
        }

        private static void InitReflectionCache()
        {
            if (_reflectionInitialized)
            {
                return;
            }

            _reflectionInitialized = true;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

            _prologueType = FindTypeByName("LastSignal.SwitchboardSystem.PrologueLoadingOverlay");
            if (_prologueType != null)
            {
                _prologueIsRunningField = _prologueType.GetField("_isRunning", flags);
                _prologueVoiceSourceField = _prologueType.GetField("_voiceSource", flags);
                _prologueVoiceClipField = _prologueType.GetField("prologueVoiceClip", flags);
            }

            _intermissionType = FindTypeByName("LastSignal.StoryCore.IntermissionAndEndingUI");
            if (_intermissionType != null)
            {
                _intermissionOverlayRootField = _intermissionType.GetField("overlayRoot", flags);
                _intermissionCanvasGroupField = _intermissionType.GetField("overlayCanvasGroup", flags);
                _intermissionSummaryGroupField = _intermissionType.GetField("summaryGroup", flags);
                _intermissionJournalSheetField = _intermissionType.GetField("_journalSheetRoot", flags);
                _intermissionActiveCoroutineField = _intermissionType.GetField("_activeCoroutine", flags);
            }
        }

        private static Type FindTypeByName(string fullTypeName)
        {
            Type direct = Type.GetType(fullTypeName);
            if (direct != null)
            {
                return direct;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Type t = assemblies[i].GetType(fullTypeName, false);
                if (t != null)
                {
                    return t;
                }
            }

            return null;
        }
    }
}
