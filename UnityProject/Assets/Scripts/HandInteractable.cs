using System.Collections.Generic;
using UnityEngine;

namespace LastSignal
{
    public enum InteractionHand { Right = 0, Left = 1 }

    /// <summary>
    /// Универсальная IK-точка взаимодействия рукой с любым объектом (кнопка, тумблер, кружка, ящик стола...).
    /// Кладётся на объект; в дочерний Transform <see cref="grip"/> ставится поза кисти
    /// (forward = направление пальцев, up = тыльная сторона ладони — та же конвенция, что у SimpleHandIK).
    ///
    /// Хореография: дотягивание по дуге к pre-grasp точке (отступ вдоль -approachAxis) → мягкий подвод к контакту
    /// → удержание (рука следует за grip, если объект двигается) → отвод назад по approachAxis и отпускание.
    /// BookHandsIKController подхватывает активное взаимодействие автоматически (ниже приоритетом, чем книга/карандаш/письмо/радио).
    ///
    /// Вызов из игрового кода:  interactable.Begin();  ...  interactable.End();
    /// или одноразовое касание:  interactable.Tap();
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandInteractable : MonoBehaviour
    {
        private static readonly List<HandInteractable> Active = new List<HandInteractable>();

        [Header("Хват")]
        public InteractionHand hand = InteractionHand.Right;
        [Tooltip("Целевая поза кисти. Если пусто — используется transform объекта.")]
        public Transform grip;
        public HandPose fingerPose = HandPose.PlugPinch;
        [Tooltip("Ограничить выворот запястья (рекомендуется для мелких предметов).")]
        public bool clampWrist = true;

        [Header("Подход")]
        [Tooltip("Отступ pre-grasp точки от контакта вдоль -forward грипа (м).")]
        [Range(0f, 0.15f)] public float approachDistance = 0.05f;
        [Tooltip("Высота дуги при дотягивании (м).")]
        [Range(0f, 0.15f)] public float arcHeight = 0.04f;
        [Min(0.05f)] public float reachDuration = 0.42f;
        [Min(0.02f)] public float contactDuration = 0.16f;
        [Min(0.05f)] public float retractDuration = 0.28f;

        [Header("Касание (Tap)")]
        [Min(0f)] public float tapHoldTime = 0.12f;

        public enum Stage { Idle, Reaching, Contact, Holding, Retracting }

        public Stage CurrentStage { get; private set; } = Stage.Idle;
        /// <summary>True, когда пальцы касаются объекта (можно запускать звук/нажатие).</summary>
        public bool IsInContact => CurrentStage == Stage.Holding;
        public Transform GripOrSelf => grip != null ? grip : transform;

        public event System.Action Contacted;
        public event System.Action Released;

        private float _stageTimer;
        private bool _wantHold;
        private float _tapTimer = -1f;
        private Vector3 _fromPos;
        private Quaternion _fromRot;
        private Transform _target;

        public static HandInteractable GetActive(InteractionHand h)
        {
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                if (Active[i] == null) { Active.RemoveAt(i); continue; }
                if (Active[i].hand == h) return Active[i];
            }
            return null;
        }

        public void Begin()
        {
            _wantHold = true;
            _tapTimer = -1f;
            if (!Active.Contains(this)) Active.Add(this);
            if (CurrentStage == Stage.Idle || CurrentStage == Stage.Retracting)
            {
                SetStage(Stage.Reaching);
                _started = false;
            }
        }

        public void End()
        {
            _wantHold = false;
            _tapTimer = -1f;
        }

        public void Tap()
        {
            Begin();
            _tapTimer = tapHoldTime;
        }

        private bool _started;

        /// <summary>
        /// Вызывается контроллером рук каждый кадр, пока это взаимодействие активно.
        /// Возвращает false, когда отпускание завершено и рука свободна.
        /// </summary>
        public bool Drive(SimpleHandIK ik, Transform proxy, float dt)
        {
            if (ik == null || proxy == null) return false;
            _target = proxy;
            Transform g = GripOrSelf;

            if (!_started)
            {
                _started = true;
                _fromPos = ik.hand != null ? ik.hand.position : g.position;
                _fromRot = ik.hand != null ? Quaternion.LookRotation(ik.hand.up, ik.hand.forward) : g.rotation;
            }

            _stageTimer += dt;
            Vector3 approachPos = g.position - g.forward * approachDistance;

            switch (CurrentStage)
            {
                case Stage.Reaching:
                {
                    float p = Smoother(_stageTimer / reachDuration);
                    Vector3 ctrl = Vector3.Lerp(_fromPos, approachPos, 0.5f) + Vector3.up * arcHeight;
                    proxy.position = Bezier(_fromPos, ctrl, approachPos, p);
                    proxy.rotation = Quaternion.Slerp(_fromRot, g.rotation, Smoother(Mathf.Clamp01(p * 1.25f)));
                    if (_stageTimer >= reachDuration) SetStage(Stage.Contact);
                    break;
                }
                case Stage.Contact:
                {
                    float p = Smoother(_stageTimer / contactDuration);
                    proxy.position = Vector3.Lerp(approachPos, g.position, p);
                    proxy.rotation = g.rotation;
                    if (_stageTimer >= contactDuration)
                    {
                        SetStage(Stage.Holding);
                        Contacted?.Invoke();
                    }
                    break;
                }
                case Stage.Holding:
                {
                    proxy.position = g.position;
                    proxy.rotation = g.rotation;
                    if (_tapTimer >= 0f)
                    {
                        _tapTimer -= dt;
                        if (_tapTimer <= 0f) _wantHold = false;
                    }
                    if (!_wantHold)
                    {
                        _fromPos = proxy.position;
                        _fromRot = proxy.rotation;
                        SetStage(Stage.Retracting);
                        Released?.Invoke();
                    }
                    break;
                }
                case Stage.Retracting:
                {
                    float p = Smoother(_stageTimer / retractDuration);
                    Vector3 back = _fromPos - g.forward * (approachDistance * 1.4f) + Vector3.up * (arcHeight * 0.5f);
                    proxy.position = Vector3.Lerp(_fromPos, back, p);
                    proxy.rotation = _fromRot;
                    if (_stageTimer >= retractDuration)
                    {
                        SetStage(Stage.Idle);
                        Active.Remove(this);
                        return false;
                    }
                    break;
                }
                default:
                    Active.Remove(this);
                    return false;
            }
            return true;
        }

        /// <summary>Вес IK: полный во время подхода/удержания, плавно спадает при отводе руки.</summary>
        public float DesiredWeight
        {
            get
            {
                if (CurrentStage == Stage.Retracting)
                    return 1f - Smoother(_stageTimer / Mathf.Max(0.05f, retractDuration));
                return CurrentStage == Stage.Idle ? 0f : 1f;
            }
        }

        /// <summary>Пальцы сжимаются только у контакта, во время подхода кисть раскрыта.</summary>
        public bool FingersClosed => CurrentStage == Stage.Contact || CurrentStage == Stage.Holding;

        private void SetStage(Stage s)
        {
            CurrentStage = s;
            _stageTimer = 0f;
        }

        private void OnDisable()
        {
            Active.Remove(this);
            CurrentStage = Stage.Idle;
        }

        private void OnDrawGizmosSelected()
        {
            Transform g = GripOrSelf;
            Gizmos.color = Color.cyan;
            Gizmos.DrawWireSphere(g.position, 0.012f);
            Vector3 a = g.position - g.forward * approachDistance;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(a, g.position);
            Gizmos.DrawWireSphere(a, 0.008f);
            Gizmos.color = Color.green;
            Gizmos.DrawLine(g.position, g.position + g.up * 0.03f);
        }

        private static float Smoother(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * t * (t * (t * 6f - 15f) + 10f);
        }

        private static Vector3 Bezier(Vector3 a, Vector3 b, Vector3 c, float t)
        {
            float i = 1f - t;
            return i * i * a + 2f * i * t * b + t * t * c;
        }
    }
}
