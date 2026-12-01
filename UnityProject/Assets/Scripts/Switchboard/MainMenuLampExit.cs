using System;
using System.Collections;
using System.Collections.Generic;
using LastSignal.Audio;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LastSignal.SwitchboardSystem
{
    /// <summary>
    /// Диегетический выход из игры в сцене Главного меню: керосиновая лампа слева на столе.
    /// - Показывает спокойную парящую плашку в том же стиле, что и MainMenuHeadphonesStart
    ///   (в покое приглушённее, чтобы главным акцентом оставался старт игры; при наведении ярко проявляется).
    /// - При наведении мягко подсвечивает контур и тёплый блик лампы.
    /// - По ЛКМ на лампе (или по Esc в главном меню) блокирует повторные клики, скрывает обе плашки,
    ///   плавно «задувает» пламя и свет лампы с коротким мерцанием, уводит музыку в 0, накрывает экран
    ///   чёрным фейдом за ~0.85с и выходит из игры.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public sealed class MainMenuLampExit : MonoBehaviour
    {
        [Header("Плашка-подсказка (стиль MainMenuHeadphonesStart)")]
        [SerializeField] private string labelTitleText = "ВЫЙТИ ИЗ ИГРЫ";
        [SerializeField] private string labelSubtext = "ПОГАСИТЬ ЛАМПУ · ЛКМ";
        [SerializeField, Range(0.02f, 0.25f)] private float labelHeightOffset = 0.055f;

        [Header("Анимация задувания и выхода")]
        [SerializeField, Min(0.25f)] private float exitDuration = 0.85f;
        [SerializeField] private bool allowEscapeKey = true;

        [Header("Мягкая подсветка при наведении")]
        [SerializeField, Range(0f, 1.5f)] private float hoverRimLightIntensity = 0.55f;
        [SerializeField, Min(0.15f)] private float hoverRimLightRange = 0.55f;

        [Header("Ссылки (заполняются автоматически)")]
        [SerializeField] private KeroseneLampFlicker keroseneLampFlicker;
        [SerializeField] private Light lampLight;
        [SerializeField] private MainMenuHeadphonesStart headphonesStart;
        [SerializeField] private PrologueLoadingOverlay prologueOverlay;
        [SerializeField] private Camera interactionCamera;
        [SerializeField] private SmoothMouseLookCamera cameraLook;
        [SerializeField] private SwitchboardInteractor switchboardInteractor;
        [SerializeField] private LayerMask raycastMask = ~0;
        [SerializeField, Min(0.5f)] private float maxRayDistance = 12f;

        [Header("Звук задувания (опционально; иначе процедурный мягкий выдох)")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip extinguishSfx;
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.65f;

        // Палитра «Тёплая тревога» (в покое чуть приглушённее, чем на наушниках)
        private static readonly Color WarmLightColor = new Color(1.000f, 0.678f, 0.302f, 1f);      // #FFAD4D
        private static readonly Color HoverAmberColor = new Color(0.898f, 0.604f, 0.220f, 1f);     // #E59A38
        private static readonly Color IdleAmberColor = new Color(0.760f, 0.505f, 0.215f, 0.78f);
        private static readonly Color TitleCreamColor = new Color(0.953f, 0.886f, 0.753f, 1f);     // #F3E2C0
        private static readonly Color IdleCreamColor = new Color(0.840f, 0.770f, 0.645f, 0.88f);

        private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorPropId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorPropId = Shader.PropertyToID("_EmissionColor");

        private Canvas _labelCanvas;
        private RectTransform _labelCanvasRect;
        private RectTransform _labelRoot;
        private CanvasGroup _labelCanvasGroup;
        private TextMeshProUGUI _labelTitleTmp;
        private TextMeshProUGUI _labelSubTmp;
        private RawImage _arrowImg;
        private Texture2D _backdropTex;
        private Texture2D _arrowTex;

        private Canvas _fadeCanvas;
        private Image _fadeCurtainImage;

        private Light _hoverRimLight;
        private MeshOutlineHighlighter[] _outlines;
        private Renderer[] _lampRenderers;
        private readonly List<FlameRendererState> _flameRenderers = new List<FlameRendererState>();
        private Renderer _wickRenderer;
        private Color _wickBaseEmission = Color.black;
        private Color _wickBaseColor = new Color(0.18f, 0.14f, 0.10f, 1f);
        private MaterialPropertyBlock _mpb;

        private AudioClip _proceduralExtinguishClip;
        private bool _isHovered;
        private bool _isExiting;
        private bool _suppressedByGameStart;
        private float _hoverBlend;
        private float _animTime;
        private float _suppressedFade = 1f;

        private struct FlameRendererState
        {
            public Renderer Renderer;
            public Color BaseColor;
            public bool HasBaseColor;
            public bool HasColor;
            public Color EmissionColor;
            public bool HasEmission;
            public Vector3 InitialScale;
        }

        public bool IsExiting => _isExiting;

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();

            if (interactionCamera == null)
            {
                interactionCamera = Camera.main;
            }

            if (cameraLook == null && interactionCamera != null)
            {
                cameraLook = interactionCamera.GetComponent<SmoothMouseLookCamera>();
            }

            if (switchboardInteractor == null)
            {
                switchboardInteractor = FindAnyObjectByType<SwitchboardInteractor>();
            }

            if (headphonesStart == null)
            {
                headphonesStart = FindAnyObjectByType<MainMenuHeadphonesStart>();
            }

            if (prologueOverlay == null)
            {
                prologueOverlay = FindAnyObjectByType<PrologueLoadingOverlay>();
            }

            if (keroseneLampFlicker == null)
            {
                keroseneLampFlicker = FindAnyObjectByType<KeroseneLampFlicker>();
            }

            if (lampLight == null && keroseneLampFlicker != null)
            {
                lampLight = keroseneLampFlicker.GetComponentInChildren<Light>(true);
            }

            if (audioSource == null)
            {
                audioSource = GetComponent<AudioSource>();
                if (audioSource == null)
                {
                    audioSource = gameObject.AddComponent<AudioSource>();
                    audioSource.playOnAwake = false;
                    audioSource.loop = false;
                    audioSource.spatialBlend = 0f;
                }
            }

            _lampRenderers = GetComponentsInChildren<Renderer>(true);
            _outlines = GetComponentsInChildren<MeshOutlineHighlighter>(true);
            CollectFlameAndWickRenderers();
            CreateOverlayUI();
        }

        private void Start()
        {
            CreateHoverRimLight();
            SetOutlinesVisible(false);
        }

        private void OnDisable()
        {
            SetOutlinesVisible(false);
            if (_labelRoot != null)
            {
                _labelRoot.gameObject.SetActive(false);
            }
            if (_hoverRimLight != null)
            {
                _hoverRimLight.enabled = false;
            }
            _isHovered = false;
            GameplayInputGate.ReleaseBlock(this);
        }

        private void OnDestroy()
        {
            GameplayInputGate.ReleaseBlock(this);
            if (_proceduralExtinguishClip != null) Destroy(_proceduralExtinguishClip);
            if (_backdropTex != null) Destroy(_backdropTex);
            if (_arrowTex != null) Destroy(_arrowTex);
        }

        private void Update()
        {
            if (_isExiting)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _animTime += dt;

            // Если игрок уже запустил смену через наушники / открылся пролог — тихо гасим нашу плашку и не мешаем.
            if (IsGameStartInProgress())
            {
                if (!_suppressedByGameStart)
                {
                    _suppressedByGameStart = true;
                    _isHovered = false;
                    SetOutlinesVisible(false);
                }

                _suppressedFade = Mathf.MoveTowards(_suppressedFade, 0f, dt * 5f);
                if (_hoverRimLight != null)
                {
                    _hoverRimLight.intensity = Mathf.MoveTowards(_hoverRimLight.intensity, 0f, dt * 4f);
                }
                if (_labelCanvasGroup != null)
                {
                    _labelCanvasGroup.alpha = Mathf.Min(_labelCanvasGroup.alpha, _suppressedFade);
                }
                if (_suppressedFade <= 0.005f && _labelRoot != null && _labelRoot.gameObject.activeSelf)
                {
                    _labelRoot.gameObject.SetActive(false);
                }
                return;
            }

            bool isCameraFocused = cameraLook != null && cameraLook.IsFocused;
            bool canInteract = !GameplayInputGate.IsBlocked &&
                               !isCameraFocused &&
                               (switchboardInteractor == null || switchboardInteractor.ActivePlug == null) &&
                               !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            // Esc в Главном меню (вне фокуса карты/коммутатора) — дублёр выхода через лампу.
            if (allowEscapeKey && !isCameraFocused && !GameplayInputGate.IsBlocked && WasEscapePressed())
            {
                BeginLampExit();
                return;
            }

            bool hoveredNow = false;
            if (canInteract && TryGetMousePosition(out Vector2 mousePos))
            {
                hoveredNow = IsHitOnLamp(mousePos);
            }

            if (hoveredNow != _isHovered)
            {
                _isHovered = hoveredNow;
                SetOutlinesVisible(_isHovered);
            }

            _hoverBlend = Mathf.MoveTowards(_hoverBlend, _isHovered ? 1f : 0f, dt * 6.5f);
            UpdateHoverRimLight(dt);

            if (_isHovered && WasLeftMousePressed())
            {
                BeginLampExit();
            }
        }

        private void LateUpdate()
        {
            UpdateFloatingLabel();
        }

        /// <summary>
        /// Запускает атмосферный выход из игры: скрывает обе плашки, задувает керосиновую лампу,
        /// плавно уводит музыку и экран в чёрный за ~0.85с и закрывает приложение.
        /// </summary>
        public void BeginLampExit()
        {
            if (_isExiting || IsGameStartInProgress())
            {
                return;
            }

            _isExiting = true;
            _isHovered = false;
            SetOutlinesVisible(false);

            GameplayInputGate.AcquireBlock(this, hideReticle: true);

            // Скрываем плашку и акцентный свет наушников, чтобы обе плашки исчезли синхронно.
            if (headphonesStart == null)
            {
                headphonesStart = FindAnyObjectByType<MainMenuHeadphonesStart>();
            }
            if (headphonesStart != null)
            {
                headphonesStart.SuppressForExit(0.18f);
            }

            PlayExtinguishSfx();
            GameMusicController.FadeOutAndMute(exitDuration);

            StartCoroutine(ExtinguishAndQuitRoutine());
        }

        private IEnumerator ExtinguishAndQuitRoutine()
        {
            float duration = Mathf.Max(0.35f, exitDuration);
            float startLabelAlpha = _labelCanvasGroup != null ? _labelCanvasGroup.alpha : 0f;
            float startRimIntensity = _hoverRimLight != null ? _hoverRimLight.intensity : 0f;
            float startDirectLightIntensity = lampLight != null ? lampLight.intensity : 0f;
            float startFlickerMult = keroseneLampFlicker != null ? keroseneLampFlicker.IntensityMultiplier : 1f;

            if (keroseneLampFlicker != null)
            {
                keroseneLampFlicker.TriggerFlameShudder(1.65f);
            }

            if (_fadeCurtainImage != null)
            {
                _fadeCurtainImage.gameObject.SetActive(true);
                _fadeCurtainImage.color = new Color(0f, 0f, 0f, 0f);
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / duration);

                // 1. Быстро скрываем плашку и блик наведения (~0.18с)
                float labelFade = 1f - Mathf.Clamp01(elapsed / 0.18f);
                if (_labelCanvasGroup != null)
                {
                    _labelCanvasGroup.alpha = startLabelAlpha * labelFade;
                }
                if (labelFade <= 0.001f && _labelRoot != null && _labelRoot.gameObject.activeSelf)
                {
                    _labelRoot.gameObject.SetActive(false);
                }
                if (_hoverRimLight != null)
                {
                    _hoverRimLight.intensity = startRimIntensity * labelFade;
                }

                // 2. Короткое «задувание» (дрожание пламени в первые 25% времени) -> плавное угасание до 0 к 78%
                float flameLevel;
                if (u < 0.26f)
                {
                    float bu = u / 0.26f;
                    // Живое прерывистое мерцание от выдоха: провал -> короткая вспышка -> спад
                    float flutter = 1f - 0.34f * Mathf.Sin(bu * Mathf.PI * 2.5f) - 0.25f * bu;
                    flameLevel = Mathf.Clamp01(flutter);
                }
                else
                {
                    float du = Mathf.Clamp01((u - 0.26f) / 0.52f);
                    float smoothOut = 1f - du * du * (3f - 2f * du);
                    float tailFlicker = 1f + Mathf.Sin(du * Mathf.PI * 4f) * 0.08f * (1f - du);
                    flameLevel = Mathf.Clamp01(0.75f * smoothOut * tailFlicker);
                }

                if (keroseneLampFlicker != null)
                {
                    keroseneLampFlicker.IntensityMultiplier = startFlickerMult * flameLevel;
                }
                else if (lampLight != null)
                {
                    lampLight.intensity = startDirectLightIntensity * flameLevel;
                }

                ApplyFlameAndWickDim(flameLevel);

                // 3. Чёрный фейд экрана (начинается чуть мягче, чтобы было видно гаснущую лампу, и доходит до 1.0 к 0.85с)
                if (_fadeCurtainImage != null)
                {
                    float fadeU = Mathf.Clamp01((u - 0.12f) / 0.88f);
                    float smoothFade = fadeU * fadeU * (3f - 2f * fadeU);
                    _fadeCurtainImage.color = new Color(0f, 0f, 0f, smoothFade);
                }

                yield return null;
            }

            // Гарантируем полностью потушенную лампу и абсолютную темноту
            if (keroseneLampFlicker != null)
            {
                keroseneLampFlicker.IntensityMultiplier = 0f;
            }
            if (lampLight != null)
            {
                lampLight.intensity = 0f;
            }
            ApplyFlameAndWickDim(0f);

            if (_fadeCurtainImage != null)
            {
                _fadeCurtainImage.color = Color.black;
            }

            // Короткая пауза в темноте (~0.08с), чтобы звук и фейд завершились чисто
            float tail = 0.08f;
            while (tail > 0f)
            {
                tail -= Time.unscaledDeltaTime;
                yield return null;
            }

            QuitApplicationNow();
        }

        private static void QuitApplicationNow()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private bool IsGameStartInProgress()
        {
            if (headphonesStart != null && headphonesStart.IsTransitioning)
            {
                return true;
            }

            if (prologueOverlay == null)
            {
                prologueOverlay = FindAnyObjectByType<PrologueLoadingOverlay>();
            }

            return prologueOverlay != null && prologueOverlay.IsRunning;
        }

        private void CollectFlameAndWickRenderers()
        {
            _flameRenderers.Clear();

            if (keroseneLampFlicker != null)
            {
                Renderer[] rigRenderers = keroseneLampFlicker.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < rigRenderers.Length; i++)
                {
                    Renderer r = rigRenderers[i];
                    if (r == null) continue;

                    Material mat = r.sharedMaterial;
                    var state = new FlameRendererState
                    {
                        Renderer = r,
                        InitialScale = r.transform.localScale,
                        HasBaseColor = mat != null && mat.HasProperty(BaseColorPropId),
                        HasColor = mat != null && mat.HasProperty(ColorPropId),
                        HasEmission = mat != null && mat.HasProperty(EmissionColorPropId)
                    };

                    if (state.HasBaseColor) state.BaseColor = mat.GetColor(BaseColorPropId);
                    else if (state.HasColor) state.BaseColor = mat.GetColor(ColorPropId);
                    else state.BaseColor = Color.white;

                    if (state.HasEmission) state.EmissionColor = mat.GetColor(EmissionColorPropId);

                    _flameRenderers.Add(state);
                }
            }

            // Находим фитиль (Lamp_Wick) среди дочерних рендереров лампы
            if (_lampRenderers != null)
            {
                for (int i = 0; i < _lampRenderers.Length; i++)
                {
                    Renderer r = _lampRenderers[i];
                    if (r != null && r.name.IndexOf("Wick", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        r.name.IndexOf("Knob", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        _wickRenderer = r;
                        Material m = r.sharedMaterial;
                        if (m != null)
                        {
                            if (m.HasProperty(EmissionColorPropId)) _wickBaseEmission = m.GetColor(EmissionColorPropId);
                            if (m.HasProperty(BaseColorPropId)) _wickBaseColor = m.GetColor(BaseColorPropId);
                        }
                        break;
                    }
                }
            }
        }

        private void ApplyFlameAndWickDim(float level01)
        {
            float clamped = Mathf.Clamp01(level01);

            for (int i = 0; i < _flameRenderers.Count; i++)
            {
                FlameRendererState state = _flameRenderers[i];
                if (state.Renderer == null) continue;

                if (clamped <= 0.005f)
                {
                    state.Renderer.enabled = false;
                    continue;
                }

                state.Renderer.enabled = true;
                state.Renderer.GetPropertyBlock(_mpb);

                // Плавно уводим цвет и альфу пламени в 0
                Color dimmed = new Color(
                    state.BaseColor.r * clamped,
                    state.BaseColor.g * clamped * clamped,
                    state.BaseColor.b * clamped * clamped,
                    state.BaseColor.a * clamped);

                if (state.HasBaseColor) _mpb.SetColor(BaseColorPropId, dimmed);
                if (state.HasColor) _mpb.SetColor(ColorPropId, dimmed);
                if (state.HasEmission) _mpb.SetColor(EmissionColorPropId, state.EmissionColor * clamped);
                state.Renderer.SetPropertyBlock(_mpb);
            }

            if (_wickRenderer != null)
            {
                _wickRenderer.GetPropertyBlock(_mpb);
                if (_wickRenderer.sharedMaterial != null && _wickRenderer.sharedMaterial.HasProperty(EmissionColorPropId))
                {
                    _mpb.SetColor(EmissionColorPropId, _wickBaseEmission * clamped);
                }
                if (_wickRenderer.sharedMaterial != null && _wickRenderer.sharedMaterial.HasProperty(BaseColorPropId))
                {
                    Color darkWick = Color.Lerp(_wickBaseColor * 0.45f, _wickBaseColor, clamped);
                    darkWick.a = _wickBaseColor.a;
                    _mpb.SetColor(BaseColorPropId, darkWick);
                }
                _wickRenderer.SetPropertyBlock(_mpb);
            }
        }

        private void CreateHoverRimLight()
        {
            if (_hoverRimLight != null)
            {
                return;
            }

            Bounds bounds = CalculateLampBounds();
            Vector3 lightPos = bounds.center + Vector3.up * 0.06f;

            Camera cam = interactionCamera != null ? interactionCamera : Camera.main;
            if (cam != null)
            {
                Vector3 toCam = cam.transform.position - bounds.center;
                if (toCam.sqrMagnitude > 0.0001f)
                {
                    lightPos += toCam.normalized * 0.09f;
                }
            }

            GameObject lightGo = new GameObject("LampHoverRimLight");
            lightGo.transform.SetParent(transform, true);
            lightGo.transform.position = lightPos;

            _hoverRimLight = lightGo.AddComponent<Light>();
            _hoverRimLight.type = LightType.Point;
            _hoverRimLight.color = WarmLightColor;
            _hoverRimLight.range = hoverRimLightRange;
            _hoverRimLight.shadows = LightShadows.None;
            _hoverRimLight.intensity = 0f;
        }

        private void UpdateHoverRimLight(float dt)
        {
            if (_hoverRimLight == null)
            {
                return;
            }

            float targetIntensity = hoverRimLightIntensity * _hoverBlend;
            _hoverRimLight.intensity = Mathf.MoveTowards(_hoverRimLight.intensity, targetIntensity, dt * 3.8f);
        }

        private void SetOutlinesVisible(bool visible)
        {
            if (_outlines == null || _outlines.Length == 0)
            {
                return;
            }

            for (int i = 0; i < _outlines.Length; i++)
            {
                if (_outlines[i] != null)
                {
                    _outlines[i].SetOutlined(visible);
                }
            }
        }

        private void UpdateFloatingLabel()
        {
            if (_labelRoot == null || _labelCanvasRect == null || _isExiting || _suppressedByGameStart)
            {
                return;
            }

            bool isCameraFocused = cameraLook != null && cameraLook.IsFocused;
            if (isCameraFocused || GameplayInputGate.IsBlocked)
            {
                if (_labelRoot.gameObject.activeSelf) _labelRoot.gameObject.SetActive(false);
                return;
            }

            Camera cam = interactionCamera != null ? interactionCamera : Camera.main;
            if (cam == null)
            {
                if (_labelRoot.gameObject.activeSelf) _labelRoot.gameObject.SetActive(false);
                return;
            }

            Bounds bounds = CalculateLampBounds();
            Vector3 anchorWorld = bounds.center + Vector3.up * (bounds.extents.y + labelHeightOffset);
            Vector3 screenPos = cam.WorldToScreenPoint(anchorWorld);

            bool onScreen = screenPos.z > 0f &&
                            screenPos.x >= 0f && screenPos.x <= Screen.width &&
                            screenPos.y >= 0f && screenPos.y <= Screen.height;

            if (!onScreen)
            {
                if (_labelRoot.gameObject.activeSelf) _labelRoot.gameObject.SetActive(false);
                return;
            }

            if (!_labelRoot.gameObject.activeSelf)
            {
                _labelRoot.gameObject.SetActive(true);
            }

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_labelCanvasRect, screenPos, null, out Vector2 localPos))
            {
                // Более спокойное и деликатное покачивание (±2.2 px), чем на наушниках
                float bob = Mathf.Sin(_animTime * (2f * Mathf.PI / 3.2f) + 1.1f) * 2.2f;
                Vector2 pos = localPos + new Vector2(0f, bob);

                // Мягко удерживаем плашку внутри экрана по горизонтали (чтобы не обрезалась у левого края)
                Rect cr = _labelCanvasRect.rect;
                float halfW = _labelRoot.sizeDelta.x * 0.5f + 16f;
                pos.x = Mathf.Clamp(pos.x, cr.xMin + halfW, cr.xMax - halfW);
                pos.y = Mathf.Clamp(pos.y, cr.yMin + 16f, cr.yMax - _labelRoot.sizeDelta.y - 16f);

                _labelRoot.anchoredPosition = pos;
            }

            // В покое чуть компактнее и тише (0.90 / alpha 0.46..0.56), при наведении плавно становится яркой (1.05 / alpha 1.0)
            float scale = Mathf.Lerp(0.90f, 1.05f, _hoverBlend);
            _labelRoot.localScale = new Vector3(scale, scale, 1f);

            if (_labelCanvasGroup != null)
            {
                float breathWave = 0.5f + 0.5f * Mathf.Sin(_animTime * (2f * Mathf.PI / 3.2f) + 1.1f);
                float idleAlpha = Mathf.Lerp(0.46f, 0.58f, breathWave);
                _labelCanvasGroup.alpha = Mathf.Lerp(idleAlpha, 1.0f, _hoverBlend);
            }

            if (_labelTitleTmp != null)
            {
                _labelTitleTmp.color = Color.Lerp(IdleCreamColor, TitleCreamColor, _hoverBlend);
            }

            if (_labelSubTmp != null)
            {
                Color hoverSub = new Color(HoverAmberColor.r, HoverAmberColor.g, HoverAmberColor.b, 0.96f);
                _labelSubTmp.color = Color.Lerp(IdleAmberColor, hoverSub, _hoverBlend);
            }

            if (_arrowImg != null)
            {
                _arrowImg.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.60f, 0.95f, _hoverBlend));
            }
        }

        private Bounds CalculateLampBounds()
        {
            if (_lampRenderers == null || _lampRenderers.Length == 0)
            {
                _lampRenderers = GetComponentsInChildren<Renderer>(true);
            }

            bool hasBounds = false;
            Bounds combined = new Bounds(transform.position, Vector3.one * 0.15f);

            if (_lampRenderers != null)
            {
                for (int i = 0; i < _lampRenderers.Length; i++)
                {
                    Renderer r = _lampRenderers[i];
                    if (r == null) continue;
                    // Не учитываем скрытые служебные меши обводки
                    if (r.name.IndexOf("AnimeOutline", StringComparison.OrdinalIgnoreCase) >= 0) continue;

                    if (!hasBounds)
                    {
                        combined = r.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        combined.Encapsulate(r.bounds);
                    }
                }
            }

            return combined;
        }

        private bool IsHitOnLamp(Vector2 mousePos)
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

        private void CreateOverlayUI()
        {
            if (_labelCanvas != null)
            {
                return;
            }

            // 1. Canvas плавающей плашки (строго БЕЗ GraphicRaycaster, ниже PrologueLoadingOverlay)
            GameObject canvasGo = new GameObject("MainMenuLampOverlay");
            canvasGo.transform.SetParent(transform, false);

            _labelCanvas = canvasGo.AddComponent<Canvas>();
            _labelCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _labelCanvas.sortingOrder = 490;
            _labelCanvasRect = canvasGo.GetComponent<RectTransform>();

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Контейнер парящей плашки (строго raycastTarget = false и blocksRaycasts = false)
            GameObject labelGo = new GameObject("LampExitFloatingLabel");
            labelGo.transform.SetParent(canvasGo.transform, false);
            _labelRoot = labelGo.AddComponent<RectTransform>();
            _labelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _labelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _labelRoot.pivot = new Vector2(0.5f, 0f);
            _labelRoot.sizeDelta = new Vector2(360f, 84f);

            _labelCanvasGroup = labelGo.AddComponent<CanvasGroup>();
            _labelCanvasGroup.alpha = 0.5f;
            _labelCanvasGroup.blocksRaycasts = false;
            _labelCanvasGroup.interactable = false;

            _backdropTex = CreateSoftEllipticalBackdropTexture(128, 64, 0.32f);
            GameObject bgGo = new GameObject("SoftBackdrop");
            bgGo.transform.SetParent(labelGo.transform, false);
            RectTransform bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchorMin = new Vector2(0.5f, 0.5f);
            bgRt.anchorMax = new Vector2(0.5f, 0.5f);
            bgRt.pivot = new Vector2(0.5f, 0.5f);
            bgRt.anchoredPosition = new Vector2(0f, 6f);
            bgRt.sizeDelta = new Vector2(340f, 76f);
            RawImage bgImg = bgGo.AddComponent<RawImage>();
            bgImg.texture = _backdropTex;
            bgImg.color = Color.white;
            bgImg.raycastTarget = false;

            CreateLabelTmp(
                labelGo.transform, "TitleShadow", labelTitleText,
                20.5f, FontStyles.Bold, new Color(0f, 0f, 0f, 0.62f), 4.2f,
                new Vector2(1.5f, 44.5f), new Vector2(350f, 30f));

            _labelTitleTmp = CreateLabelTmp(
                labelGo.transform, "TitleText", labelTitleText,
                20.5f, FontStyles.Bold, IdleCreamColor, 4.2f,
                new Vector2(0f, 46f), new Vector2(350f, 30f));

            _labelSubTmp = CreateLabelTmp(
                labelGo.transform, "SubText", labelSubtext,
                13f, FontStyles.Normal, IdleAmberColor, 2.2f,
                new Vector2(0f, 22f), new Vector2(350f, 22f));

            _arrowTex = CreateDownArrowTexture(18, 10, HoverAmberColor);
            GameObject arrowGo = new GameObject("DownArrow");
            arrowGo.transform.SetParent(labelGo.transform, false);
            RectTransform arrowRt = arrowGo.AddComponent<RectTransform>();
            arrowRt.anchorMin = new Vector2(0.5f, 0f);
            arrowRt.anchorMax = new Vector2(0.5f, 0f);
            arrowRt.pivot = new Vector2(0.5f, 0.5f);
            arrowRt.anchoredPosition = new Vector2(0f, 8f);
            arrowRt.sizeDelta = new Vector2(14f, 8f);
            _arrowImg = arrowGo.AddComponent<RawImage>();
            _arrowImg.texture = _arrowTex;
            _arrowImg.color = new Color(1f, 1f, 1f, 0.65f);
            _arrowImg.raycastTarget = false;

            // 2. Отдельный Canvas чёрного фейда выхода (поверх всего экрана при задувании)
            GameObject fadeCanvasGo = new GameObject("MainMenuLampExitFadeCanvas");
            fadeCanvasGo.transform.SetParent(transform, false);

            _fadeCanvas = fadeCanvasGo.AddComponent<Canvas>();
            _fadeCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _fadeCanvas.sortingOrder = 15000;

            GameObject fadeGo = new GameObject("ExitFadeCurtain");
            fadeGo.transform.SetParent(fadeCanvasGo.transform, false);
            _fadeCurtainImage = fadeGo.AddComponent<Image>();
            _fadeCurtainImage.color = new Color(0f, 0f, 0f, 0f);
            _fadeCurtainImage.raycastTarget = false;

            RectTransform frt = _fadeCurtainImage.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = Vector2.zero;
            frt.offsetMax = Vector2.zero;
            fadeGo.SetActive(false);
        }

        private static TextMeshProUGUI CreateLabelTmp(
            Transform parent,
            string name,
            string text,
            float fontSize,
            FontStyles style,
            Color color,
            float charSpacing,
            Vector2 anchoredPos,
            Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.characterSpacing = charSpacing;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static Texture2D CreateSoftEllipticalBackdropTexture(int width, int height, float centerAlpha)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            for (int y = 0; y < height; y++)
            {
                float ny = (y / (float)(height - 1)) * 2f - 1f;
                for (int x = 0; x < width; x++)
                {
                    float nx = (x / (float)(width - 1)) * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float falloff = Mathf.Clamp01(1f - dist);
                    falloff = falloff * falloff * (3f - 2f * falloff);
                    tex.SetPixel(x, y, new Color(0.03f, 0.025f, 0.02f, centerAlpha * falloff));
                }
            }

            tex.Apply();
            return tex;
        }

        private static Texture2D CreateDownArrowTexture(int width, int height, Color color)
        {
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            Color clear = new Color(color.r, color.g, color.b, 0f);
            float halfW = (width - 1) * 0.5f;

            for (int y = 0; y < height; y++)
            {
                float t = y / (float)(height - 1);
                float maxHalfSpan = t * halfW;

                for (int x = 0; x < width; x++)
                {
                    float dx = Mathf.Abs(x - halfW);
                    float edge = maxHalfSpan - dx;
                    if (edge >= 0f)
                    {
                        float aa = Mathf.Clamp01(edge + 0.5f);
                        tex.SetPixel(x, y, new Color(color.r, color.g, color.b, color.a * aa));
                    }
                    else
                    {
                        tex.SetPixel(x, y, clear);
                    }
                }
            }

            tex.Apply();
            return tex;
        }

        private void PlayExtinguishSfx()
        {
            if (audioSource == null)
            {
                return;
            }

            AudioClip clip = extinguishSfx != null ? extinguishSfx : GetOrCreateLampBlowoutClip();
            if (clip != null)
            {
                audioSource.PlayOneShot(clip, sfxVolume);
            }
        }

        private AudioClip GetOrCreateLampBlowoutClip()
        {
            if (_proceduralExtinguishClip != null)
            {
                return _proceduralExtinguishClip;
            }

            const int sampleRate = 44100;
            const float duration = 0.58f;
            int sampleCount = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[sampleCount];
            var rng = new System.Random(7331);
            float lp1 = 0f;
            float lp2 = 0f;
            float hp = 0f;
            float prev = 0f;

            // Мягкий направленный выдох задувания керосиновой лампы + тихий щелчок фитиля
            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)sampleRate;
                float u = t / duration;
                float white = (float)(rng.NextDouble() * 2.0 - 1.0);

                // Полосовой воздушный шум выдоха
                lp1 += 0.16f * (white - lp1);
                lp2 += 0.055f * (lp1 - lp2);
                hp = 0.84f * (hp + lp1 - prev);
                prev = lp1;

                float puffEnv = Mathf.Clamp01(u * 9.5f) * Mathf.Exp(-u * 4.4f);
                float breath = (hp * 0.52f + lp2 * 0.72f) * puffEnv;

                // Короткий мягкий глухой хлопок затухания пламени на ~0.16с
                float flamePop = 0f;
                if (t >= 0.12f && t < 0.24f)
                {
                    float pt = t - 0.12f;
                    flamePop = Mathf.Sin(2f * Mathf.PI * 125f * pt) * Mathf.Exp(-pt * 34f) * 0.26f;
                }

                samples[i] = Mathf.Clamp((breath + flamePop) * 0.9f, -0.95f, 0.95f);
            }

            _proceduralExtinguishClip = AudioClip.Create("KeroseneLampBlowout", sampleCount, 1, sampleRate, false);
            _proceduralExtinguishClip.SetData(samples, 0);
            return _proceduralExtinguishClip;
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
