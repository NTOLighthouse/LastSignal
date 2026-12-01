using System.Collections.Generic;
using LastSignal.StoryCore;
using LastSignal.SwitchboardSystem;
using UnityEngine;

namespace LastSignal
{
    /// <summary>
    /// Monolithic coordinator for Left and Right SimpleHandIK, Torso Lean, and ProceduralFingerGrip:
    /// - Keeps Idle animation, Switchboard Plugs, and base Book holding intact.
    /// - Radio: static radioKnobGrip with bounded [-25, +25] deg wrist rock (zero 360 deg flip).
    /// - Pencil: right hand takes pencil EVEN while left hand holds open book, using clean PencilPresetGrip.
    /// - Page Turn: frame-synced directly to LogbookSpreadController.TurnProgress01 along a compact lower-third arc (+2.8cm clearance).
    /// - Letter: cleanly drives two hands with left hand releasing before VertHinge folds.
    /// Runs LateUpdate at order 10 (strictly BEFORE SimpleHandIK at 20 and ProceduralFingerGrip at 30).
    /// </summary>
    [DefaultExecutionOrder(10)]
    public sealed class BookHandsIKController : MonoBehaviour
    {
        [Header("IK рук")]
        public SimpleHandIK leftHandIK;
        public SimpleHandIK rightHandIK;

        [Header("Процедурный хват пальцев (не используется для книги!)")]
        public ProceduralFingerGrip leftFingers;
        public ProceduralFingerGrip rightFingers;

        [Header("Привставание и наклон корпуса за дальними объектами (синхронно с камерой)")]
        public Transform torsoRoot;
        [Range(0f, 0.12f)] public float maxLeanDist = 0.095f;
        [Range(0f, 0.05f)] public float maxStandUpLiftY = 0.035f;
        [Range(0f, 10f)] public float maxLeanForwardAngle = 3.0f;
        [Range(0.05f, 0.55f)] public float leanSmoothTime = 0.30f;
        [HideInInspector] public float leanSpeed = 6.5f;

        [Header("Ссылки на книгу")]
        public BookInspectController bookInspectController;
        public LogbookSpreadController spreadController;

        [Header("Точки хвата на книге (дочерние к Logbook_Root.001)")]
        public Transform leftHandGrip;
        public Transform rightHandGrip;

        [Header("Плавность переходов IK")]
        [Min(0.5f)] public float pickUpBlendSpeed = 6.5f;
        [Min(0.05f)] public float putDownFollowDuration = 0.52f;
        [Min(0.5f)] public float putDownBlendSpeed = 4.5f;

        [Header("Компактное перелистывание страницы (нижняя треть, синхронно с листом)")]
        [Tooltip("Локальный X на книге для нижней трети страницы (не перекрывает текст по центру).")]
        public float pageTurnLowerThirdX = -0.078f;
        [Tooltip("Правый край старта/финиша дуги (локальный Y книги).")]
        public float pageTurnRightY = 0.145f;
        [Tooltip("Левый предел хода руки (~68% ширины разворота, чуть левее корешка).")]
        public float pageTurnLeftLimitY = -0.055f;
        [Tooltip("Отступ перед плоскостью листа к камере (+2.8 см), чтобы кисть не резала бумагу.")]
        [Range(0.015f, 0.05f)] public float pageTurnClearanceZ = 0.028f;
        [Tooltip("Высота дуги листа над книгой.")]
        [Range(0.03f, 0.12f)] public float pageTurnArcLiftZ = 0.068f;
        [Min(0.05f)] public float pageTurnReturnDuration = 0.20f;

        [Header("Штекеры коммутатора")]
        public SwitchboardInteractor switchboardInteractor;
        public SwitchboardPlug leftPlug;
        public Transform leftPlugHandGrip;
        public SwitchboardPlug rightPlug;
        public Transform rightPlugHandGrip;
        [Min(0.5f)] public float plugGrabBlendSpeed = 7.5f;
        [Min(0.5f)] public float plugReleaseBlendSpeed = 6.5f;
        public float plugFistBackOffset = 0.082f;
        public float plugFistDorsalOffset = 0.006f;

        [Header("Радио (крутилка настройки волны, ограниченный наклон кисти)")]
        public RadioTunerController radioTuner;
        public Transform radioKnobGrip;
        [Range(5f, 25f)] public float radioMaxWristRockDeg = 20f;

        [Header("Карандаш (анимация записи)")]
        public LogbookPencilAnimator pencilAnimator;
        public Transform pencilGrip;

        [Tooltip("Расстояние от острия до точки щепоти (где карандаш зажат пальцами), м.")]
        [Range(0.015f, 0.06f)] public float pencilPinchFromTip = 0.032f;
        [Tooltip("Насколько карандаш приподнят над «перепонкой» большого/указательного пальцев (к тылу ладони), м.")]
        [Range(0f, 0.04f)] public float pencilWebLift = 0.02f;

        [Header("Удержание предметов (захват → перенос → отпускание)")]
        [Tooltip("Кисть считается обхватившей предмет, если ближе этого расстояния к точке хвата.")]
        [Range(0.005f, 0.05f)] public float graspDistance = 0.018f;
        [Tooltip("Пальцы начинают смыкаться, когда кисть ближе этого расстояния.")]
        [Range(0.02f, 0.2f)] public float fingerCloseDistance = 0.07f;
        [Tooltip("Сколько рука сопровождает штекер в гнездо/на место после отпускания кнопки.")]
        [Range(0f, 0.8f)] public float plugPlaceAccompanyTime = 0.34f;

        [Header("Интерактивное письмо")]
        public LetterInteraction letterInteraction;

        private HandHeldItemSolver _itemSolver;
        private HandSurfaceGuard _surfaceGuard;

        /// <summary>Коллайдер предмета, который рука сейчас берёт/держит — он не препятствие для неё.</summary>
        private bool IsHeldOrGraspedCollider(Collider c)
        {
            if (c == null) return false;
            Transform t = c.transform;
            if (leftPlug != null && _leftPlugHold.stage != PlugHoldStage.None && t.IsChildOf(leftPlug.transform)) return true;
            if (rightPlug != null && _rightPlugHold.stage != PlugHoldStage.None && t.IsChildOf(rightPlug.transform)) return true;
            if (letterInteraction != null && letterInteraction.IsActive && t.IsChildOf(letterInteraction.transform)) return true;
            if (bookInspectController != null && (bookInspectController.IsInspecting || _isPuttingDown || IsBookReachPending)
                && t.IsChildOf(bookInspectController.transform)) return true;
            if (radioTuner != null && radioTuner.IsTurningOrHolding && t.IsChildOf(radioTuner.transform)
                && (radioTuner.TuningKnob == null || t.IsChildOf(radioTuner.TuningKnob))) return true;
            if (_rightInteractable != null && t.IsChildOf(_rightInteractable.transform)) return true;
            if (_leftInteractable != null && t.IsChildOf(_leftInteractable.transform)) return true;
            return false;
        }

        /// <summary>
        /// Кисть дошла до точки хвата. Проверяем по сходимости IK (виртуальный таргет), а не по фактической кости:
        /// охранник поверхностей может отодвинуть пальцы на несколько мм от гнезда/стакана — это не должно блокировать захват.
        /// </summary>
        private bool IsAtGrip(SimpleHandIK ik, float tolerance)
        {
            if (ik == null || ik.hand == null || ik.target == null) return false;
            if (ik.SmoothedWeight <= 0.9f) return false;
            return Vector3.Distance(ik.SmoothedTargetPosition, ik.target.position) <= tolerance
                && Vector3.Distance(ik.hand.position, ik.target.position) <= tolerance + 0.06f;
        }

        /// <summary>При письме кисть, касаясь бумаги, поворачивается вокруг острия — карандаш не отрывается от строки.</summary>
        private Vector3? SurfacePivotFor(InteractionHand side)
        {
            if (side != InteractionHand.Right || pencilAnimator == null) return null;
            if (pencilAnimator.Phase != LogbookPencilAnimator.WritingPhase.Writing) return null;
            return pencilAnimator.transform.TransformPoint(pencilAnimator.LocalTipOffset);
        }
        private Transform _pencilHandProxy;
        private bool _penInHandReady;
        private Vector3 _penInHandPos;
        private Quaternion _penInHandRot = Quaternion.identity;

        private enum PlugHoldStage { None, Reaching, Holding, Placing }
        private sealed class PlugHoldState
        {
            public PlugHoldStage stage;
            public Vector3 pinPos;
            public Quaternion pinRot = Quaternion.identity;
            public float timer;
            public bool hasGraspLocal;
            public Vector3 graspLocalPos;
            public Quaternion graspLocalRot = Quaternion.identity;
        }
        private readonly PlugHoldState _leftPlugHold = new PlugHoldState();
        private readonly PlugHoldState _rightPlugHold = new PlugHoldState();
        private HandInteractable _rightInteractable;
        private HandInteractable _leftInteractable;
        private Transform _rightInteractProxy;
        private Transform _leftInteractProxy;

        // Torso rest state & unified body lean offset (shared synchronously with CameraHandFollow!)
        private Vector3 _restTorsoLocalPos;
        private Quaternion _restTorsoLocalRot;
        private Vector3 _currentBodyOffset;
        private Vector3 _bodyOffsetVelocity;
        private Vector3 _leftShoulderInTorso;
        private Vector3 _rightShoulderInTorso;
        private float _leftArmTotalLen = 0.525f;
        private float _rightArmTotalLen = 0.525f;
        private bool _torsoCaptured;

        // Left hand desk-edge rest anchor (prevents idle left hand from pushing into switchboard while leaning right!)
        private Transform _leftDeskSupportTarget;
        private Vector3 _leftDeskRestWorldPos;
        private Quaternion _leftDeskRestWorldRot = Quaternion.identity;
        private bool _leftDeskRestCaptured;
        private bool _leftIsDeskSupporting;

        // Radio grip base rotation (static parent, bounded rock)
        private Quaternion _radioGripBaseLocalRot;
        private bool _radioGripCaptured;
        private float _radioRockCurrentDeg;

        private Transform _rightProxyTarget;
        private Transform _leftPlugProxyTarget;
        private Transform _rightPlugProxyTarget;
        private bool _wasInspecting;
        private float _putDownTimer;
        private bool _isPuttingDown;

        // Page turn smooth return tracking
        private bool _wasTurningPage;
        private float _pageTurnReturnTimer;
        private Vector3 _pageTurnLeavePos;
        private Quaternion _pageTurnLeaveRot;

        private bool _leftUsingPlug;
        private bool _rightUsingPlug;

        public float RightHandWeight => rightHandIK != null ? rightHandIK.SmoothedWeight : 0f;
        public float LeftHandWeight => leftHandIK != null ? leftHandIK.SmoothedWeight : 0f;
        public Vector3 CurrentBodyWorldOffset => _currentBodyOffset;
        public bool IsReadingLetter => letterInteraction != null && letterInteraction.IsReading;

        public bool IsRightHandTouchingGrip(Transform expectedGrip, float maxDistMeters = 0.045f)
        {
            if (rightHandIK == null || rightHandIK.hand == null || expectedGrip == null)
            {
                return false;
            }
            if (rightHandIK.SmoothedWeight < 0.72f)
            {
                return false;
            }
            return Vector3.Distance(rightHandIK.hand.position, expectedGrip.position) <= maxDistMeters;
        }

        /// <summary>
        /// Supplies the active hand reach target for CameraHandFollow (additive camera eye-look).
        /// Ignores left desk-support anchor so camera tracks the active reaching hand.
        /// </summary>
        public bool TryGetActiveReachTarget(out Vector3 worldTargetPos, out float activeWeight, out float sideSign, out bool isReadingBook)
        {
            worldTargetPos = Vector3.zero;
            activeWeight = 0f;
            sideSign = 0f;
            isReadingBook = bookInspectController != null && bookInspectController.IsInspecting;

            float lw = (leftHandIK != null && !_leftIsDeskSupporting) ? leftHandIK.SmoothedWeight : 0f;
            float rw = (rightHandIK != null && !_rightIsDeskSupporting) ? rightHandIK.SmoothedWeight : 0f;

            if (rw > 0.1f && rw >= lw)
            {
                worldTargetPos = rightHandIK.SmoothedTargetPosition;
                activeWeight = rw;
                sideSign = 1f;
                return true;
            }
            if (lw > 0.1f)
            {
                worldTargetPos = leftHandIK.SmoothedTargetPosition;
                activeWeight = lw;
                sideSign = -1f;
                return true;
            }
            return false;
        }

        private void Awake()
        {
            ResolveReferences();
            CaptureTorsoRestPose();
            CaptureRadioGripBase();
            EnsureRightProxyTarget();
            EnsurePlugProxyTargets();
            EnsureLeftDeskSupportTarget();
            EnsurePencilHandProxy();
            _itemSolver = GetComponent<HandHeldItemSolver>();
            if (_itemSolver == null) _itemSolver = gameObject.AddComponent<HandHeldItemSolver>();
            _itemSolver.SetHands(leftHandIK != null ? leftHandIK.hand : null, rightHandIK != null ? rightHandIK.hand : null);
            _surfaceGuard = GetComponent<HandSurfaceGuard>();
            if (_surfaceGuard == null)
            {
                _surfaceGuard = gameObject.AddComponent<HandSurfaceGuard>();
                _surfaceGuard.leftHand = leftHandIK;
                _surfaceGuard.rightHand = rightHandIK;
                _surfaceGuard.AutoDetect();
            }
            _surfaceGuard.pivotProvider = SurfacePivotFor;
            _surfaceGuard.isHeldItem = IsHeldOrGraspedCollider;
            if (pencilAnimator != null) pencilAnimator.GraspReady = IsPencilGrasped;
            if (bookInspectController != null)
            {
                // Книга не взлетает сама: сначала обе руки берут её со стола, потом она поднимается.
                bookInspectController.OnBeforePickUp = BeginBookReach;
                bookInspectController.OnPickUpCancelled += CancelBookReach;
            }
            _subscribersPage = FindAnyObjectByType<LogbookSubscribersPage>();
            if (_subscribersPage != null) _subscribersPage.OnRowPressedWorld += HandleSubscriberRowPressed;
            ResetHandWeightsToIdle();
        }

        private void Start()
        {
            CaptureTorsoRestPose();
            CaptureRadioGripBase();
            CaptureLeftDeskRestPose();
            ResetHandWeightsToIdle();
        }

        private void ResetHandWeightsToIdle()
        {
            if (leftHandIK != null)
            {
                leftHandIK.ResetImmediate();
            }
            if (rightHandIK != null)
            {
                rightHandIK.ResetImmediate();
            }
            if (leftFingers != null)
            {
                leftFingers.ResetAnglesImmediate();
            }
            if (rightFingers != null)
            {
                rightFingers.ResetAnglesImmediate();
            }
            if (_torsoCaptured && torsoRoot != null)
            {
                torsoRoot.localPosition = _restTorsoLocalPos;
                torsoRoot.localRotation = _restTorsoLocalRot;
            }

            _currentBodyOffset = Vector3.zero;
            _bodyOffsetVelocity = Vector3.zero;
            _leftIsDeskSupporting = false;
            if (_radioGripCaptured && radioKnobGrip != null)
            {
                radioKnobGrip.localRotation = _radioGripBaseLocalRot;
            }

            _radioRockCurrentDeg = 0f;
            _wasInspecting = false;
            _isPuttingDown = false;
            _putDownTimer = 0f;
            _wasTurningPage = false;
            _pageTurnReturnTimer = 0f;
            _leftUsingPlug = false;
            _rightUsingPlug = false;
        }

        private void OnDestroy()
        {
            if (_rightProxyTarget != null) Destroy(_rightProxyTarget.gameObject);
            if (_leftPlugProxyTarget != null) Destroy(_leftPlugProxyTarget.gameObject);
            if (_rightPlugProxyTarget != null) Destroy(_rightPlugProxyTarget.gameObject);
            if (_leftDeskSupportTarget != null) Destroy(_leftDeskSupportTarget.gameObject);
            if (_rightDeskSupportTarget != null) Destroy(_rightDeskSupportTarget.gameObject);
            if (_pencilHandProxy != null) Destroy(_pencilHandProxy.gameObject);
            if (_rightInteractProxy != null) Destroy(_rightInteractProxy.gameObject);
            if (_leftInteractProxy != null) Destroy(_leftInteractProxy.gameObject);
            if (bookInspectController != null)
            {
                if (bookInspectController.OnBeforePickUp == (System.Func<System.Action, bool>)BeginBookReach)
                    bookInspectController.OnBeforePickUp = null;
                bookInspectController.OnPickUpCancelled -= CancelBookReach;
            }
            if (_subscribersPage != null) _subscribersPage.OnRowPressedWorld -= HandleSubscriberRowPressed;
        }

        private void Update()
        {
            if (leftHandIK == null && rightHandIK == null)
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            bool pencilWriting = pencilAnimator != null && pencilAnimator.IsWriting;

            // Плотное слежение включают только ветки, где кисть реально держит предмет (ниже).
            ResetPerFrameIKFlags(leftHandIK);
            ResetPerFrameIKFlags(rightHandIK);
            _plugBranchActive = false;
            _rightIsDeskSupporting = false;

            // Enable subtle living hand breathing when holding the open book or reading the letter
            bool breatheHold = (bookInspectController != null && bookInspectController.IsInspecting) || IsReadingLetter;
            if (leftHandIK != null) leftHandIK.enableHandBreathing = breatheHold;
            if (rightHandIK != null) rightHandIK.enableHandBreathing = breatheHold && !pencilWriting;

            // Smoothly return radio grip rock angle to 0 when not turning radio
            bool radioActive = radioTuner != null && radioTuner.IsTurningOrHolding && radioKnobGrip != null;
            if (!radioActive && _radioGripCaptured && radioKnobGrip != null && Mathf.Abs(_radioRockCurrentDeg) > 0.05f)
            {
                _radioRockCurrentDeg = Mathf.MoveTowards(_radioRockCurrentDeg, 0f, dt * 120f);
                ApplyRadioGripRock(_radioRockCurrentDeg);
            }

            // --- 1. BOOK (+ PENCIL OVERRIDE FOR RIGHT HAND WHILE HOLDING BOOK!) ---
            bool inspecting = bookInspectController != null && bookInspectController.IsInspecting;
            if (inspecting && !_wasInspecting)
            {
                _isPuttingDown = false;
                _putDownTimer = 0f;
                _wasTurningPage = false;
                _pageTurnReturnTimer = 0f;
                SyncRightProxyToGrip();
            }
            else if (!inspecting && _wasInspecting)
            {
                _isPuttingDown = true;
                _putDownTimer = putDownFollowDuration;
                _wasTurningPage = false;
                _pageTurnReturnTimer = 0f;
                SyncRightProxyToGrip();
            }
            _wasInspecting = inspecting;

            // Пока книга ещё едет на стол — руки её держат (а не бросают на полпути).
            if (bookInspectController != null)
            {
                Vector3 bp = bookInspectController.transform.position;
                bool bookMoving = (bp - _lastBookPos).sqrMagnitude > 0.0004f * 0.0004f;
                _lastBookPos = bp;
                if (_isPuttingDown && bookMoving) _putDownTimer = Mathf.Max(_putDownTimer, 0.1f);
            }

            bool reachingBook = IsBookReachPending && !inspecting;
            bool bookActive = inspecting || _isPuttingDown || reachingBook;
            // Книга в руках — это предмет, а не опора: руки держат её снизу, и это не «проход сквозь».
            if (_surfaceGuard != null) _surfaceGuard.ignoreBookSurfaces = inspecting || _isPuttingDown;
            if (reachingBook)
            {
                _isPuttingDown = false;
                SyncRightProxyToGrip();
            }
            if (bookActive)
            {
                _leftUsingPlug = false;
                _rightUsingPlug = false;
                _leftIsDeskSupporting = false;
                UpdateBookGrips();
                if (leftHandIK != null) leftHandIK.reachBoost = reachingBook;
                if (rightHandIK != null) rightHandIK.reachBoost = reachingBook;
                if (leftFingers != null)
                {
                    leftFingers.SetPose(GraspPose(leftHandIK, leftHandGrip, HandPose.BookHold));
                    SetBookFingerContact(leftFingers, false);
                }

                // Left hand ALWAYS holds book left edge cleanly
                if (leftHandIK != null)
                {
                    leftHandIK.clampWristRotation = false;
                    if (leftHandGrip != null) leftHandIK.target = leftHandGrip;
                }

                float bookTargetWeight;
                float bookSpeed;
                if (inspecting || reachingBook)
                {
                    bookTargetWeight = 1f;
                    bookSpeed = pickUpBlendSpeed;
                }
                else
                {
                    _putDownTimer -= dt;
                    if (_putDownTimer > 0f)
                    {
                        bookTargetWeight = 1f;
                        bookSpeed = pickUpBlendSpeed;
                    }
                    else
                    {
                        bookTargetWeight = 0f;
                        bookSpeed = putDownBlendSpeed;
                        bool leftIdle = leftHandIK == null || leftHandIK.SmoothedWeight <= 0.01f;
                        bool rightIdle = rightHandIK == null || rightHandIK.SmoothedWeight <= 0.01f;
                        if (leftIdle && rightIdle)
                        {
                            _isPuttingDown = false;
                        }
                    }
                }

                if (leftHandIK != null)
                {
                    leftHandIK.weight = bookTargetWeight;
                    // Книга в руке: кисть идёт за обрезом книги без запаздывания.
                    leftHandIK.tightTracking = bookTargetWeight > 0.5f && !reachingBook && leftHandIK.SmoothedWeight > 0.8f;
                }

                // Right hand: if pencil is writing, right hand grabs pencilGrip with clean preset!
                // Otherwise, right hand holds book edge OR follows synchronized compact page-turn arc.
                if (rightHandIK != null)
                {
                    if (pencilWriting)
                    {
                        _wasTurningPage = false;
                        _pageTurnReturnTimer = 0f;
                        DrivePencilHand();
                    }
                    else
                    {
                        if (rightFingers != null)
                        {
                            bool tapping = _tapTimer >= 0f;
                            bool turning = spreadController != null && spreadController.IsTurningPage;
                            HandPose rp = tapping ? (_tapTimer > 0.04f && _tapTimer < 0.46f ? HandPose.Point : HandPose.BookHold)
                                : turning ? HandPose.Idle
                                : GraspPose(rightHandIK, rightHandGrip, HandPose.BookHold);
                            rightFingers.SetPose(rp);
                            SetBookFingerContact(rightFingers, rp == HandPose.Point);
                        }
                        rightHandIK.clampWristRotation = false;
                        UpdateBookRightHandProxy(inspecting, dt);
                        if (_rightProxyTarget != null) rightHandIK.target = _rightProxyTarget;
                        rightHandIK.weight = bookTargetWeight;
                        rightHandIK.tightTracking = bookTargetWeight > 0.5f && !reachingBook && rightHandIK.SmoothedWeight > 0.8f;
                    }
                }
                TickBookReach(dt);
                return;
            }

            // --- 2. PENCIL WRITING WHEN BOOK IS CLOSED ON DESK (RIGHT HAND) ---
            if (pencilWriting)
            {
                _leftUsingPlug = false;
                _rightUsingPlug = false;

                if (rightHandIK != null)
                {
                    DrivePencilHand();
                }

                UpdateIdleLeftHandOrDeskSupport(dt);
                return;
            }

            // --- 3. INTERACTIVE LETTER (TWO HANDS) ---
            if (letterInteraction != null && letterInteraction.IsActive)
            {
                _leftUsingPlug = false;
                _rightUsingPlug = false;

                if (rightHandIK != null)
                {
                    if (letterInteraction.WantsRightHand && letterInteraction.RightGrip != null)
                    {
                        rightHandIK.target = letterInteraction.RightGrip;
                        rightHandIK.clampWristRotation = true;
                        rightHandIK.weight = 1f;
                        rightHandIK.tightTracking = rightHandIK.SmoothedWeight > 0.8f;
                        if (rightFingers != null) rightFingers.SetPose(GraspPose(rightHandIK, letterInteraction.RightGrip, HandPose.LetterPinch));
                    }
                    else
                    {
                        ReleaseHandSmooth(rightHandIK, rightFingers, dt);
                    }
                }

                if (leftHandIK != null)
                {
                    if (letterInteraction.WantsLeftHand && letterInteraction.LeftGrip != null)
                    {
                        _leftIsDeskSupporting = false;
                        leftHandIK.target = letterInteraction.LeftGrip;
                        leftHandIK.clampWristRotation = true;
                        leftHandIK.weight = 1f;
                        leftHandIK.tightTracking = leftHandIK.SmoothedWeight > 0.8f;
                        if (leftFingers != null) leftFingers.SetPose(GraspPose(leftHandIK, letterInteraction.LeftGrip, HandPose.LetterPinch));
                    }
                    else
                    {
                        // Plant left hand on desk edge while leaning right, or smoothly return to pure Idle once seated!
                        UpdateIdleLeftHandOrDeskSupport(dt);
                    }
                }
                return;
            }

            // --- 4. RADIO TUNING KNOB (RIGHT HAND, STATIC GRIP + BOUNDED [-25, +25] WRIST ROCK) ---
            if (radioActive)
            {
                _leftUsingPlug = false;
                _rightUsingPlug = false;

                CaptureRadioGripBase();
                float maxRock = Mathf.Clamp(radioMaxWristRockDeg, 0f, 25f);
                float targetRock = Mathf.Sin(radioTuner.KnobAngleDegrees * Mathf.Deg2Rad) * maxRock;
                _radioRockCurrentDeg = Mathf.Lerp(_radioRockCurrentDeg, targetRock, 1f - Mathf.Exp(-14f * dt));
                ApplyRadioGripRock(_radioRockCurrentDeg);

                if (rightHandIK != null)
                {
                    rightHandIK.target = radioKnobGrip;
                    rightHandIK.clampWristRotation = true;
                    rightHandIK.weight = 1f;
                    rightHandIK.tightTracking = rightHandIK.SmoothedWeight > 0.8f;
                    if (rightFingers != null) rightFingers.SetPose(GraspPose(rightHandIK, radioKnobGrip, HandPose.RadioKnob));
                }

                UpdateIdleLeftHandOrDeskSupport(dt);
                return;
            }

            // --- 5. GENERIC HAND INTERACTABLES (кнопки, тумблеры, предметы на столе) ---
            bool rightBusy = DriveInteractable(InteractionHand.Right, rightHandIK, rightFingers, ref _rightInteractable, ref _rightInteractProxy, dt);
            bool leftBusy = DriveInteractable(InteractionHand.Left, leftHandIK, leftFingers, ref _leftInteractable, ref _leftInteractProxy, dt);
            if (rightBusy || leftBusy)
            {
                _leftUsingPlug = false;
                _rightUsingPlug = false;
                if (!leftBusy) UpdateIdleLeftHandOrDeskSupport(dt);
                if (!rightBusy) UpdateIdleRightHandOrDeskSupport(dt);
                return;
            }

            // --- 6. SWITCHBOARD PLUGS (STRICT LEFT->LEFT, RIGHT->RIGHT) ---
            EnsurePlugProxyTargets();
            _plugBranchActive = true;
            bool leftPlugPicked = leftPlug != null && (leftPlug.IsPickedUp || (switchboardInteractor != null && switchboardInteractor.ActivePlug == leftPlug));
            if (leftPlugPicked || _leftUsingPlug)
            {
                _leftIsDeskSupporting = false;
                UpdatePlugHand(leftHandIK, leftFingers, leftPlug, leftPlugHandGrip, _leftPlugProxyTarget, true, dt, ref _leftUsingPlug);
            }
            else
            {
                _leftPlugHold.stage = PlugHoldStage.None;
                UpdateIdleLeftHandOrDeskSupport(dt);
            }
            UpdatePlugHand(rightHandIK, rightFingers, rightPlug, rightPlugHandGrip, _rightPlugProxyTarget, false, dt, ref _rightUsingPlug);
        }

        private bool _plugBranchActive;

        /// <summary>Флаги слежения действуют один кадр: ветки ниже включают их только там, где кисть реально держит предмет.</summary>
        private static void ResetPerFrameIKFlags(SimpleHandIK h)
        {
            if (h == null) return;
            h.tightTracking = false;
            h.reachBoost = false;
            h.tightPositionSmoothTime = 0.006f;
            h.tightRotationSmoothSpeed = 40f;
        }

        // Правая свободная рука тоже упирается в стол, когда корпус наклоняется к левому предмету
        // (иначе она едет вместе с корпусом и ложится на часы/радио).
        private Transform _rightDeskSupportTarget;
        private Vector3 _rightDeskRestWorldPos;
        private Quaternion _rightDeskRestWorldRot = Quaternion.identity;
        private bool _rightDeskRestCaptured;
        private bool _rightIsDeskSupporting;

        private void UpdateIdleRightHandOrDeskSupport(float dt)
        {
            if (rightHandIK == null) return;
            float leanMag = _currentBodyOffset.magnitude;
            bool leftActive = leftHandIK != null && !_leftIsDeskSupporting
                && (leftHandIK.weight > 0.05f || leftHandIK.SmoothedWeight > 0.05f);

            if (_rightDeskRestCaptured && leftActive && leanMag > 0.012f)
            {
                if (_rightDeskSupportTarget == null)
                {
                    var go = new GameObject("RightDeskSupport_RuntimeTarget");
                    go.hideFlags = HideFlags.DontSave;
                    _rightDeskSupportTarget = go.transform;
                }
                _rightIsDeskSupporting = true;
                _rightDeskSupportTarget.SetPositionAndRotation(_rightDeskRestWorldPos, _rightDeskRestWorldRot);
                rightHandIK.target = _rightDeskSupportTarget;
                rightHandIK.clampWristRotation = true;
                rightHandIK.weight = Mathf.Clamp01((leanMag - 0.006f) / 0.04f);
                if (rightFingers != null) rightFingers.SetPose(HandPose.Idle);
            }
            else
            {
                _rightIsDeskSupporting = false;
                ReleaseHandSmooth(rightHandIK, rightFingers, dt);
            }
        }

        // ================= КНИГА: хват кистью (ладонь и пальцы сзади, большой палец на странице) =================
        // Локальные оси Logbook_Root: X — вдоль страницы (−X к нижнему краю), Y — поперёк разворота (+Y правая страница), Z — нормаль страниц.
        [Header("Хват книги")]
        [Tooltip("Высота хвата вдоль страницы (локальный X книги; отрицательная — ближе к нижнему краю).")]
        public float bookGripAlongPage = -0.058f;
        [Tooltip("Насколько центр ладони заходит внутрь от бокового обреза книги (м).")]
        [Range(0.02f, 0.08f)] public float bookPalmInset = 0.045f;
        private static readonly Vector3 BookHalfExtents = new Vector3(0.1145f, 0.17f, 0.0118f);
        private static readonly Vector3 BookCenter = new Vector3(0f, 0f, 0.0118f);
        private static readonly Vector3 PalmPadLocal = new Vector3(0f, 0.045f, -0.017f); // центр ладони в пространстве кисти
        private bool _bookGripsCaptured;
        private Vector3 _origLeftGripLocalPos, _origRightGripLocalPos;
        private Quaternion _origLeftGripLocalRot, _origRightGripLocalRot;

        /// <summary>
        /// Пока книга лежит — кисти берут её сверху (ладонь на странице у обреза); по мере подъёма хват плавно
        /// переходит в «книга между большим пальцем и ладонью» (ладонь сзади обложки, большой палец на поле страницы).
        /// </summary>
        private void UpdateBookGrips()
        {
            if (bookInspectController == null || leftHandGrip == null || rightHandGrip == null) return;
            Transform book = bookInspectController.transform;
            if (!_bookGripsCaptured)
            {
                _origLeftGripLocalPos = leftHandGrip.localPosition; _origLeftGripLocalRot = leftHandGrip.localRotation;
                _origRightGripLocalPos = rightHandGrip.localPosition; _origRightGripLocalRot = rightHandGrip.localRotation;
                _bookGripsCaptured = true;
            }
            // 0 — книга лежит (хват сверху), 1 — книга поднята и смотрит в лицо (хват сзади).
            float upright = Mathf.InverseLerp(0.85f, 0.35f, Vector3.Dot(book.forward, Vector3.up));
            float t = Smooth01(upright);
            PlaceBookGrip(leftHandIK, leftHandGrip, book, -1f, t);
            PlaceBookGrip(rightHandIK, rightHandGrip, book, +1f, t);
        }

        private void PlaceBookGrip(SimpleHandIK ik, Transform grip, Transform book, float side, float uprightT)
        {
            if (ik == null || grip == null) return;
            Vector3 inward = new Vector3(0f, -side, 0f);
            Vector3 fingers = (inward + Vector3.right * 0.35f).normalized;      // пальцы внутрь и чуть вверх по странице

            // Сзади: тыл ладони от читателя (−Z), ладонь прижата к задней обложке.
            Quaternion backRot = Quaternion.LookRotation(Vector3.back, fingers);
            Vector3 backPalm = new Vector3(bookGripAlongPage, side * (BookHalfExtents.y - bookPalmInset), -0.004f);
            // Пальцы модели в покое изогнуты к ладони: отодвигаем кисть назад так, чтобы ни один кончик
            // не уходил за заднюю обложку внутрь книги (дальше пальцы догнутся ровно до касания обложки).
            float maxTipZ = BookFingerTipsMaxZ(ik, backRot, side);
            float palmZ = (backRot * PalmPadLocal).z;
            backPalm.z = Mathf.Min(backPalm.z, -0.005f - (maxTipZ - palmZ));

            // Книга на столе: ладонь прижата к боковому обрезу (тыл наружу), пальцы вдоль обреза от себя,
            // большой палец сверху на поле страницы. До хвата «сзади» — поворот всего на 90°.
            Quaternion sideRot = Quaternion.LookRotation(new Vector3(0f, side, 0f), Vector3.right);
            Vector3 sidePalm = new Vector3(bookGripAlongPage - 0.02f, side * (BookHalfExtents.y + 0.011f), BookCenter.z + 0.001f);

            // Ладонь огибает обрез: сначала уходит за заднюю обложку снаружи книги, потом заходит внутрь — не сквозь книгу.
            Vector3 corner = new Vector3(bookGripAlongPage - 0.01f, side * (BookHalfExtents.y + 0.011f), -0.006f);
            Vector3 palm = uprightT < 0.5f
                ? Vector3.Lerp(sidePalm, corner, Smooth01(uprightT * 2f))
                : Vector3.Lerp(corner, backPalm, Smooth01((uprightT - 0.5f) * 2f));
            Quaternion handRotLocal = Quaternion.Slerp(sideRot, backRot, uprightT);
            Vector3 handPosLocal = palm - handRotLocal * PalmPadLocal;
            Vector3 worldPos = book.TransformPoint(handPosLocal);
            Quaternion worldRot = book.rotation * ik.TargetRotationFromHand(handRotLocal);
            grip.SetPositionAndRotation(worldPos, worldRot);
        }

        private readonly Vector3[][] _bookTipLocals = new Vector3[2][];

        /// <summary>Наибольшая «глубина» (локальный Z книги) кончиков 4 пальцев в позе BookHold при повороте кисти rot.</summary>
        private float BookFingerTipsMaxZ(SimpleHandIK ik, Quaternion rot, float side)
        {
            int k = side < 0f ? (int)InteractionHand.Left : (int)InteractionHand.Right;
            ProceduralFingerGrip fg = side < 0f ? leftFingers : rightFingers;
            if (_bookTipLocals[k] == null && fg != null)
            {
                var list = new List<Vector3>();
                foreach (FingerSet f in new[] { FingerSet.Index, FingerSet.Middle, FingerSet.Ring, FingerSet.Pinky })
                    if (fg.TrySampleFingertipLocal(HandPose.BookHold, f, out Vector3 tip)) list.Add(tip);
                if (list.Count > 0) _bookTipLocals[k] = list.ToArray();
            }
            if (_bookTipLocals[k] == null) return (rot * PalmPadLocal).z;
            float m = float.MinValue;
            foreach (Vector3 t in _bookTipLocals[k]) m = Mathf.Max(m, (rot * t).z + fingertipPad);
            return m;
        }

        private const float fingertipPad = 0.008f; // толщина подушечки пальца

        /// <summary>Пальцы ложатся на обложку/страницу ровно по поверхности книги (блок книги как коробка).</summary>
        private void SetBookFingerContact(ProceduralFingerGrip fingers, bool pointing)
        {
            if (fingers == null || bookInspectController == null) return;
            Transform book = bookInspectController.transform;
            fingers.contactSdf = p => ProceduralFingerGrip.SdfBoxLocal(book.InverseTransformPoint(p), BookCenter, BookHalfExtents);
            fingers.contactWrap = pointing ? FingerSet.None : FingerSet.All;
        }

        // ================= Выбор абонента в журнале: указательный палец касается строки =================
        private LogbookSubscribersPage _subscribersPage;
        private float _tapTimer = -1f;
        private Vector3 _tapPointLocal;            // точка касания в пространстве книги
        private Vector3 _tapStartPos;
        private Quaternion _tapStartRot;
        private bool _tapTipReady;
        private Vector3 _tapIndexTipLocal;
        private const float TapIn = 0.2f, TapHold = 0.14f, TapOut = 0.24f;

        private void HandleSubscriberRowPressed(Vector3 worldPoint)
        {
            if (bookInspectController == null || !bookInspectController.IsInspecting) return;
            if (pencilAnimator != null && pencilAnimator.IsWriting) return;
            if (spreadController != null && spreadController.IsTurningPage) return;
            _tapPointLocal = bookInspectController.transform.InverseTransformPoint(worldPoint);
            _tapTimer = 0f;
            if (_rightProxyTarget != null)
            {
                _tapStartPos = _rightProxyTarget.position;
                _tapStartRot = _rightProxyTarget.rotation;
            }
        }

        /// <summary>true — правая кисть сейчас выполняет касание строки (прокси уже выставлен).</summary>
        private bool UpdateTapGesture(float dt)
        {
            if (_tapTimer < 0f || _rightProxyTarget == null || rightHandGrip == null || bookInspectController == null) return false;
            if (!_tapTipReady && rightFingers != null)
                _tapTipReady = rightFingers.TrySampleFingertipLocal(HandPose.Point, FingerSet.Index, out _tapIndexTipLocal);
            if (!_tapTipReady) { _tapTimer = -1f; return false; }

            _tapTimer += dt;
            Transform book = bookInspectController.transform;
            Vector3 n = book.forward, upPage = book.right, across = book.up;
            Vector3 point = book.TransformPoint(_tapPointLocal);
            // Палец приходит снизу-справа и касается строки подушечкой под углом ~45°.
            Vector3 fingerDir = (-n * 0.6f + upPage * 0.62f - across * 0.32f).normalized;
            Vector3 dorsal = Vector3.ProjectOnPlane(n * 0.65f + upPage * 0.35f, fingerDir).normalized;
            Quaternion targetRot = Quaternion.LookRotation(fingerDir, dorsal);
            Quaternion handRot = rightHandIK.HandRotationFromTarget(targetRot);
            Vector3 tapPos = point + n * 0.0015f - handRot * _tapIndexTipLocal;
            Vector3 hoverPos = tapPos + n * 0.03f;

            if (_tapTimer < TapIn)
            {
                float u = Smooth01(_tapTimer / TapIn);
                Vector3 ctrl = Vector3.Lerp(_tapStartPos, hoverPos, 0.6f) + n * 0.02f;
                Vector3 p = EvalQuadraticBezier(_tapStartPos, ctrl, Vector3.Lerp(hoverPos, tapPos, u), u);
                _rightProxyTarget.SetPositionAndRotation(p, Quaternion.Slerp(_tapStartRot, targetRot, u));
            }
            else if (_tapTimer < TapIn + TapHold)
            {
                _rightProxyTarget.SetPositionAndRotation(tapPos, targetRot);
            }
            else if (_tapTimer < TapIn + TapHold + TapOut)
            {
                float u = Smooth01((_tapTimer - TapIn - TapHold) / TapOut);
                Vector3 ctrl = Vector3.Lerp(tapPos, rightHandGrip.position, 0.4f) + n * 0.03f;
                _rightProxyTarget.SetPositionAndRotation(EvalQuadraticBezier(tapPos, ctrl, rightHandGrip.position, u),
                    Quaternion.Slerp(targetRot, rightHandGrip.rotation, u));
            }
            else
            {
                _tapTimer = -1f;
                return false;
            }
            return true;
        }

        // ================= КНИГА: руки берут книгу со стола до того, как она поднимется =================
        private System.Action _bookPickUpGo;
        private float _bookReachTimer;
        private Vector3 _lastBookPos;
        [Tooltip("Максимум ожидания рук перед подъёмом книги (сек).")]
        [Range(0.2f, 2f)] public float bookReachTimeout = 0.9f;

        private bool IsBookReachPending => _bookPickUpGo != null;

        private bool BeginBookReach(System.Action go)
        {
            if (leftHandIK == null && rightHandIK == null) return false;
            _bookPickUpGo = go;
            _bookReachTimer = 0f;
            return true;
        }

        private void CancelBookReach()
        {
            _bookPickUpGo = null;
        }

        /// <summary>Обе кисти у обрезов книги — можно поднимать.</summary>
        private void TickBookReach(float dt)
        {
            if (_bookPickUpGo == null) return;
            _bookReachTimer += dt;
            bool leftOk = leftHandIK == null || IsAtGrip(leftHandIK, graspDistance * 1.6f);
            bool rightOk = rightHandIK == null || IsAtGrip(rightHandIK, graspDistance * 1.6f);
            if ((leftOk && rightOk) || _bookReachTimer >= bookReachTimeout)
            {
                System.Action go = _bookPickUpGo;
                _bookPickUpGo = null;
                go?.Invoke();
            }
        }

        /// <summary>Пальцы раскрыты, пока кисть далеко, и смыкаются только у самого предмета.</summary>
        private HandPose GraspPose(SimpleHandIK ik, Transform grip, HandPose closedPose)
        {
            if (ik == null || ik.hand == null || grip == null) return closedPose;
            float d = Vector3.Distance(ik.hand.position, grip.position);
            return (d <= fingerCloseDistance && ik.SmoothedWeight > 0.6f) ? closedPose : HandPose.Idle;
        }

        /// <summary>
        /// When left hand is free (Idle) while torso stands/leans forward (> 0.03m) for right-hand reach (letter/radio/right plug),
        /// braces the left hand on its captured desk-edge rest point so it leans naturally on the desk and NEVER clips into the switchboard!
        /// </summary>
        private void UpdateIdleLeftHandOrDeskSupport(float dt)
        {
            if (leftHandIK == null) return;

            float leanMag = _currentBodyOffset.magnitude;
            bool rightActive = rightHandIK != null && (rightHandIK.weight > 0.05f || rightHandIK.SmoothedWeight > 0.05f);

            if (_leftDeskRestCaptured && _leftDeskSupportTarget != null && rightActive && leanMag > 0.025f)
            {
                _leftIsDeskSupporting = true;
                _leftDeskSupportTarget.position = _leftDeskRestWorldPos;
                _leftDeskSupportTarget.rotation = _leftDeskRestWorldRot;
                leftHandIK.target = _leftDeskSupportTarget;
                leftHandIK.clampWristRotation = true;
                leftHandIK.weight = Mathf.Clamp01((leanMag - 0.015f) / 0.075f);
                if (leftFingers != null) leftFingers.SetPose(HandPose.Idle);
            }
            else
            {
                _leftIsDeskSupporting = false;
                ReleaseHandSmooth(leftHandIK, leftFingers, dt);
            }
        }

        // ================= КАРАНДАШ: жёстко в щепоти, кисть наводится так, чтобы острие шло по строке =================

        /// <summary>Update: что делает правая рука, пока идёт запись (таргет считается в LateUpdate до IK).</summary>
        private void DrivePencilHand()
        {
            if (rightHandIK == null || pencilAnimator == null) return;
            EnsurePencilHandProxy();
            rightHandIK.target = _pencilHandProxy;
            rightHandIK.clampWristRotation = true;
            rightHandIK.weight = pencilAnimator.Phase == LogbookPencilAnimator.WritingPhase.Releasing
                && pencilAnimator.PhaseProgress01 > 0.5f ? 0f : 1f;

            float attach = PencilAttachBlend();
            rightHandIK.reachBoost = pencilAnimator.Phase == LogbookPencilAnimator.WritingPhase.Reaching;
            rightHandIK.tightTracking = attach > 0.01f
                || pencilAnimator.Phase == LogbookPencilAnimator.WritingPhase.Grasping
                || pencilAnimator.Phase == LogbookPencilAnimator.WritingPhase.Lifting;

            if (rightFingers != null)
            {
                HandPose pose;
                switch (pencilAnimator.Phase)
                {
                    case LogbookPencilAnimator.WritingPhase.Reaching:
                        pose = DistanceToTarget(rightHandIK) <= fingerCloseDistance && rightHandIK.SmoothedWeight > 0.6f
                            ? HandPose.PencilWrite : HandPose.Idle;
                        break;
                    case LogbookPencilAnimator.WritingPhase.Releasing:
                        pose = HandPose.Idle;
                        break;
                    default:
                        pose = HandPose.PencilWrite;
                        break;
                }
                rightFingers.SetPose(pose);
            }
        }

        /// <summary>
        /// Насколько карандаш «сидит» в руке: 0 — лежит на столе сам по себе, 1 — жёстко в пальцах.
        /// Плавно нарастает в начале подъёма и спадает в конце возврата, чтобы карандаш точно лёг на своё место.
        /// </summary>
        private float PencilAttachBlend()
        {
            if (pencilAnimator == null || !pencilAnimator.IsWriting) return 0f;
            float u = pencilAnimator.PhaseProgress01;
            switch (pencilAnimator.Phase)
            {
                // Пока кисть переходит из «щепоти сверху» в письменный хват, карандаш ведёт аниматор,
                // а щепоть пальцев держится на точке хвата карандаша (поворот вокруг неё) — без скачков и без втыкания в стол.
                case LogbookPencilAnimator.WritingPhase.Lifting: return 1f - PencilPickFromAboveBlend();
                case LogbookPencilAnimator.WritingPhase.Writing: return 1f;
                case LogbookPencilAnimator.WritingPhase.Returning: return 1f - PencilPickFromAboveBlend();
                default: return 0f;
            }
        }

        /// <summary>1 — кисть берёт/кладёт карандаш сверху (ладонь вниз), 0 — письменный хват.</summary>
        private float PencilPickFromAboveBlend()
        {
            if (pencilAnimator == null) return 0f;
            float u = pencilAnimator.PhaseProgress01;
            switch (pencilAnimator.Phase)
            {
                case LogbookPencilAnimator.WritingPhase.Reaching:
                case LogbookPencilAnimator.WritingPhase.Grasping:
                case LogbookPencilAnimator.WritingPhase.Releasing:
                    return 1f;
                case LogbookPencilAnimator.WritingPhase.Lifting: return 1f - Smooth01((u - 0.08f) / 0.55f);
                case LogbookPencilAnimator.WritingPhase.Returning: return Smooth01((u - 0.45f) / 0.45f);
                default: return 0f;
            }
        }

        /// <summary>Поворот кисти «щепоть сверху»: пальцы вперёд-вниз к карандашу, тыл ладони вверх, большой палец чуть приподнят.</summary>
        private Quaternion PencilPickFromAboveHandRotation(Vector3 pinchWorld)
        {
            Vector3 shoulder = rightHandIK.upperArm != null ? rightHandIK.upperArm.position : pinchWorld + Vector3.back * 0.4f;
            Vector3 flat = Vector3.ProjectOnPlane(pinchWorld - shoulder, Vector3.up);
            if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
            flat.Normalize();
            Vector3 fingerDir = (flat * Mathf.Cos(38f * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(38f * Mathf.Deg2Rad)).normalized;
            Vector3 outward = Vector3.Cross(Vector3.up, flat); // вправо от направления руки (для правой кисти — наружу)
            Vector3 dorsal = Vector3.ProjectOnPlane(Vector3.up + outward * 0.35f, fingerDir).normalized;
            return rightHandIK.HandRotationFromTarget(Quaternion.LookRotation(fingerDir, dorsal));
        }

        private bool IsPencilGrasped()
        {
            if (rightHandIK == null || rightHandIK.hand == null || _pencilHandProxy == null) return true;
            return IsAtGrip(rightHandIK, graspDistance);
        }

        private static float DistanceToTarget(SimpleHandIK ik)
        {
            if (ik == null || ik.hand == null || ik.target == null) return float.MaxValue;
            return Vector3.Distance(ik.hand.position, ik.target.position);
        }

        /// <summary>
        /// LateUpdate (до IK): карандаш уже поставлен аниматором в «желаемую» позу. Считаем, где должна быть кисть,
        /// чтобы при жёстком хвате острие оказалось ровно в этой точке, и даём команду закрепить карандаш в пальцах после IK.
        /// </summary>
        private void UpdatePencilHandTarget()
        {
            if (pencilAnimator == null || !pencilAnimator.IsWriting || rightHandIK == null || rightHandIK.hand == null)
            {
                return;
            }
            if (rightHandIK.target != _pencilHandProxy) return;
            if (!EnsurePencilInHand()) return;

            Transform pen = pencilAnimator.transform;
            Transform hand = rightHandIK.hand;
            float s = Mathf.Max(1e-4f, hand.lossyScale.x);

            // Желаемая поза карандаша (от аниматора) → желаемая поза кисти при нашем хвате.
            Quaternion desiredPenRot = pen.rotation;
            Vector3 desiredTip = pen.TransformPoint(pencilAnimator.LocalTipOffset);
            Quaternion desiredHandRot = desiredPenRot * Quaternion.Inverse(_penInHandRot);

            // Лежащий карандаш письменным хватом не взять (запястье ушло бы под стол) — берём щепотью сверху,
            // ладонью вниз, а в письменный хват кисть переходит уже в воздухе (и обратно — перед тем, как положить).
            float fromAbove = PencilPickFromAboveBlend();
            if (fromAbove > 0.001f)
            {
                Vector3 pinchW = pen.TransformPoint(PencilPinchLocal());
                Quaternion pickRot = PencilPickFromAboveHandRotation(pinchW);
                desiredHandRot = Quaternion.Slerp(desiredHandRot, pickRot, fromAbove);
            }

            // Острие в пространстве кисти.
            Vector3 tipInHand = _penInHandPos + _penInHandRot * pencilAnimator.LocalTipOffset / s;

            // Когда карандаш уже в руке, кисть может не принять желаемый поворот (ограничение запястья) —
            // поэтому позицию считаем по фактическому повороту кисти: острие всё равно попадёт в строку.
            float attach = PencilAttachBlend();
            // Позицию кисти считаем по её ФАКТИЧЕСКОМУ повороту (запястье может быть ограничено),
            // наводя точку щепоти пальцев на точку хвата карандаша — тогда при захвате ничего не «прыгает».
            Quaternion lastRot = desiredHandRot;
            if (_itemSolver != null && _itemSolver.TryGetFinalHandRotation(InteractionHand.Right, out Quaternion finalRot))
            {
                lastRot = finalRot;
            }
            Quaternion predictedRot = PredictHandRotation(desiredHandRot, lastRot, rightHandIK);
            float attachNow = PencilAttachBlend();
            // Карандаш уже жёстко в пальцах — острие наводим строго по фактическому повороту кисти.
            predictedRot = Quaternion.Slerp(predictedRot, lastRot, Smooth01(attachNow));

            // Пока карандаш в пальцах (attach=1), наводим острие; пока лежит/кладётся — наводим точку щепоти.
            Vector3 pinchOnPencil = PencilPinchLocal();
            Vector3 pinchInHand = _penInHandPos + _penInHandRot * pinchOnPencil / s;
            Vector3 desiredPinch = pen.TransformPoint(pinchOnPencil);
            Vector3 handFromTip = desiredTip - predictedRot * (tipInHand * s);
            Vector3 handFromPinch = desiredPinch - predictedRot * (pinchInHand * s);

            _pencilHandProxy.position = Vector3.Lerp(handFromPinch, handFromTip, Smooth01(attach));
            _pencilHandProxy.rotation = rightHandIK.TargetRotationFromHand(desiredHandRot);

            if (_itemSolver != null)
            {
                _itemSolver.Attach(InteractionHand.Right, hand, pen, _penInHandPos, _penInHandRot, attach, pinchOnPencil);
            }

            // Пальцы обхватывают карандаш точно по его поверхности (капсула r≈3.6 мм): без зазора и без проникновения.
            if (rightFingers != null)
            {
                Vector3 tipL = pencilAnimator.LocalTipOffset, endL = -pencilAnimator.LocalTipOffset;
                const float penR = 0.0036f;
                if (attach >= 0.5f)
                {
                    Vector3 aH = _penInHandPos + _penInHandRot * tipL / s, bH = _penInHandPos + _penInHandRot * endL / s;
                    rightFingers.contactSdf = p => ProceduralFingerGrip.SdfCapsule(p, hand.TransformPoint(aH), hand.TransformPoint(bH), penR);
                }
                else
                {
                    rightFingers.contactSdf = p => ProceduralFingerGrip.SdfCapsule(p, pen.TransformPoint(tipL), pen.TransformPoint(endL), penR);
                }
                rightFingers.contactWrap = FingerSet.Thumb | FingerSet.Index | FingerSet.Middle;
            }
        }

        /// <summary>
        /// Вычисляет позу карандаша в кисти по реальной геометрии пальцев в позе PencilWrite:
        /// зажат в щепоти большого и указательного пальцев, тыльным концом лежит на «перепонке» между ними.
        /// </summary>
        private bool EnsurePencilInHand()
        {
            if (_penInHandReady) return true;
            if (rightFingers == null || rightHandIK == null || rightHandIK.hand == null || pencilAnimator == null) return false;
            if (!rightFingers.TrySamplePoseLocal(HandPose.PencilWrite,
                    out Vector3 thumbTip, out Vector3 indexTip, out Vector3 thumbBase, out Vector3 indexBase))
            {
                return false;
            }

            float s = Mathf.Max(1e-4f, rightHandIK.hand.lossyScale.x);
            // Локальные оси кисти (см. SimpleHandIK): +Y = пальцы, +Z = тыл ладони.
            Vector3 pinch = Vector3.Lerp(thumbTip, indexTip, 0.5f);
            // Карандаш опирается ближе к костяшке указательного пальца и чуть над ней — так он смотрит назад-вверх, к плечу.
            Vector3 web = Vector3.Lerp(thumbBase, indexBase, 0.7f) + Vector3.forward * (pencilWebLift / s);
            Vector3 tipDir = pinch - web;
            if (tipDir.sqrMagnitude < 1e-8f) tipDir = Vector3.up;
            tipDir.Normalize();

            // У карандаша острие на -X, поэтому +X карандаша смотрит от острия к ластику.
            Vector3 penX = -tipDir;
            Vector3 penUp = Vector3.ProjectOnPlane(Vector3.forward, penX);
            if (penUp.sqrMagnitude < 1e-6f) penUp = Vector3.ProjectOnPlane(Vector3.right, penX);
            penUp.Normalize();
            Vector3 penFwd = Vector3.Cross(penX, penUp);
            _penInHandRot = Quaternion.LookRotation(penFwd, penUp);

            // Точка щепоти на карандаше: pencilPinchFromTip от острия к ластику.
            _penInHandPos = pinch - _penInHandRot * PencilPinchLocal() / s;
            _penInHandReady = true;
            return true;
        }

        /// <summary>Точка щепоти в пространстве карандаша: pencilPinchFromTip от острия в сторону ластика (+X).</summary>
        private Vector3 PencilPinchLocal()
        {
            Vector3 tip = pencilAnimator != null ? pencilAnimator.LocalTipOffset : new Vector3(-0.081f, 0f, 0f);
            Vector3 towardEraser = tip.sqrMagnitude > 1e-8f ? -tip.normalized : Vector3.right;
            return tip + towardEraser * pencilPinchFromTip;
        }

        private void EnsurePencilHandProxy()
        {
            if (_pencilHandProxy != null) return;
            var go = new GameObject("PencilHandIK_RuntimeTarget");
            go.hideFlags = HideFlags.DontSave;
            _pencilHandProxy = go.transform;
        }

        /// <summary>
        /// Поворот кисти, по которому считается её позиция у предмета. Когда кисть уже почти повёрнута как нужно,
        /// берём фактический (запястье может быть ограничено — тогда точка хвата всё равно совпадёт);
        /// когда кисть ещё в другой позе (держала книгу и т.п.) — желаемый, иначе таргет улетает под стол.
        /// </summary>
        private static Quaternion PredictHandRotation(Quaternion desired, Quaternion actual, SimpleHandIK ik)
        {
            float close = 1f - Mathf.Clamp01(Quaternion.Angle(desired, actual) / 40f);
            return Quaternion.Slerp(desired, actual, Smooth01(ik.SmoothedWeight) * Smooth01(close));
        }

        private static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        private bool DriveInteractable(
            InteractionHand side,
            SimpleHandIK ik,
            ProceduralFingerGrip fingers,
            ref HandInteractable current,
            ref Transform proxy,
            float dt)
        {
            if (ik == null) return false;

            if (current == null || current.CurrentStage == HandInteractable.Stage.Idle)
            {
                current = HandInteractable.GetActive(side);
                if (current == null) return false;
            }

            if (proxy == null)
            {
                var go = new GameObject(side + "Interact_RuntimeTarget");
                go.hideFlags = HideFlags.DontSave;
                proxy = go.transform;
            }

            if (side == InteractionHand.Left) _leftIsDeskSupporting = false;

            bool alive = current.Drive(ik, proxy, dt);
            ik.target = proxy;
            ik.clampWristRotation = current.clampWrist;
            ik.weight = alive ? current.DesiredWeight : 0f;
            ik.tightTracking = alive && current.CurrentStage == HandInteractable.Stage.Holding;
            if (fingers != null) fingers.SetPose(alive && current.FingersClosed ? current.fingerPose : HandPose.Idle);

            if (!alive) current = null;
            return alive;
        }

        private void UpdateBookRightHandProxy(bool inspecting, float dt)
        {
            if (_rightProxyTarget == null || rightHandGrip == null || bookInspectController == null)
            {
                return;
            }

            if (!inspecting) _tapTimer = -1f;
            if (inspecting && UpdateTapGesture(dt)) return;

            bool turning = inspecting && spreadController != null && spreadController.IsTurningPage;
            if (turning)
            {
                _wasTurningPage = true;
                _pageTurnReturnTimer = 0f;

                Transform book = bookInspectController.transform;
                float t = Mathf.Clamp01(spreadController.TurnProgress01);
                bool forward = spreadController.TurningForward;

                // Compact arc strictly along lower third of the page (+2.8cm clearance in front of leaf)
                float startY = forward ? pageTurnRightY : pageTurnLeftLimitY;
                float endY = forward ? pageTurnLeftLimitY : pageTurnRightY;
                float curY = Mathf.Lerp(startY, endY, t);

                float archSin = Mathf.Sin(t * Mathf.PI);
                float surfaceZ = LogbookPencilAnimator.SampleCurvedPageSurfaceZ(Mathf.Abs(curY));
                float curZ = surfaceZ + archSin * pageTurnArcLiftZ + pageTurnClearanceZ;

                // Offset wrist slightly downward-right so fingers guide the lower edge cleanly without covering center text
                Vector3 localContact = new Vector3(pageTurnLowerThirdX, curY, curZ);
                Vector3 worldContact = book.TransformPoint(localContact);
                Vector3 fingerDir = (book.right * 0.62f - book.up * Mathf.Lerp(0.55f, 0.25f, forward ? t : (1f - t)) - book.forward * 0.22f).normalized;
                Vector3 dorsalUp = Vector3.ProjectOnPlane(book.forward * 0.92f + book.up * 0.20f, fingerDir).normalized;

                _rightProxyTarget.position = worldContact - fingerDir * 0.068f;
                _rightProxyTarget.rotation = Quaternion.LookRotation(fingerDir, dorsalUp);
                return;
            }

            if (_wasTurningPage)
            {
                _wasTurningPage = false;
                _pageTurnReturnTimer = Mathf.Max(0.05f, pageTurnReturnDuration);
                _pageTurnLeavePos = _rightProxyTarget.position;
                _pageTurnLeaveRot = _rightProxyTarget.rotation;
            }

            if (_pageTurnReturnTimer > 0f)
            {
                _pageTurnReturnTimer = Mathf.Max(0f, _pageTurnReturnTimer - dt);
                float u = SmoothStep(1f - (_pageTurnReturnTimer / Mathf.Max(0.05f, pageTurnReturnDuration)));
                Transform book = bookInspectController.transform;
                Vector3 ctrl = Vector3.Lerp(_pageTurnLeavePos, rightHandGrip.position, 0.5f) + book.forward * 0.025f;
                _rightProxyTarget.position = EvalQuadraticBezier(_pageTurnLeavePos, ctrl, rightHandGrip.position, u);
                _rightProxyTarget.rotation = Quaternion.Slerp(_pageTurnLeaveRot, rightHandGrip.rotation, u);
                return;
            }

            SyncRightProxyToGrip();
        }

        private void ApplyRadioGripRock(float rockDeg)
        {
            if (!_radioGripCaptured || radioKnobGrip == null) return;
            float clamped = Mathf.Clamp(rockDeg, -25f, 25f);
            // Rock smoothly around grip's local forward axis (+Z, aligned with knob shaft)
            radioKnobGrip.localRotation = _radioGripBaseLocalRot * Quaternion.AngleAxis(clamped, Vector3.forward);
        }

        private void CaptureRadioGripBase()
        {
            if (_radioGripCaptured || radioKnobGrip == null) return;
            _radioGripBaseLocalRot = radioKnobGrip.localRotation;
            _radioGripCaptured = true;
        }

        private void LateUpdate()
        {
            UpdateTorsoLean(Time.unscaledDeltaTime);

            // Предметы уже поставлены своими скриптами (корутина карандаша, Update штекера) —
            // считаем таргеты кистей и команды удержания ДО IK (20) и финальной расстановки (35).
            UpdatePencilHandTarget();
            if (!_plugBranchActive)
            {
                // Рука занята другим (книга, письмо…), а штекер уже «взят» кликом — он ждёт руку на месте, а не летит сам.
                HoldPlugWhileHandBusy(leftPlug, _leftPlugHold, InteractionHand.Left);
                HoldPlugWhileHandBusy(rightPlug, _rightPlugHold, InteractionHand.Right);
            }
            else
            {
                IssuePlugHoldCommands(leftHandIK, leftPlug, _leftPlugProxyTarget, _leftPlugHold, InteractionHand.Left);
                IssuePlugHoldCommands(rightHandIK, rightPlug, _rightPlugProxyTarget, _rightPlugHold, InteractionHand.Right);
            }
        }

        private void UpdateTorsoLean(float dt)
        {
            if (!_torsoCaptured || torsoRoot == null)
            {
                return;
            }

            // Capture left hand's true idle desk-edge position on first idle frame if not yet captured
            if (!_leftDeskRestCaptured && leftHandIK != null && leftHandIK.hand != null && leftHandIK.SmoothedWeight < 0.01f)
            {
                CaptureLeftDeskRestPose();
            }
            if (!_rightDeskRestCaptured && rightHandIK != null && rightHandIK.hand != null && rightHandIK.SmoothedWeight < 0.01f)
            {
                _rightDeskRestWorldPos = rightHandIK.hand.position;
                _rightDeskRestWorldRot = rightHandIK.TargetRotationFromHand(rightHandIK.hand.rotation);
                _rightDeskRestCaptured = true;
            }

            Transform parent = torsoRoot.parent;
            Vector3 desiredWorldOffset = Vector3.zero;
            float maxExcess = 0f;

            // Only evaluate body lean for truly active task hands (never for the desk-support anchor!)
            if (!_leftIsDeskSupporting)
            {
                EvaluateHandLean(leftHandIK, _leftShoulderInTorso, _leftArmTotalLen, parent, ref desiredWorldOffset, ref maxExcess);
            }
            if (!_rightIsDeskSupporting)
            {
                EvaluateHandLean(rightHandIK, _rightShoulderInTorso, _rightArmTotalLen, parent, ref desiredWorldOffset, ref maxExcess);
            }

            // Smooth unified _currentBodyOffset via SmoothDamp (0.18s) — shared identically by Torso AND CameraHandFollow!
            if (dt > 0f)
            {
                _currentBodyOffset = Vector3.SmoothDamp(
                    _currentBodyOffset,
                    desiredWorldOffset,
                    ref _bodyOffsetVelocity,
                    Mathf.Max(0.04f, leanSmoothTime),
                    Mathf.Infinity,
                    dt);
            }

            if (desiredWorldOffset == Vector3.zero && _currentBodyOffset.sqrMagnitude < 1e-7f)
            {
                _currentBodyOffset = Vector3.zero;
                _bodyOffsetVelocity = Vector3.zero;
            }

            Vector3 localOffset = parent != null
                ? parent.InverseTransformVector(_currentBodyOffset)
                : _currentBodyOffset;
            torsoRoot.localPosition = _restTorsoLocalPos + localOffset;

            // Gentle forward pitch while leaning/standing up (no artificial Z-cap — full physical reach!)
            Quaternion targetLocalRot = _restTorsoLocalRot;
            float currentMag = _currentBodyOffset.magnitude;
            if (currentMag > 0.002f)
            {
                float leanRatio = Mathf.Clamp01(currentMag / Mathf.Max(0.05f, maxLeanDist));
                float pitchDeg = leanRatio * maxLeanForwardAngle;
                Vector3 leanHoriz = new Vector3(_currentBodyOffset.x, 0f, _currentBodyOffset.z);
                if (leanHoriz.sqrMagnitude > 1e-5f)
                {
                    Vector3 worldTiltAxis = Vector3.Cross(Vector3.up, leanHoriz.normalized).normalized;
                    Vector3 localTiltAxis = parent != null
                        ? parent.InverseTransformDirection(worldTiltAxis)
                        : worldTiltAxis;
                    targetLocalRot = Quaternion.AngleAxis(pitchDeg, localTiltAxis) * _restTorsoLocalRot;
                }
            }

            if (dt > 0f)
            {
                float rotT = 1f - Mathf.Exp(-(1f / Mathf.Max(0.04f, leanSmoothTime)) * dt);
                torsoRoot.localRotation = Quaternion.Slerp(torsoRoot.localRotation, targetLocalRot, rotT);
            }

            if (currentMag <= 0.001f && Quaternion.Angle(torsoRoot.localRotation, _restTorsoLocalRot) < 0.05f)
            {
                torsoRoot.localPosition = _restTorsoLocalPos;
                torsoRoot.localRotation = _restTorsoLocalRot;
            }
        }

        private void EvaluateHandLean(
            SimpleHandIK ik,
            Vector3 shoulderLocalInTorso,
            float invariantArmLen,
            Transform torsoParent,
            ref Vector3 bestWorldOffset,
            ref float maxExcess)
        {
            if (ik == null || ik.target == null)
            {
                return;
            }

            // ZERO binary threshold steps and ZERO forward kick on release!
            // When the hand has released (ik.weight <= 0), targetLean is strictly Vector3.zero.
            // While reaching/holding (ik.weight > 0), multiply raw lean continuously by ik.SmoothedWeight (smooth 0 -> 1 curve).
            if (ik.weight <= 0.001f)
            {
                return;
            }

            float continuousWeight = Mathf.Clamp01(ik.SmoothedWeight);
            if (continuousWeight <= 0.0001f)
            {
                return;
            }

            // Compute distance strictly from IMMUTABLE rest shoulder world pose (NEVER live upperArm.position -> zero feedback loop!)
            Vector3 restShoulderInParent = _restTorsoLocalPos + _restTorsoLocalRot * Vector3.Scale(shoulderLocalInTorso, torsoRoot.localScale);
            Vector3 restShoulderWorld = torsoParent != null
                ? torsoParent.TransformPoint(restShoulderInParent)
                : restShoulderInParent;

            float reachThreshold = invariantArmLen * 0.88f;
            Vector3 toTarget = ik.target.position - restShoulderWorld;
            float dist = toTarget.magnitude;

            if (dist > reachThreshold && dist > 1e-5f)
            {
                float cappedMaxLean = Mathf.Clamp(maxLeanDist, 0f, 0.12f);
                float rawExcess = Mathf.Clamp(dist - reachThreshold, 0f, cappedMaxLean);
                float weightedExcess = rawExcess * continuousWeight;
                if (weightedExcess > maxExcess)
                {
                    maxExcess = weightedExcess;
                    Vector3 dir = toTarget / dist;
                    Vector3 reachDir = new Vector3(dir.x, dir.y * 0.20f, dir.z);
                    if (reachDir.sqrMagnitude > 1e-5f)
                    {
                        reachDir.Normalize();
                    }
                    float cappedMaxLift = Mathf.Clamp(maxStandUpLiftY, 0f, 0.035f);
                    float liftY = Mathf.Clamp(weightedExcess * 0.35f, 0f, cappedMaxLift);
                    Vector3 candidate = reachDir * weightedExcess + Vector3.up * liftY;

                    // Strictly cap horizontal & vertical body displacement so shoulders NEVER overtake the camera
                    Vector2 horiz = new Vector2(candidate.x, candidate.z);
                    if (horiz.magnitude > cappedMaxLean)
                    {
                        horiz = horiz.normalized * cappedMaxLean;
                        candidate.x = horiz.x;
                        candidate.z = horiz.y;
                    }
                    candidate.y = Mathf.Clamp(candidate.y, -cappedMaxLift * 0.5f, cappedMaxLift);
                    bestWorldOffset = candidate;
                }
            }
        }

        private void ReleaseHandSmooth(SimpleHandIK ik, ProceduralFingerGrip fingers, float dt)
        {
            if (fingers != null)
            {
                fingers.SetPose(HandPose.Idle);
            }
            if (ik != null)
            {
                // Let SimpleHandIK SmoothDamp _smoothWeight cleanly to 0 while coasting from last pose (zero air snap!)
                ik.weight = 0f;
                if (ik.SmoothedWeight <= 0.01f)
                {
                    ik.target = null;
                    ik.clampWristRotation = false;
                }
            }
        }

        private void UpdatePlugHand(
            SimpleHandIK ik,
            ProceduralFingerGrip fingers,
            SwitchboardPlug plug,
            Transform plugGrip,
            Transform proxyTarget,
            bool isLeft,
            float dt,
            ref bool usingPlug)
        {
            if (ik == null)
            {
                return;
            }

            bool picked = plug != null && (plug.IsPickedUp || (switchboardInteractor != null && switchboardInteractor.ActivePlug == plug));
            PlugHoldState hold = isLeft ? _leftPlugHold : _rightPlugHold;

            // Переходы: взят → рука тянется (штекер ждёт на месте) → обхватила → несёт → кнопку отпустили → доводит до гнезда → отпускает.
            if (picked)
            {
                if (hold.stage == PlugHoldStage.None)
                {
                    hold.stage = PlugHoldStage.Reaching;
                    hold.pinPos = plug.transform.position;
                    hold.pinRot = plug.transform.rotation;
                    hold.timer = 0f;
                }
                else if (hold.stage == PlugHoldStage.Placing)
                {
                    hold.stage = PlugHoldStage.Holding;
                    hold.timer = 0f;
                }
            }
            else if (hold.stage == PlugHoldStage.Holding)
            {
                hold.stage = PlugHoldStage.Placing;
                hold.timer = 0f;
                // Штекер продолжает путь в гнездо ровно оттуда, где он был в пальцах — без скачка.
                plug.SyncSimulationToTransform();
            }
            else if (hold.stage == PlugHoldStage.Reaching)
            {
                hold.stage = PlugHoldStage.None; // передумали до того, как рука дотянулась
            }

            hold.timer += dt;
            if (hold.stage == PlugHoldStage.Placing && hold.timer >= plugPlaceAccompanyTime)
            {
                hold.stage = PlugHoldStage.None;
            }

            if (hold.stage != PlugHoldStage.None && plugGrip != null && proxyTarget != null)
            {
                usingPlug = true;

                // Пока рука тянется — штекер лежит, где лежал (никакого телекинеза навстречу руке).
                if (hold.stage == PlugHoldStage.Reaching)
                {
                    plug.HoldSimulationAt(hold.pinPos, hold.pinRot);
                }

                UpdatePlugPinchProxy(ik, fingers, plug, plugGrip, proxyTarget, isLeft ? InteractionHand.Left : InteractionHand.Right);
                ik.clampWristRotation = true;
                ik.target = proxyTarget;
                ik.weight = 1f;
                ik.reachBoost = hold.stage == PlugHoldStage.Reaching;
                // Штекер сам плавно идёт за курсором — кисть ведём умеренно плотно: без отставания, но и без дрожи.
                ik.tightTracking = hold.stage != PlugHoldStage.Reaching;
                ik.tightPositionSmoothTime = 0.035f;
                ik.tightRotationSmoothSpeed = 18f;

                if (hold.stage == PlugHoldStage.Reaching && IsAtGrip(ik, graspDistance))
                {
                    hold.stage = PlugHoldStage.Holding;
                    hold.timer = 0f;
                    // Запоминаем, как штекер лежит в пальцах в момент захвата — дальше плавно доводим до щепоти.
                    if (_itemSolver != null && _itemSolver.TryGetFinalHandPose(isLeft ? InteractionHand.Left : InteractionHand.Right, out Vector3 hp, out Quaternion hr))
                    {
                        Quaternion inv = Quaternion.Inverse(hr);
                        hold.graspLocalPos = inv * (plug.transform.position - hp) / Mathf.Max(1e-4f, ik.hand.lossyScale.x);
                        hold.graspLocalRot = inv * plug.transform.rotation;
                        hold.hasGraspLocal = true;
                    }
                    else hold.hasGraspLocal = false;
                }

                if (fingers != null)
                {
                    bool close = hold.stage != PlugHoldStage.Reaching
                        || (DistanceToTarget(ik) <= fingerCloseDistance && ik.SmoothedWeight > 0.6f);
                    fingers.SetPose(close ? HandPose.PlugPinch : HandPose.Idle);
                }
            }
            else
            {
                if (fingers != null)
                {
                    fingers.SetPose(HandPose.Idle);
                }

                if (!isLeft)
                {
                    // Свободная правая рука: либо покой, либо упор в стол, пока корпус тянется за левым штекером.
                    UpdateIdleRightHandOrDeskSupport(dt);
                    if (!_rightIsDeskSupporting && ik.SmoothedWeight <= 0.01f) usingPlug = false;
                    return;
                }

                ik.weight = 0f;
                if (ik.SmoothedWeight <= 0.01f)
                {
                    ik.clampWristRotation = false;
                    usingPlug = false;
                }
            }
        }

        private void HoldPlugWhileHandBusy(SwitchboardPlug plug, PlugHoldState hold, InteractionHand side)
        {
            bool picked = plug != null && (plug.IsPickedUp || (switchboardInteractor != null && switchboardInteractor.ActivePlug == plug));
            if (!picked)
            {
                hold.stage = PlugHoldStage.None;
                return;
            }
            if (hold.stage != PlugHoldStage.Reaching)
            {
                hold.stage = PlugHoldStage.Reaching;
                hold.pinPos = plug.transform.position;
                hold.pinRot = plug.transform.rotation;
                hold.timer = 0f;
            }
            plug.HoldSimulationAt(hold.pinPos, hold.pinRot);
            if (_itemSolver != null) _itemSolver.Pin(side, plug.transform, hold.pinPos, hold.pinRot);
        }

        /// <summary>
        /// LateUpdate (до IK): штекер в руке закрепляется в кулаке по фактической позе кисти; пока рука тянется — удерживается на месте.
        /// </summary>
        private void IssuePlugHoldCommands(SimpleHandIK ik, SwitchboardPlug plug, Transform proxy, PlugHoldState hold, InteractionHand side)
        {
            if (_itemSolver == null || ik == null || ik.hand == null || plug == null || proxy == null) return;

            switch (hold.stage)
            {
                case PlugHoldStage.Reaching:
                    _itemSolver.Pin(side, plug.transform, hold.pinPos, hold.pinRot);
                    break;

                case PlugHoldStage.Holding:
                {
                    if (!EnsurePlugInHand(side, ik, side == InteractionHand.Left ? leftFingers : rightFingers, plug,
                            side == InteractionHand.Left ? leftPlugHandGrip : rightPlugHandGrip)) break;
                    int k = (int)side;
                    // От позы в момент захвата — к правильной щепоти за ~0.3 с (штекер проворачивается в пальцах вокруг точки хвата).
                    float settle = hold.hasGraspLocal ? Smooth01(hold.timer / 0.3f) : 1f;
                    Vector3 localPos = hold.hasGraspLocal ? Vector3.Lerp(hold.graspLocalPos, _plugInHandPos[k], settle) : _plugInHandPos[k];
                    Quaternion localRot = hold.hasGraspLocal ? Quaternion.Slerp(hold.graspLocalRot, _plugInHandRot[k], settle) : _plugInHandRot[k];
                    _itemSolver.Attach(side, ik.hand, plug.transform, localPos, localRot, 1f, _plugGripOnPlug[k]);
                    SetPlugFingerContact(side, ik, plug, localPos, localRot, true);
                    return;
                }
            }
            // Тянется или доводит до гнезда: пальцы подстраиваются под штекер там, где он сейчас.
            if (hold.stage != PlugHoldStage.None) SetPlugFingerContact(side, ik, plug, Vector3.zero, Quaternion.identity, false);
        }

        // ---- Щепоть за ручку штекера: поза штекера в кисти считается по реальным кончикам большого и указательного ----
        private readonly bool[] _plugInHandReady = new bool[2];
        private readonly Vector3[] _plugInHandPos = new Vector3[2];
        private readonly Quaternion[] _plugInHandRot = { Quaternion.identity, Quaternion.identity };
        private readonly Vector3[] _plugPinchInHand = new Vector3[2];
        private readonly Vector3[] _plugGripOnPlug = new Vector3[2];

        private bool EnsurePlugInHand(InteractionHand side, SimpleHandIK ik, ProceduralFingerGrip fingers, SwitchboardPlug plug, Transform plugGrip)
        {
            int k = (int)side;
            if (_plugInHandReady[k]) return true;
            if (ik == null || fingers == null || plug == null || plugGrip == null) return false;
            if (!fingers.TrySamplePoseLocal(HandPose.PlugPinch, out Vector3 thumbTip, out Vector3 indexTip, out _, out _)) return false;

            Vector3 pinch = Vector3.Lerp(thumbTip, indexTip, 0.5f);
            Vector3 pinchAxis = indexTip - thumbTip;
            if (pinchAxis.sqrMagnitude < 1e-8f) pinchAxis = Vector3.right;
            pinchAxis.Normalize();
            // Штекер смотрит острием вперёд, по направлению пальцев (+Y кисти), поперёк щепоти; «верх» — к тылу ладони.
            Vector3 tipDir = Vector3.ProjectOnPlane(Vector3.up, pinchAxis).normalized;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.forward, tipDir);
            if (up.sqrMagnitude < 1e-6f) up = pinchAxis;
            Quaternion rot = Quaternion.LookRotation(tipDir, up.normalized); // +Z штекера = к острию (в гнездо)

            Vector3 gripOnPlug = plug.transform.InverseTransformPoint(plugGrip.position);
            _plugGripOnPlug[k] = gripOnPlug;
            _plugPinchInHand[k] = pinch;
            _plugInHandRot[k] = rot;
            _plugInHandPos[k] = pinch - rot * gripOnPlug;
            _plugInHandReady[k] = true;
            return true;
        }

        /// <summary>
        /// Update: таргет кисти, при котором щепоть пальцев приходится точно на ручку штекера,
        /// а кисть повёрнута так, как требует поворот самого штекера (с учётом фактического поворота кисти).
        /// </summary>
        private void UpdatePlugPinchProxy(SimpleHandIK ik, ProceduralFingerGrip fingers, SwitchboardPlug plug, Transform plugGrip, Transform proxy, InteractionHand side)
        {
            if (!EnsurePlugInHand(side, ik, fingers, plug, plugGrip)) return;
            int k = (int)side;
            Quaternion desiredHandRot = plug.transform.rotation * Quaternion.Inverse(_plugInHandRot[k]);
            Quaternion lastRot = desiredHandRot;
            if (_itemSolver != null && _itemSolver.TryGetFinalHandRotation(side, out Quaternion fr)) lastRot = fr;
            Quaternion predicted = PredictHandRotation(desiredHandRot, lastRot, ik);
            Vector3 gripW = plug.transform.TransformPoint(_plugGripOnPlug[k]);
            proxy.position = gripW - predicted * _plugPinchInHand[k];
            proxy.rotation = ik.TargetRotationFromHand(desiredHandRot);
        }

        /// <summary>Пальцы обхватывают ручку штекера ровно по её поверхности (капсула вдоль оси штекера).</summary>
        private void SetPlugFingerContact(InteractionHand side, SimpleHandIK ik, SwitchboardPlug plug, Vector3 localPosInHand, Quaternion localRotInHand, bool inHand)
        {
            ProceduralFingerGrip fingers = side == InteractionHand.Left ? leftFingers : rightFingers;
            if (fingers == null || ik == null || ik.hand == null || plug == null) return;
            int k = (int)side;
            Vector3 g = _plugGripOnPlug[k];
            Vector3 aL = g - Vector3.forward * 0.035f, bL = g + Vector3.forward * 0.03f;
            Transform hand = ik.hand, pt = plug.transform;
            const float r = 0.0118f;
            if (inHand)
            {
                Vector3 aH = localPosInHand + localRotInHand * aL, bH = localPosInHand + localRotInHand * bL;
                fingers.contactSdf = p => ProceduralFingerGrip.SdfCapsule(p, hand.TransformPoint(aH), hand.TransformPoint(bH), r);
            }
            else
            {
                fingers.contactSdf = p => ProceduralFingerGrip.SdfCapsule(p, pt.TransformPoint(aL), pt.TransformPoint(bL), r);
            }
            fingers.contactWrap = FingerSet.Thumb | FingerSet.Index | FingerSet.Middle;
        }

        private void EnsurePlugProxyTargets()
        {
            if (_leftPlugProxyTarget == null)
            {
                var go = new GameObject("LeftPlugIK_RuntimeTarget");
                go.hideFlags = HideFlags.DontSave;
                _leftPlugProxyTarget = go.transform;
            }
            if (_rightPlugProxyTarget == null)
            {
                var go = new GameObject("RightPlugIK_RuntimeTarget");
                go.hideFlags = HideFlags.DontSave;
                _rightPlugProxyTarget = go.transform;
            }
        }

        private void SyncRightProxyToGrip()
        {
            if (_rightProxyTarget != null && rightHandGrip != null)
            {
                _rightProxyTarget.position = rightHandGrip.position;
                _rightProxyTarget.rotation = rightHandGrip.rotation;
            }
        }

        private void EnsureRightProxyTarget()
        {
            if (_rightProxyTarget != null) return;
            var go = new GameObject("RightHandIK_RuntimeTarget");
            go.hideFlags = HideFlags.DontSave;
            _rightProxyTarget = go.transform;
            SyncRightProxyToGrip();
        }

        private void EnsureLeftDeskSupportTarget()
        {
            if (_leftDeskSupportTarget != null) return;
            var go = new GameObject("LeftDeskSupport_RuntimeTarget");
            go.hideFlags = HideFlags.DontSave;
            _leftDeskSupportTarget = go.transform;
        }

        private void CaptureLeftDeskRestPose()
        {
            if (_leftDeskRestCaptured || leftHandIK == null || leftHandIK.hand == null) return;
            _leftDeskRestWorldPos = leftHandIK.hand.position;
            _leftDeskRestWorldRot = Quaternion.LookRotation(leftHandIK.hand.up, leftHandIK.hand.forward);
            EnsureLeftDeskSupportTarget();
            _leftDeskSupportTarget.position = _leftDeskRestWorldPos;
            _leftDeskSupportTarget.rotation = _leftDeskRestWorldRot;
            _leftDeskRestCaptured = true;
        }

        private void CaptureTorsoRestPose()
        {
            if (_torsoCaptured) return;
            if (torsoRoot == null)
            {
                torsoRoot = ResolveTorsoRoot();
            }
            if (torsoRoot == null) return;

            _restTorsoLocalPos = torsoRoot.localPosition;
            _restTorsoLocalRot = torsoRoot.localRotation;

            if (leftHandIK != null && leftHandIK.upperArm != null)
            {
                _leftShoulderInTorso = torsoRoot.InverseTransformPoint(leftHandIK.upperArm.position);
                _leftArmTotalLen = leftHandIK.UpperArmLength + leftHandIK.ForearmLength;
            }
            if (rightHandIK != null && rightHandIK.upperArm != null)
            {
                _rightShoulderInTorso = torsoRoot.InverseTransformPoint(rightHandIK.upperArm.position);
                _rightArmTotalLen = rightHandIK.UpperArmLength + rightHandIK.ForearmLength;
            }

            _torsoCaptured = true;
        }

        private Transform ResolveTorsoRoot()
        {
            if (leftHandIK != null && leftHandIK.upperArm != null && rightHandIK != null && rightHandIK.upperArm != null)
            {
                Transform a = leftHandIK.upperArm.parent;
                while (a != null)
                {
                    if (rightHandIK.upperArm.IsChildOf(a))
                    {
                        return a;
                    }
                    a = a.parent;
                }
            }
            return transform;
        }

        private void ResolveReferences()
        {
            if (bookInspectController == null)
                bookInspectController = FindFirstObjectByType<BookInspectController>();
            if (spreadController == null && bookInspectController != null)
                spreadController = bookInspectController.GetComponent<LogbookSpreadController>();
            if (switchboardInteractor == null)
                switchboardInteractor = FindFirstObjectByType<SwitchboardInteractor>();
            if (radioTuner == null)
                radioTuner = FindFirstObjectByType<RadioTunerController>();
            if (pencilAnimator == null)
                pencilAnimator = FindFirstObjectByType<LogbookPencilAnimator>();
            if (letterInteraction == null)
                letterInteraction = FindFirstObjectByType<LetterInteraction>();

            if (leftFingers == null && leftHandIK != null)
                leftFingers = leftHandIK.GetComponent<ProceduralFingerGrip>();
            if (rightFingers == null && rightHandIK != null)
                rightFingers = rightHandIK.GetComponent<ProceduralFingerGrip>();

            if (leftPlug == null || rightPlug == null)
            {
                SwitchboardPlug[] plugs = FindObjectsByType<SwitchboardPlug>(FindObjectsInactive.Include, FindObjectsSortMode.None);
                if (plugs.Length >= 2)
                {
                    System.Array.Sort(plugs, (a, b) => b.transform.position.x.CompareTo(a.transform.position.x));
                    if (leftPlug == null) leftPlug = plugs[0];
                    if (rightPlug == null) rightPlug = plugs[1];
                }
            }

            if (leftPlugHandGrip == null && leftPlug != null)
                leftPlugHandGrip = leftPlug.transform.Find("handGrip");
            if (rightPlugHandGrip == null && rightPlug != null)
                rightPlugHandGrip = rightPlug.transform.Find("handGrip");

            if (radioKnobGrip == null && radioTuner != null)
            {
                radioKnobGrip = radioTuner.transform.Find("radioKnobGrip");
                if (radioKnobGrip == null && radioTuner.TuningKnob != null)
                    radioKnobGrip = radioTuner.TuningKnob.Find("radioKnobGrip");
            }
            if (pencilGrip == null && pencilAnimator != null)
                pencilGrip = pencilAnimator.transform.Find("pencilGrip");
        }

        private static Vector3 EvalQuadraticBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float inv = 1f - t;
            return inv * inv * p0 + 2f * inv * t * p1 + t * t * p2;
        }

        private static float SmoothStep(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
