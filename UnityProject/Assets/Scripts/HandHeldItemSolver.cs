using UnityEngine;

namespace LastSignal
{
    /// <summary>
    /// Финальный шаг удержания предметов: выполняется ПОСЛЕ IK (20) и пальцев (30).
    /// Предмет, который держит рука, ставится строго по фактической позе кисти (hand * localPose),
    /// поэтому он никогда не «плывёт» рядом с пальцами — даже если IK не дотянулся или ограничил запястье.
    ///
    /// Контроллер рук каждый кадр (до IK) сообщает, что делать с предметом:
    ///  - Attach: предмет едет вместе с кистью (blend 0..1 — плавный захват/отпускание);
    ///  - Pin: предмет удерживается на месте в мире (пока рука тянется к нему — без телекинеза).
    /// Если в кадре команды не было, предмет не трогается.
    /// </summary>
    [DefaultExecutionOrder(35)]
    public sealed class HandHeldItemSolver : MonoBehaviour
    {
        private enum Mode { None, Attach, Pin }

        private sealed class Slot
        {
            public Mode mode;
            public Transform hand;
            public Transform item;
            public Vector3 localPos;
            public Quaternion localRot = Quaternion.identity;
            public float blend;
            public Vector3 pivotLocal; // точка предмета, вокруг которой он «проворачивается» при захвате/отпускании
            public Vector3 pinPos;
            public Quaternion pinRot = Quaternion.identity;
        }

        private readonly Slot[] _slots = { new Slot(), new Slot() };
        private readonly Transform[] _hands = new Transform[2];
        private readonly Quaternion[] _finalHandRot = { Quaternion.identity, Quaternion.identity };
        private readonly Vector3[] _finalHandPos = new Vector3[2];

        /// <summary>Поза кисти в конце прошлого кадра (после IK, охранника и пальцев).</summary>
        public bool TryGetFinalHandPose(InteractionHand side, out Vector3 pos, out Quaternion rot)
        {
            pos = _finalHandPos[(int)side];
            rot = _finalHandRot[(int)side];
            return _haveFinal[(int)side];
        }
        private readonly bool[] _haveFinal = new bool[2];

        /// <summary>Кости кистей, чью финальную (после IK и пальцев) позу нужно запоминать.</summary>
        public void SetHands(Transform left, Transform right)
        {
            _hands[(int)InteractionHand.Left] = left;
            _hands[(int)InteractionHand.Right] = right;
        }

        /// <summary>Поворот кисти в конце прошлого кадра (после IK) — для точного наведения предмета.</summary>
        public bool TryGetFinalHandRotation(InteractionHand side, out Quaternion rot)
        {
            rot = _finalHandRot[(int)side];
            return _haveFinal[(int)side];
        }

        /// <summary>Предмет следует за кистью: item = hand * (localPos, localRot), смешано с собственной позой предмета по blend.</summary>
        public void Attach(InteractionHand side, Transform hand, Transform item, Vector3 localPos, Quaternion localRot, float blend)
            => Attach(side, hand, item, localPos, localRot, blend, Vector3.zero);

        /// <param name="pivotLocal">Точка в пространстве предмета (например, место хвата пальцами): при частичном blend
        /// предмет поворачивается вокруг неё, а не вокруг своего центра — пальцы не «проскальзывают» по предмету.</param>
        public void Attach(InteractionHand side, Transform hand, Transform item, Vector3 localPos, Quaternion localRot, float blend, Vector3 pivotLocal)
        {
            Slot s = _slots[(int)side];
            s.mode = item != null && hand != null && blend > 0.0001f ? Mode.Attach : Mode.None;
            s.hand = hand;
            s.item = item;
            s.localPos = localPos;
            s.localRot = localRot;
            s.blend = Mathf.Clamp01(blend);
            s.pivotLocal = pivotLocal;
        }

        /// <summary>Предмет удерживается в мировой позе (например, лежит, пока к нему тянется рука).</summary>
        public void Pin(InteractionHand side, Transform item, Vector3 worldPos, Quaternion worldRot)
        {
            Slot s = _slots[(int)side];
            s.mode = item != null ? Mode.Pin : Mode.None;
            s.item = item;
            s.pinPos = worldPos;
            s.pinRot = worldRot;
        }

        public void Clear(InteractionHand side) => _slots[(int)side].mode = Mode.None;

        private void LateUpdate()
        {
            for (int h = 0; h < _hands.Length; h++)
            {
                if (_hands[h] == null) continue;
                _finalHandRot[h] = _hands[h].rotation;
                _finalHandPos[h] = _hands[h].position;
                _haveFinal[h] = true;
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                Slot s = _slots[i];
                if (s.item == null) { s.mode = Mode.None; continue; }

                switch (s.mode)
                {
                    case Mode.Attach:
                        if (s.hand == null) break;
                        Vector3 p = s.hand.TransformPoint(s.localPos);
                        Quaternion r = s.hand.rotation * s.localRot;
                        if (s.blend >= 0.999f)
                        {
                            s.item.SetPositionAndRotation(p, r);
                        }
                        else
                        {
                            // Смешиваем позу через точку хвата: она едет по прямой, а предмет проворачивается вокруг неё.
                            Vector3 pivotOwn = s.item.TransformPoint(s.pivotLocal);
                            Vector3 pivotHand = p + r * Vector3.Scale(s.item.lossyScale, s.pivotLocal);
                            Quaternion rot = Quaternion.Slerp(s.item.rotation, r, s.blend);
                            Vector3 pivot = Vector3.Lerp(pivotOwn, pivotHand, s.blend);
                            s.item.SetPositionAndRotation(pivot - rot * Vector3.Scale(s.item.lossyScale, s.pivotLocal), rot);
                        }
                        break;

                    case Mode.Pin:
                        s.item.SetPositionAndRotation(s.pinPos, s.pinRot);
                        break;
                }

                // Команда действует один кадр — контроллер обязан повторять её, пока предмет в руке.
                s.mode = Mode.None;
            }
        }
    }
}
