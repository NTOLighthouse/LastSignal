using System;
using System.Collections.Generic;
using UnityEngine;

namespace LastSignal
{
    /// <summary>
    /// Не даёт рукам проходить сквозь стол, книгу и основание коммутатора.
    ///
    /// 1) Даёт SimpleHandIK высоту поверхности под любой точкой — IK разворачивает локоть вокруг оси «плечо-кисть»,
    ///    чтобы предплечье и плечо не уходили в стол.
    /// 2) После IK (20) и пальцев (30) проверяет ладонь и все фаланги: если что-то ниже поверхности —
    ///    приподнимает кисть (дорешивая руку). Если задана опорная точка (острие карандаша при письме),
    ///    кисть не поднимается, а поворачивается вокруг неё — острие остаётся на бумаге.
    /// Предметы в руке ставятся позже (HandHeldItemSolver, 35) и едут вместе с исправленной кистью.
    /// </summary>
    [DefaultExecutionOrder(32)]
    public sealed class HandSurfaceGuard : MonoBehaviour
    {
        public static HandSurfaceGuard Instance { get; private set; }

        [Header("Руки")]
        public SimpleHandIK leftHand;
        public SimpleHandIK rightHand;

        [Header("Поверхности")]
        [Tooltip("Рендерер столешницы (если пусто — ищется самый большой объект с 'Desk' в имени).")]
        public Renderer deskRenderer;
        [Tooltip("Коллайдеры, поверх которых лежат руки (страницы и обложка журнала, основание коммутатора…).")]
        public List<Collider> surfaceColliders = new List<Collider>();
        [Tooltip("Коллайдеры книги — не учитываются, пока книга в руках (она тогда не опора, а предмет).")]
        public List<Collider> bookColliders = new List<Collider>();
        [NonSerialized] public bool ignoreBookSurfaces;

        [Header("Зазоры")]
        [Range(0f, 0.01f)] public float clearance = 0.0015f;
        [Tooltip("Глубже этого точка считается не «внутри», а под/за объектом и не исправляется.")]
        [Range(0.02f, 0.2f)] public float maxDepth = 0.09f;
        [Range(0.01f, 0.15f)] public float maxLift = 0.1f;
        [Range(0f, 35f)] public float maxPivotAngle = 28f;
        [Tooltip("Насколько быстро гаснет подъём, когда он больше не нужен (1/сек).")]
        [Range(1f, 40f)] public float releaseSpeed = 8f;
        [Tooltip("Скорость нарастания подъёма/толчка (м/с).")]
        [Range(0.1f, 5f)] public float riseSpeed = 2.5f;

        /// <summary>Опорная точка кисти (например, острие карандаша), вокруг которой поворачивать вместо подъёма.</summary>
        public Func<InteractionHand, Vector3?> pivotProvider;

        [Header("Боковые препятствия (часы, гнёзда, кружка…)")]
        public bool pushOutOfObstacles = true;
        [Tooltip("Коллайдеры, из которых руку выталкивает в сторону. Пусто — собираются автоматически.")]
        public List<Collider> obstacleColliders = new List<Collider>();
        [Range(0f, 0.1f)] public float maxPush = 0.06f;
        /// <summary>Предмет в руке (штекер, письмо…) — его коллайдер не препятствие для своей же руки.</summary>
        public Func<Collider, bool> isHeldItem;

        private SphereCollider _probe;
        private readonly Collider[] _overlap = new Collider[16];

        /// <summary>Диагностика: худшее найденное утопление кисти в прошлом кадре (м) и где.</summary>
        [NonSerialized] public readonly float[] LastWorst = new float[2];
        [NonSerialized] public readonly Vector3[] LastWorstPoint = new Vector3[2];
        [NonSerialized] public readonly string[] LastWorstName = new string[2];
        public int SampleCount(InteractionHand side) => _samples[(int)side].Count;
        public float DeskTopY => _deskTopY;

        private bool _hasDesk;
        private float _deskTopY;
        private Bounds _deskBounds;
        private readonly float[] _applied = new float[2];
        private readonly Vector3[] _appliedPush = new Vector3[2];
        private readonly List<(Transform t, Vector3 localOffset, float radius)>[] _samples =
        {
            new List<(Transform, Vector3, float)>(), new List<(Transform, Vector3, float)>()
        };

        private void Awake()
        {
            Instance = this;
            AutoDetect();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_probe != null) Destroy(_probe.gameObject);
            foreach (var go in _tightProxies) if (go != null) Destroy(go);
        }

        public void AutoDetect()
        {
            if (deskRenderer == null)
            {
                float best = 0f;
                foreach (var r in FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
                {
                    if (r.name.IndexOf("Desk", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (r.name.IndexOf("Hardware", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    float v = r.bounds.size.x * r.bounds.size.z;
                    if (v > best) { best = v; deskRenderer = r; }
                }
            }
            if (deskRenderer != null)
            {
                _deskBounds = deskRenderer.bounds;
                _deskTopY = _deskBounds.max.y;
                _hasDesk = true;
            }

            if (surfaceColliders.Count == 0)
            {
                foreach (var c in FindObjectsByType<Collider>(FindObjectsInactive.Exclude))
                {
                    if (c.isTrigger) continue;
                    string n = c.name;
                    bool isBook = n.StartsWith("Logbook_Page") || n.StartsWith("Logbook_Cover");
                    bool isBase = n.StartsWith("Switchboard_Base");
                    if (isBook || isBase) surfaceColliders.Add(c);
                    if (isBook) bookColliders.Add(c);
                }
            }

            if (obstacleColliders.Count == 0)
            {
                Transform rigRoot = rightHand != null && rightHand.upperArm != null ? rightHand.upperArm.root : null;
                foreach (var c in FindObjectsByType<Collider>(FindObjectsInactive.Exclude))
                {
                    if (c.isTrigger || surfaceColliders.Contains(c)) continue;
                    if (rigRoot != null && c.transform.IsChildOf(rigRoot)) continue;
                    Vector3 sz = c.bounds.size;
                    if (sz.sqrMagnitude < 1e-8f || sz.magnitude > 1.2f) continue; // пустые и стены/пол
                    obstacleColliders.Add(MakeTightProxy(c));
                }
            }

            if (_probe == null)
            {
                // Зонд для ComputePenetration (работает только с включённым коллайдером): триггер на слое Ignore Raycast,
                // запаркован далеко под сценой — ни с чем не пересекается и не мешает лучам/кликам.
                var go = new GameObject("HandGuard_Probe");
                go.hideFlags = HideFlags.HideAndDontSave;
                go.layer = 2;
                go.transform.position = new Vector3(0f, -10000f, 0f);
                _probe = go.AddComponent<SphereCollider>();
                _probe.isTrigger = true;
            }

            BuildSamples(InteractionHand.Left, leftHand);
            BuildSamples(InteractionHand.Right, rightHand);
        }

        /// <summary>
        /// Кликовые коллайдеры гнёзд/ручек нарочно крупнее самих моделей (их легче выбрать мышью).
        /// Для рук строим точную копию по габаритам сетки — невидимый триггер на слое Ignore Raycast:
        /// он не мешает кликам, лучам и физике, нужен только для ComputePenetration.
        /// </summary>
        private Collider MakeTightProxy(Collider c)
        {
            var box = c as BoxCollider;
            var mf = c.GetComponent<MeshFilter>();
            if (box == null || mf == null || mf.sharedMesh == null) return c;
            Bounds mb = mf.sharedMesh.bounds;
            Vector3 bs = box.size;
            bool smaller = mb.size.x < bs.x * 0.92f || mb.size.y < bs.y * 0.92f || mb.size.z < bs.z * 0.92f;
            if (!smaller || mb.size.sqrMagnitude < 1e-8f) return c;

            var go = new GameObject("HandGuard_TightProxy");
            go.hideFlags = HideFlags.HideAndDontSave;
            go.layer = 2;
            go.transform.SetParent(c.transform, false);
            var proxy = go.AddComponent<BoxCollider>();
            proxy.isTrigger = true;
            proxy.center = mb.center;
            proxy.size = mb.size;
            _tightProxies.Add(go);
            return proxy;
        }

        private readonly List<GameObject> _tightProxies = new List<GameObject>();

        /// <summary>
        /// Вектор, выталкивающий сферу (p, radius) из боковых препятствий (0 — не задевает).
        /// </summary>
        public Vector3 ObstaclePush(Vector3 p, float radius)
        {
            if (!pushOutOfObstacles || _probe == null || obstacleColliders.Count == 0) return Vector3.zero;
            int n = Physics.OverlapSphereNonAlloc(p, radius, _overlap, ~0, QueryTriggerInteraction.Collide);
            if (n == 0) return Vector3.zero;
            _probe.radius = radius;
            Vector3 total = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Collider c = _overlap[i];
                if (c == null || !obstacleColliders.Contains(c)) continue;
                if (isHeldItem != null && isHeldItem(c)) continue;
                if (Physics.ComputePenetration(_probe, p, Quaternion.identity, c, c.transform.position, c.transform.rotation,
                        out Vector3 dir, out float dist) && dist > 0f)
                {
                    if (dir.y < -0.25f)
                    {
                        // Вниз не выталкиваем (там стол/основание) — выводим вверх, над препятствием.
                        float up = c.bounds.max.y - (p.y - radius);
                        if (up > 0f && up < 0.08f) AccumulatePush(ref total, Vector3.up * (up + clearance));
                        continue;
                    }
                    if (dir.y < 0f) { dir.y = 0f; dir.Normalize(); }
                    AccumulatePush(ref total, dir * (dist + clearance));
                }
            }
            return total;
        }

        private static void AccumulatePush(ref Vector3 total, Vector3 need)
        {
            float len = need.magnitude;
            if (len < 1e-6f) return;
            Vector3 d = need / len;
            float have = Vector3.Dot(total, d);
            if (have < len) total += d * (len - have);
        }

        /// <summary>Утопление точки руки: в опорную поверхность (снизу) или в боковое препятствие.</summary>
        public float ArmPenetration(Vector3 p, float radius)
        {
            return Mathf.Max(Penetration(p, radius), ObstaclePush(p, radius).magnitude);
        }

        private void BuildSamples(InteractionHand side, SimpleHandIK ik)
        {
            var list = _samples[(int)side];
            list.Clear();
            if (ik == null || ik.hand == null) return;
            Transform hand = ik.hand;
            // Кисть: запястье, центр ладони (+Y = к пальцам, +Z = тыл; ладонь смотрит в -Z).
            list.Add((hand, Vector3.zero, 0.024f));
            list.Add((hand, new Vector3(0f, 0.045f, -0.004f), 0.02f));
            // Пятка ладони и ладонная поверхность (ладонь смотрит в -Z) — именно ими кисть ложится на бумагу.
            list.Add((hand, new Vector3(0f, 0.018f, -0.017f), 0.012f));
            list.Add((hand, new Vector3(0f, 0.05f, -0.018f), 0.012f));
            list.Add((hand, new Vector3(0.022f, 0.035f, -0.015f), 0.012f));
            list.Add((hand, new Vector3(-0.022f, 0.035f, -0.015f), 0.012f));
            foreach (Transform t in hand.GetComponentsInChildren<Transform>())
            {
                if (t == hand) continue;
                bool leaf = t.childCount == 0;
                bool thumb = t.name.StartsWith("Daumen");
                float r = thumb ? 0.011f : 0.0095f;
                list.Add((t, Vector3.zero, r));
                if (leaf)
                {
                    list.Add((t, new Vector3(0f, 0.012f, 0f), 0.008f));  // подушечка
                    list.Add((t, new Vector3(0f, thumb ? 0.026f : 0.021f, 0f), 0.0065f)); // самый кончик (у большого длиннее)
                }
            }
        }

        /// <summary>Высота поверхности под точкой (стол или коллайдер-опора). false — под точкой ничего нет.</summary>
        public bool TryGetSurfaceHeight(Vector3 p, out float height)
        {
            height = float.NegativeInfinity;
            bool any = false;
            if (_hasDesk && p.x >= _deskBounds.min.x && p.x <= _deskBounds.max.x && p.z >= _deskBounds.min.z && p.z <= _deskBounds.max.z)
            {
                height = _deskTopY;
                any = true;
            }

            var ray = new Ray(new Vector3(p.x, p.y + 0.25f, p.z), Vector3.down);
            for (int i = 0; i < surfaceColliders.Count; i++)
            {
                Collider c = surfaceColliders[i];
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (ignoreBookSurfaces && bookColliders.Contains(c)) continue;
                if (c.Raycast(ray, out RaycastHit hit, 0.6f) && hit.point.y > height)
                {
                    height = hit.point.y;
                    any = true;
                }
            }
            return any;
        }

        /// <summary>Насколько сфера (p, radius) утоплена в поверхность (0 — не утоплена).</summary>
        public float Penetration(Vector3 p, float radius)
        {
            if (!TryGetSurfaceHeight(p, out float h)) return 0f;
            float below = h - p.y;
            if (below > maxDepth) return 0f; // точка под объектом/за краем, а не внутри его верхнего слоя
            return Mathf.Max(0f, h + radius + clearance - p.y);
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            Guard(InteractionHand.Left, leftHand, dt);
            Guard(InteractionHand.Right, rightHand, dt);
        }

        private void Guard(InteractionHand side, SimpleHandIK ik, float dt)
        {
            if (ik == null || ik.hand == null || ik.forearm == null || ik.upperArm == null) return;
            var list = _samples[(int)side];
            if (list.Count == 0) BuildSamples(side, ik);

            float worst = 0f;
            Vector3 worstPoint = ik.hand.position;
            Vector3 push = Vector3.zero;
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                if (s.t == null) continue;
                Vector3 p = s.t.position + s.t.rotation * s.localOffset; // смещения в метрах, без масштаба костей
                float pen = Penetration(p, s.radius);
                if (pen > worst) { worst = pen; worstPoint = p; LastWorstName[(int)side] = s.t.name; }
                Vector3 op = ObstaclePush(p, s.radius);
                if (op.sqrMagnitude > 1e-10f) AccumulatePush(ref push, op);
            }
            // Запястная часть предплечья (рукав) тоже не должна проходить сквозь часы/кружку: сдвиг кисти ≈ сдвиг точки / t.
            {
                Vector3 e = ik.forearm.position, w = ik.hand.position;
                for (int j = 0; j < 2; j++)
                {
                    float t = j == 0 ? 0.6f : 0.85f;
                    Vector3 op = ObstaclePush(Vector3.Lerp(e, w, t), Mathf.Lerp(ik.elbowRadius, ik.wristRadius, t));
                    if (op.sqrMagnitude > 1e-10f) AccumulatePush(ref push, op / t);
                }
            }
            if (push.magnitude > maxPush) push = push.normalized * maxPush;

            int k = (int)side;
            LastWorst[k] = worst;
            LastWorstPoint[k] = worstPoint;
            float target = Mathf.Min(worst, maxLift);
            // Подъём нарастает быстро (≈ за 2-3 кадра), гаснет плавно — без рывков и без дрожи на границе касания.
            // Глубже 1 см не терпим ни кадра: такой проход уже заметен, его закрываем сразу.
            _applied[k] = target >= _applied[k]
                ? Mathf.Max(Mathf.MoveTowards(_applied[k], target, riseSpeed * dt), target - 0.01f)
                : Mathf.Lerp(_applied[k], target, 1f - Mathf.Exp(-releaseSpeed * dt));
            float lift = _applied[k];

            // Боковой выталкивающий сдвиг — так же.
            float pl = push.magnitude, al = _appliedPush[k].magnitude;
            if (pl >= al)
            {
                Vector3 stepped = Vector3.MoveTowards(_appliedPush[k], push, riseSpeed * dt);
                _appliedPush[k] = (push - stepped).magnitude > 0.01f ? push - (push - stepped).normalized * 0.01f : stepped;
            }
            else
            {
                _appliedPush[k] = Vector3.Lerp(_appliedPush[k], push, 1f - Mathf.Exp(-releaseSpeed * dt));
            }
            Vector3 sidePush = _appliedPush[k];

            if (lift < 0.0003f && sidePush.sqrMagnitude < 0.0003f * 0.0003f)
            {
                // Кисть чистая, но предплечье (в т.ч. в анимации покоя) может лежать в столе — проворачиваем локоть.
                Vector3 e = ik.forearm.position, w = ik.hand.position;
                if (ArmPenetration(e, ik.elbowRadius) > 0f
                    || ArmPenetration(Vector3.Lerp(e, w, 0.4f), Mathf.Lerp(ik.elbowRadius, ik.wristRadius, 0.4f)) > 0f
                    || ArmPenetration(Vector3.Lerp(e, w, 0.7f), Mathf.Lerp(ik.elbowRadius, ik.wristRadius, 0.7f)) > 0f)
                {
                    ik.ForceSolveTo(w, ik.hand.rotation);
                }
                return;
            }

            Vector3 handPos = ik.hand.position;
            Quaternion handRot = ik.hand.rotation;
            Vector3? pivot = pivotProvider?.Invoke(side);

            if (pivot.HasValue)
            {
                // Поворачиваем кисть вокруг опоры так, чтобы самая утопленная точка поднялась на lift.
                Vector3 r = worstPoint - pivot.Value;
                Vector3 rh = new Vector3(r.x, 0f, r.z);
                float horiz = rh.magnitude;
                if (horiz > 0.01f)
                {
                    Vector3 axis = Vector3.Cross(rh / horiz, Vector3.up).normalized;
                    float ang = Mathf.Min(Mathf.Asin(Mathf.Clamp(lift / horiz, 0f, 0.95f)) * Mathf.Rad2Deg, maxPivotAngle);
                    Quaternion q = Quaternion.AngleAxis(ang, axis);
                    if ((pivot.Value + q * r).y < worstPoint.y) q = Quaternion.AngleAxis(-ang, axis);
                    float covered = horiz * Mathf.Sin(ang * Mathf.Deg2Rad);
                    handPos = pivot.Value + q * (handPos - pivot.Value);
                    handRot = q * handRot;
                    // Остаток, который поворотом не закрыть, — честно поднимаем.
                    handPos += Vector3.up * Mathf.Max(0f, lift - covered);
                }
                else
                {
                    handPos += Vector3.up * lift;
                }
            }
            else
            {
                handPos += Vector3.up * lift;
            }

            // Сдвиг от боковых препятствий (вверх-составляющая уже могла быть закрыта подъёмом).
            Vector3 extra = sidePush;
            if (lift > 0f && extra.y > 0f) extra.y = Mathf.Max(0f, extra.y - lift);
            handPos += extra;

            ik.ForceSolveTo(handPos, handRot);
        }
    }
}
