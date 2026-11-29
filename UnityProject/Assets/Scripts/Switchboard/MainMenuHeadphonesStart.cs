using System;
using System.Collections;
using System.Reflection;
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
    /// - При наведении мышью включает подсветку контура (MeshOutlineHighlighter / AnimeOutline) и показывает диегетическую подсказку «Надеть наушники».
    /// - При клике ЛКМ проигрывает мягкий SFX, плавно затемняет экран (0.6с) и запускает переход в SampleScene (через BeginGameTransition()).
    /// </summary>
    public sealed class MainMenuHeadphonesStart : MonoBehaviour
    {
        [Header("Переход в игру")]
        [SerializeField] private string gameplaySceneName = "SampleScene";
        [SerializeField] private string hoverPromptText = "Надеть наушники";
        [SerializeField, Min(0.05f)] private float fadeDuration = 0.6f;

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

        private Component _outlineComponent;
        private MethodInfo _outlineToggleMethod;
        private Canvas _overlayCanvas;
        private Image _fadeImage;
        private GameObject _promptRoot;
        private Text _promptLabel;
        private AudioClip _proceduralClickClip;

        private bool _isHovered;
        private bool _isTransitioning;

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

            ResolveOutlineHighlighter();
            CreateOverlayUI();
            SetOutlineVisible(false);
            SetPromptVisible(false);
        }

        private void OnDisable()
        {
            SetOutlineVisible(false);
            SetPromptVisible(false);
            _isHovered = false;
        }

        private void OnDestroy()
        {
            if (_proceduralClickClip != null)
            {
                Destroy(_proceduralClickClip);
            }
        }

        private void Update()
        {
            if (_isTransitioning)
            {
                return;
            }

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
                SetOutlineVisible(_isHovered);
                SetPromptVisible(_isHovered);
            }

            if (_isHovered && WasLeftMousePressed())
            {
                BeginGameTransition();
            }
        }

        /// <summary>
        /// Точка входа в переход из Главного меню в основную сцену.
        /// Запускает экран-заставку с письмом (PrologueLoadingOverlay) и фоновую загрузку SampleScene.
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
            SetPromptVisible(false);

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
                prologueOverlay.BeginPrologue(gameplaySceneName);
                return;
            }

            StartCoroutine(FadeAndLoadSceneRoutine());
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
                    return;
                }
            }
        }

        private void SetOutlineVisible(bool visible)
        {
            if (_outlineComponent != null && _outlineToggleMethod != null)
            {
                _outlineToggleMethod.Invoke(_outlineComponent, new object[] { visible });
            }
        }

        private void SetPromptVisible(bool visible)
        {
            if (_promptRoot != null && _promptRoot.activeSelf != visible)
            {
                _promptRoot.SetActive(visible);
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
            _overlayCanvas.sortingOrder = 9998;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            // Минималистичная диегетическая подсказка под прицелом при наведении
            _promptRoot = new GameObject("HoverPrompt");
            _promptRoot.transform.SetParent(canvasGo.transform, false);
            RectTransform prt = _promptRoot.AddComponent<RectTransform>();
            prt.anchorMin = new Vector2(0.5f, 0.5f);
            prt.anchorMax = new Vector2(0.5f, 0.5f);
            prt.pivot = new Vector2(0.5f, 0.5f);
            prt.anchoredPosition = new Vector2(0f, -64f);
            prt.sizeDelta = new Vector2(360f, 44f);

            _promptLabel = _promptRoot.AddComponent<Text>();
            _promptLabel.text = hoverPromptText;
            _promptLabel.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _promptLabel.fontSize = 24;
            _promptLabel.fontStyle = FontStyle.Normal;
            _promptLabel.alignment = TextAnchor.MiddleCenter;
            _promptLabel.color = new Color(0.95f, 0.89f, 0.74f, 0.94f);
            _promptLabel.raycastTarget = false;

            Shadow shadow = _promptRoot.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
            shadow.effectDistance = new Vector2(1.5f, -1.5f);
            _promptRoot.SetActive(false);

            // Чёрная шторка перехода (при старте строго alpha = 0, raycastTarget = false и выключена)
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
