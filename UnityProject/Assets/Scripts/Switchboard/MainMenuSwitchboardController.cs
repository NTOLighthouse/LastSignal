using UnityEngine;

namespace LastSignal.SwitchboardSystem
{
    /// <summary>
    /// В сцене Главного меню держит все 10 сигнальных ламп коммутатора строго выключенными.
    /// Шнуры и порты остаются полностью интерактивными ради тактильности, но сцену не переключают.
    /// </summary>
    public sealed class MainMenuSwitchboardController : MonoBehaviour
    {
        [Header("Ссылки (заполняются автоматически)")]
        [SerializeField] private SwitchboardInteractor interactor;

        private PortIndicator[] _indicators;

        private void Awake()
        {
            if (interactor == null)
            {
                interactor = GetComponent<SwitchboardInteractor>();
                if (interactor == null)
                {
                    interactor = FindAnyObjectByType<SwitchboardInteractor>();
                }
            }
        }

        private void OnEnable()
        {
            if (interactor != null)
            {
                interactor.OnPortConnected += HandlePortChanged;
                interactor.OnPortDisconnected += HandlePortChanged;
            }
        }

        private void OnDisable()
        {
            if (interactor != null)
            {
                interactor.OnPortConnected -= HandlePortChanged;
                interactor.OnPortDisconnected -= HandlePortChanged;
            }
        }

        private void Start()
        {
            TurnOffAllIndicators();
        }

        private void HandlePortChanged(int _)
        {
            TurnOffAllIndicators();
        }

        private void TurnOffAllIndicators()
        {
            if (_indicators == null || _indicators.Length == 0)
            {
                _indicators = FindObjectsByType<PortIndicator>(FindObjectsInactive.Include);
            }

            for (int i = 0; i < _indicators.Length; i++)
            {
                if (_indicators[i] != null)
                {
                    _indicators[i].SetState(IndicatorState.Off);
                }
            }
        }
    }
}
