using System;
using System.Collections;
using System.Reflection;
using LastSignal.Audio;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LastSignal.SwitchboardSystem
{
    /// <summary>
    /// Кнопка старта игры в сцене Главного меню: наушники справа на столе.
    /// - Создаёт тёплый дышащий акцентный свет (Rim/Highlight) над наушниками.
    /// - Поддерживает мягкую пульсацию контура (MeshOutlineHighlighter / AnimeOutline) в покое и яркий янтарь при наведении.
    /// - Показывает кинематографичную парящую Screen-Space метку над наушниками.
    /// - При клике ЛКМ плавно гасит метку и свет, проигрывает SFX и запускает экран пролога (PrologueLoadingOverlay).
    /// </summary>
    public sealed class MainMenuHeadphonesStart : MonoBehaviour
    {
        [Header("Переход в игру")]
        [SerializeField] private string gameplaySceneName = "SampleScene";
        [SerializeField] private string hoverPromptText = "Надеть наушники";
        [SerializeField, Min(0.05f)] private float fadeDuration = 0.6f;

        [Header("Визуальный акцент (палитра «Тёплая тревога»)")]
        [SerializeField] private string labelTitleText = "НАЧАТЬ СМЕНУ";
        [SerializeField] private string labelIdleSubtext = "НАДЕТЬ НАУШНИКИ · ЛКМ";
        [SerializeField] private string labelHoverSubtext = "КЛИКНИТЕ ЛКМ";
        [SerializeField, Range(0.12f, 0.30f)] private float lightHeightOffset = 0.19f;
        [SerializeField, Range(0.0f, 0.25f)] private float lightTowardCameraOffset = 0.08f;
        [SerializeField, Min(0.2f)] private float accentLightRange = 0.65f;
        [SerializeField, Min(0.05f)] private float accentFadeOutDuration = 0.25f;

        [Header("Ссылки (заполняются автоматически)")]
        [SerializeField] private PrologueLoadingOverlay prologueOverlay;
        [SerializeField] private Camera interactionCamera;
        [SerializeField] private SwitchboardInteractor switchboardInteractor;
        [SerializeField] private LayerMask raycastMask = ~0;
        [SerializeField, Min(0.5f)] private float maxRayDistance = 12f;

        [Header("Звук")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip clickSfx;
        [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.75f;

        // Палитра «Тёплая тревога»
        private static readonly Color WarmLightColor = new Color(1.000f, 0.678f, 0.302f, 1f);      // #FFAD4D
        private static readonly Color HoverAmberColor = new Color(0.898f, 0.604f, 0.220f, 1f);     // #E59A38
        private static readonly Color TitleCreamColor = new Color(0.953f, 0.886f, 0.753f, 1f);     // #F3E2C0
        private static readonly Color IdleOutlineLow = new Color(0.68f, 0.42f, 0.14f, 0.48f);
        private static readonly Color IdleOutlineHigh = new Color(0.86f, 0.56f, 0.20f, 0.78f);

        private Component _outlineComponent;
        private MethodInfo _outlineToggleMethod;
        private PropertyInfo _outlineColorProp;
        private FieldInfo _outlineColorField;
        private PropertyInfo _outlineWidthProp;
        private FieldInfo _outlineWidthField;
        private float _baseOutlineWidth = -1f;

        private Light _accentLight;
        private float _currentLightIntensity = 0.45f;

        private Canvas _overlayCanvas;
        private RectTransform _canvasRect;
        private Image _fadeImage;
        private RectTransform _labelRoot;
        private CanvasGroup _labelCanvasGroup;
        private TextMeshProUGUI _labelTitleTmp;
        private TextMeshProUGUI _labelSubTmp;
        private Texture2D _backdropTex;
        private Texture2D _arrowTex;

        private AudioClip _proceduralClickClip;
        private Renderer[] _cachedRenderers;
        private Coroutine _accentFadeRoutine;

        private bool _isHovered;
        private bool _isTransitioning;
        private bool _outlineVisible;
        private float _hoverBlend;
        private float _animTime;

        public bool IsTransitioning => _isTransitioning;

        /// <summary>
        /// Блокирует клики по наушникам и плавно скрывает их плашку и акцентный свет (например, при выходе через лампу).
        /// </summary>
        public void SuppressForExit(float customFadeDuration = 0.2f)
        {
            if (_isTransitioning)
            {
                return;
            }

            _isTransitioning = true;
            _isHovered = false;
            SetOutlineVisible(false);
            accentFadeOutDuration = Mathf.Max(0.05f, customFadeDuration);

            if (_accentFadeRoutine != null)
            {
                StopCoroutine(_accentFadeRoutine);
            }
            _accentFadeRoutine = StartCoroutine(FadeOutAccentRoutine());
        }

        private void Awake()
        {
            if (interactionCamera == null)
            {
                interactionCamera = Camera.main;
            }

            if (switchboardInteractor == null)
            {
                switchboardInteractor = FindAnyObjectByType<SwitchboardInteractor>();
            }

            if (audioSource == null)
            {
                audioSource = GetComponent<AudioSource>();
                if (audioSource == null)
                {
                    audioSource = gameObject.AddComponent<AudioSource>();
                    audioSource.playOnAwake = false;
                    audioSource.spatialBlend = 0f;
                }
            }

            _cachedRenderers = GetComponentsInChildren<Renderer>(true);
            ResolveOutlineHighlighter();
            CreateOverlayUI();
            SetOutlineVisible(true);
        }

        private void Start()
        {
            CreateAccentPointLight();
        }

        private void OnDisable()
        {
            SetOutlineVisible(false);
            if (_labelRoot != null)
            {
                _labelRoot.gameObject.SetActive(false);
            }
            if (_accentLight != null)
            {
                _accentLight.enabled = false;
            }
            _isHovered = false;
        }

        private void OnDestroy()
        {
            if (_proceduralClickClip != null) Destroy(_proceduralClickClip);
            if (_backdropTex != null) Destroy(_backdropTex);
            if (_arrowTex != null) Destroy(_arrowTex);
        }

        private void Update()
        {
            if (_isTransitioning)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            _animTime += dt;

            bool canInteract = !GameplayInputGate.IsBlocked &&
                               (switchboardInteractor == null || switchboardInteractor.ActivePlug == null) &&
                               !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());

            bool hoveredNow = false;
            if (canInteract && TryGetMousePosition(out Vector2 mousePos))
            {
                hoveredNow = IsHitOnHeadphones(mousePos);
            }

            if (hoveredNow != _isHovered)
            {
                _isHovered = hoveredNow;
                if (_labelSubTmp != null)
                {
                    _labelSubTmp.text = _isHovered ? labelHoverSubtext : labelIdleSubtext;
                }
            }

            _hoverBlend = Mathf.MoveTowards(_hoverBlend, _isHovered ? 1f : 0f, dt * 6.5f);

            UpdateAccentLight(dt);
            UpdateOutlinePulse();

            if (_isHovered && WasLeftMousePressed())
            {
                BeginGameTransition();
            }
        }

        private void LateUpdate()
        {
            UpdateFloatingLabel();
        }

        /// <summary>
        /// Точка входа в переход из Главного меню в основную сцену.
        /// Плавно гасит метку и акцентный свет, затем запускает PrologueLoadingOverlay.
        /// </summary>
        public void BeginGameTransition()
        {
            if (_isTransitioning)
            {
                return;
            }

            _isTransitioning = true;
            _isHovered = false;
            SetOutlineVisible(false);

            if (_accentFadeRoutine != null)
            {
                StopCoroutine(_accentFadeRoutine);
            }
            _accentFadeRoutine = StartCoroutine(FadeOutAccentRoutine());

            PlayClickSfx();

            if (prologueOverlay == null)
            {
                prologueOverlay = GetComponent<PrologueLoadingOverlay>();
                if (prologueOverlay == null)
                {
                    prologueOverlay = FindAnyObjectByType<PrologueLoadingOverlay>();
                }
                if (prologueOverlay == null)
                {
                    prologueOverlay = gameObject.AddComponent<PrologueLoadingOverlay>();
                }
            }

            if (prologueOverlay != null)
            {
                GameMusicController.SetState(MusicVolumeState.Prologue);
                prologueOverlay.BeginPrologue(gameplaySceneName);
                return;
            }

            StartCoroutine(FadeAndLoadSceneRoutine());
        }

        private IEnumerator FadeOutAccentRoutine()
        {
            float startLight = _accentLight != null ? _accentLight.intensity : 0f;
            float startAlpha = _labelCanvasGroup != null ? _labelCanvasGroup.alpha : 0f;
            float dur = Mathf.Max(0.05f, accentFadeOutDuration);
            float elapsed = 0f;

            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float t = 1f - Mathf.Clamp01(elapsed / dur);

                if (_accentLight != null)
                {
                    _accentLight.intensity = startLight * t;
                }

                if (_labelCanvasGroup != null)
                {
                    _labelCanvasGroup.alpha = startAlpha * t;
                }

                yield return null;
            }

            if (_accentLight != null)
            {
                _accentLight.intensity = 0f;
                _accentLight.enabled = false;
            }

            if (_labelCanvasGroup != null)
            {
                _labelCanvasGroup.alpha = 0f;
            }

            if (_labelRoot != null)
            {
                _labelRoot.gameObject.SetActive(false);
            }

            _accentFadeRoutine = null;
        }

        private IEnumerator FadeAndLoadSceneRoutine()
        {
            if (_fadeImage == null)
            {
                CreateOverlayUI();
            }

            if (_fadeImage != null)
            {
                _fadeImage.gameObject.SetActive(true);
                Color c = new Color(0f, 0f, 0f, 0f);
                _fadeImage.color = c;

                float elapsed = 0f;
                float dur = Mathf.Max(0.05f, fadeDuration);
                while (elapsed < dur)
                {
                    elapsed += Time.unscaledDeltaTime;
                    c.a = Mathf.Clamp01(elapsed / dur);
                    _fadeImage.color = c;
                    yield return null;
                }

                c.a = 1f;
                _fadeImage.color = c;
            }

            if (!string.IsNullOrEmpty(gameplaySceneName))
            {
                SceneManager.LoadScene(gameplaySceneName);
            }
        }

        private void CreateAccentPointLight()
        {
            if (_accentLight != null)
            {
                return;
            }

            Bounds bounds = CalculateHeadphonesBounds();
            Vector3 lightWorldPos = bounds.center + Vector3.up * lightHeightOffset;

            Camera cam = interactionCamera != null ? interactionCamera : Camera.main;
            if (cam != null)
            {
                Vector3 toCam = cam.transform.position - bounds.center;
                if (toCam.sqrMagnitude > 0.0001f)
                {
                    lightWorldPos += toCam.normalized * lightTowardCameraOffset;
                }
            }

            GameObject lightGo = new GameObject("HeadphonesAccentLight");
            lightGo.transform.SetParent(transform, true);
            lightGo.transform.position = lightWorldPos;

            _accentLight = lightGo.AddComponent<Light>();
            _accentLight.type = LightType.Point;
            _accentLight.color = WarmLightColor;
            _accentLight.range = accentLightRange;
            _accentLight.shadows = LightShadows.None;
            _accentLight.intensity = 0.8f;
            _currentLightIntensity = 0.8f;
        }

        private void UpdateAccentLight(float dt)
        {
            if (_accentLight == null)
            {
                return;
            }

            // Мягкое «дыхание» 0.45..1.15 с периодом ~2.6 сек; при наведении — до 1.7
            float wave = 0.5f + 0.5f * Mathf.Sin(_animTime * (2f * Mathf.PI / 2.6f));
            float idleIntensity = Mathf.Lerp(0.45f, 1.15f, wave);
            float targetIntensity = Mathf.Lerp(idleIntensity, 1.70f, _hoverBlend);

            _currentLightIntensity = Mathf.MoveTowards(_currentLightIntensity, targetIntensity, dt * 4.5f);
            _accentLight.intensity = _currentLightIntensity;
        }

        private void UpdateOutlinePulse()
        {
            if (_outlineComponent == null)
            {
                return;
            }

            SetOutlineVisible(true);

            float wave = 0.5f + 0.5f * Mathf.Sin(_animTime * (2f * Mathf.PI / 2.6f));
            Color idleColor = Color.Lerp(IdleOutlineLow, IdleOutlineHigh, wave);
            Color targetColor = Color.Lerp(idleColor, HoverAmberColor, _hoverBlend);

            if (_outlineColorProp != null)
            {
                _outlineColorProp.SetValue(_outlineComponent, targetColor);
            }
            else if (_outlineColorField != null)
            {
                _outlineColorField.SetValue(_outlineComponent, targetColor);
            }

            if (_baseOutlineWidth > 0f)
            {
                float idleWidth = _baseOutlineWidth * Mathf.Lerp(0.55f, 0.85f, wave);
                float targetWidth = Mathf.Lerp(idleWidth, _baseOutlineWidth * 1.10f, _hoverBlend);
                if (_outlineWidthProp != null)
                {
                    _outlineWidthProp.SetValue(_outlineComponent, targetWidth);
                }
                else if (_outlineWidthField != null)
                {
                    _outlineWidthField.SetValue(_outlineComponent, targetWidth);
                }
            }
        }

        private void UpdateFloatingLabel()
        {
            if (_labelRoot == null || _canvasRect == null)
            {
                return;
            }

            if (_isTransitioning)
            {
                return;
            }

            Camera cam = interactionCamera != null ? interactionCamera : Camera.main;
            if (cam == null)
            {
                if (_labelRoot.gameObject.activeSelf) _labelRoot.gameObject.SetActive(false);
                return;
            }

            Bounds bounds = CalculateHeadphonesBounds();
            Vector3 anchorWorld = bounds.center + Vector3.up * (bounds.extents.y + 0.06f);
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

            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPos, null, out Vector2 localPos))
            {
                // Мягкое вертикальное покачивание ±4 px (период ~2.4 сек)
                float bob = Mathf.Sin(_animTime * (2f * Mathf.PI / 2.4f)) * 4f;
                _labelRoot.anchoredPosition = localPos + new Vector2(0f, bob);
            }

            // Плавный масштаб 1.0 -> 1.08 и дыхание прозрачности 0.78..1.0 (при наведении = 1.0)
            float scale = Mathf.Lerp(1.0f, 1.08f, _hoverBlend);
            _labelRoot.localScale = new Vector3(scale, scale, 1f);

            if (_labelCanvasGroup != null)
            {
                float breathWave = 0.5f + 0.5f * Mathf.Sin(_animTime * (2f * Mathf.PI / 2.4f));
                float idleAlpha = Mathf.Lerp(0.78f, 1.0f, breathWave);
                _labelCanvasGroup.alpha = Mathf.Lerp(idleAlpha, 1.0f, _hoverBlend);
            }
        }

        private Bounds CalculateHeadphonesBounds()
        {
            if (_cachedRenderers == null || _cachedRenderers.Length == 0)
            {
                _cachedRenderers = GetComponentsInChildren<Renderer>(true);
            }

            bool hasBounds = false;
            Bounds combined = new Bounds(transform.position, Vector3.one * 0.15f);

            if (_cachedRenderers != null)
            {
                for (int i = 0; i < _cachedRenderers.Length; i++)
                {
                    Renderer r = _cachedRenderers[i];
                    if (r == null) continue;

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

        private void ResolveOutlineHighlighter()
        {
            MonoBehaviour[] behaviours = GetComponentsInChildren<MonoBehaviour>(true);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;

                Type t = mb.GetType();
                if (t.Name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                MethodInfo m = t.GetMethod("SetHighlighted", new[] { typeof(bool) })
                               ?? t.GetMethod("SetHighlight", new[] { typeof(bool) })
                               ?? t.GetMethod("SetOutline", new[] { typeof(bool) })
                               ?? t.GetMethod("SetVisible", new[] { typeof(bool) });

                if (m != null)
                {
                    _outlineComponent = mb;
                    _outlineToggleMethod = m;

                    // Пытаемся найти опциональные цвет и ширину контура для мягкого дыхания
                    _outlineColorProp = FindColorProperty(t, flags, "OutlineColor", "HighlightColor", "Color");
                    if (_outlineColorProp == null)
                    {
                        _outlineColorField = FindColorField(t, flags, "outlineColor", "highlightColor", "_outlineColor", "color");
                    }

                    _outlineWidthProp = FindFloatProperty(t, flags, "OutlineWidth", "Width");
                    if (_outlineWidthProp != null)
                    {
                        _baseOutlineWidth = (float)_outlineWidthProp.GetValue(mb);
                    }
                    else
                    {
                        _outlineWidthField = FindFloatField(t, flags, "outlineWidth", "_outlineWidth", "width");
                        if (_outlineWidthField != null)
                        {
                            _baseOutlineWidth = (float)_outlineWidthField.GetValue(mb);
                        }
                    }

                    return;
                }
            }
        }

        private static PropertyInfo FindColorProperty(Type t, BindingFlags flags, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                PropertyInfo p = t.GetProperty(names[i], flags);
                if (p != null && p.PropertyType == typeof(Color) && p.CanWrite)
                {
                    return p;
                }
            }
            return null;
        }

        private static FieldInfo FindColorField(Type t, BindingFlags flags, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                FieldInfo f = t.GetField(names[i], flags);
                if (f != null && f.FieldType == typeof(Color))
                {
                    return f;
                }
            }
            return null;
        }

        private static PropertyInfo FindFloatProperty(Type t, BindingFlags flags, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                PropertyInfo p = t.GetProperty(names[i], flags);
                if (p != null && p.PropertyType == typeof(float) && p.CanRead && p.CanWrite)
                {
                    return p;
                }
            }
            return null;
        }

        private static FieldInfo FindFloatField(Type t, BindingFlags flags, params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                FieldInfo f = t.GetField(names[i], flags);
                if (f != null && f.FieldType == typeof(float))
                {
                    return f;
                }
            }
            return null;
        }

        private void SetOutlineVisible(bool visible)
        {
            if (_outlineVisible == visible)
            {
                return;
            }

            _outlineVisible = visible;
            if (_outlineComponent != null && _outlineToggleMethod != null)
            {
                _outlineToggleMethod.Invoke(_outlineComponent, new object[] { visible });
            }
        }

        private void CreateOverlayUI()
        {
            if (_overlayCanvas != null)
            {
                return;
            }

            GameObject canvasGo = new GameObject("MainMenuHeadphonesOverlay");
            canvasGo.transform.SetParent(transform, false);

            _overlayCanvas = canvasGo.AddComponent<Canvas>();
            _overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Строго ниже PrologueLoadingOverlay (sortingOrder = 10000)
            _overlayCanvas.sortingOrder = 500;
            _canvasRect = canvasGo.GetComponent<RectTransform>();

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Корневой контейнер парящей метки (строго без перехвата кликов)
            GameObject labelGo = new GameObject("HeadphonesFloatingLabel");
            labelGo.transform.SetParent(canvasGo.transform, false);
            _labelRoot = labelGo.AddComponent<RectTransform>();
            _labelRoot.anchorMin = new Vector2(0.5f, 0.5f);
            _labelRoot.anchorMax = new Vector2(0.5f, 0.5f);
            _labelRoot.pivot = new Vector2(0.5f, 0f);
            _labelRoot.sizeDelta = new Vector2(360f, 84f);

            _labelCanvasGroup = labelGo.AddComponent<CanvasGroup>();
            _labelCanvasGroup.alpha = 0.9f;
            _labelCanvasGroup.blocksRaycasts = false;
            _labelCanvasGroup.interactable = false;

            // Мягкая тёмная градиентная подложка для читаемости на фоне стены (без рамок)
            _backdropTex = CreateSoftEllipticalBackdropTexture(128, 64, 0.36f);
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

            // Верхняя строка: «НАЧАТЬ СМЕНУ» (тёплый кремово-янтарный #F3E2C0 + мягкая тень)
            CreateLabelTmp(
                labelGo.transform, "TitleShadow", labelTitleText,
                22f, FontStyles.Bold, new Color(0f, 0f, 0f, 0.65f), 4.5f,
                new Vector2(1.5f, 44.5f), new Vector2(350f, 30f));

            _labelTitleTmp = CreateLabelTmp(
                labelGo.transform, "TitleText", labelTitleText,
                22f, FontStyles.Bold, TitleCreamColor, 4.5f,
                new Vector2(0f, 46f), new Vector2(350f, 30f));

            // Нижняя мелкая строка: «НАДЕТЬ НАУШНИКИ · ЛКМ» (приглушённый янтарь #E59A38, alpha ~0.85)
            Color subColor = new Color(HoverAmberColor.r, HoverAmberColor.g, HoverAmberColor.b, 0.85f);
            _labelSubTmp = CreateLabelTmp(
                labelGo.transform, "SubText", labelIdleSubtext,
                13.5f, FontStyles.Normal, subColor, 2.4f,
                new Vector2(0f, 22f), new Vector2(350f, 22f));

            // Тонкая янтарная стрелочка ▾ вниз прямо на наушники (процедурная текстура — работает с любым шрифтом)
            _arrowTex = CreateDownArrowTexture(18, 10, HoverAmberColor);
            GameObject arrowGo = new GameObject("DownArrow");
            arrowGo.transform.SetParent(labelGo.transform, false);
            RectTransform arrowRt = arrowGo.AddComponent<RectTransform>();
            arrowRt.anchorMin = new Vector2(0.5f, 0f);
            arrowRt.anchorMax = new Vector2(0.5f, 0f);
            arrowRt.pivot = new Vector2(0.5f, 0.5f);
            arrowRt.anchoredPosition = new Vector2(0f, 8f);
            arrowRt.sizeDelta = new Vector2(14f, 8f);
            RawImage arrowImg = arrowGo.AddComponent<RawImage>();
            arrowImg.texture = _arrowTex;
            arrowImg.color = new Color(1f, 1f, 1f, 0.9f);
            arrowImg.raycastTarget = false;

            // Чёрная шторка fallback-перехода (при старте строго alpha = 0, raycastTarget = false и выключена)
            GameObject fadeGo = new GameObject("FadeCurtain");
            fadeGo.transform.SetParent(canvasGo.transform, false);
            _fadeImage = fadeGo.AddComponent<Image>();
            _fadeImage.color = new Color(0f, 0f, 0f, 0f);
            _fadeImage.raycastTarget = false;

            RectTransform frt = _fadeImage.rectTransform;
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
                // y = 0 — нижний кончик стрелки, y = height - 1 — широкая верхняя часть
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

        private void PlayClickSfx()
        {
            if (audioSource == null)
            {
                return;
            }

            AudioClip clip = clickSfx != null ? clickSfx : GetOrCreateSoftClickClip();
            if (clip != null)
            {
                audioSource.PlayOneShot(clip, sfxVolume);
            }
        }

        private AudioClip GetOrCreateSoftClickClip()
        {
            if (_proceduralClickClip != null)
            {
                return _proceduralClickClip;
            }

            const int sampleRate = 44100;
            const float duration = 0.09f;
            int sampleCount = Mathf.CeilToInt(sampleRate * duration);
            float[] samples = new float[sampleCount];

            // Мягкий тактильный щелчок/касание наушников
            for (int i = 0; i < sampleCount; i++)
            {
                float t = i / (float)sampleRate;
                float env = Mathf.Exp(-t * 75f);
                float thump = Mathf.Sin(2f * Mathf.PI * 190f * t) * 0.55f +
                              Mathf.Sin(2f * Mathf.PI * 620f * t) * 0.25f;
                samples[i] = Mathf.Clamp(thump * env * 0.85f, -1f, 1f);
            }

            _proceduralClickClip = AudioClip.Create("HeadphonesPickupClick", sampleCount, 1, sampleRate, false);
            _proceduralClickClip.SetData(samples, 0);
            return _proceduralClickClip;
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
    }
}
