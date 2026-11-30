using System;
using System.Collections.Generic;
using UnityEngine;

namespace LastSignal
{
    /// <summary>Локальные углы одной кости. boneName = путь относительно кости кисти (или "@Wrist" для самой кисти).</summary>
    [Serializable]
    public struct BonePoseEntry
    {
        public string boneName;
        public Vector3 localEulerAngles;
    }

    /// <summary>
    /// Пресет позы кисти и пальцев (одна рука). Создаётся/редактируется через HandPoseAuthoringTool на FP_Hands.
    /// </summary>
    [CreateAssetMenu(fileName = "HandGripPreset", menuName = "LastSignal/Hand Grip Preset")]
    public sealed class HandGripPreset : ScriptableObject
    {
        public const string WristKey = "@Wrist";

        [Tooltip("Идентификатор позы: Idle, Pencil, Plug, RadioKnob, Book, Letter, Headphones...")]
        public string poseId = "Idle";
        public bool isRightHand = true;

        [Header("Смещение/поворот кисти относительно таргета (локально к таргету)")]
        public Vector3 handPositionOffset;
        public Vector3 handRotationOffsetEuler;

        [Header("Углы костей (запястье + все фаланги)")]
        public List<BonePoseEntry> bonePoses = new List<BonePoseEntry>();

        public bool TryGetEuler(string boneName, out Vector3 euler)
        {
            if (bonePoses != null)
            {
                for (int i = 0; i < bonePoses.Count; i++)
                {
                    if (bonePoses[i].boneName == boneName)
                    {
                        euler = bonePoses[i].localEulerAngles;
                        return true;
                    }
                }
            }
            euler = Vector3.zero;
            return false;
        }

        public void SetEuler(string boneName, Vector3 euler)
        {
            if (bonePoses == null) bonePoses = new List<BonePoseEntry>();
            for (int i = 0; i < bonePoses.Count; i++)
            {
                if (bonePoses[i].boneName == boneName)
                {
                    bonePoses[i] = new BonePoseEntry { boneName = boneName, localEulerAngles = euler };
                    return;
                }
            }
            bonePoses.Add(new BonePoseEntry { boneName = boneName, localEulerAngles = euler });
        }
    }

    /// <summary>Автоопределение костей по иерархии кисти (без хардкода скелета).</summary>
    public static class HandBoneUtil
    {
        public static string GetKey(Transform hand, Transform bone)
        {
            if (bone == hand) return HandGripPreset.WristKey;
            var stack = new List<string>();
            Transform t = bone;
            while (t != null && t != hand)
            {
                stack.Add(t.name);
                t = t.parent;
            }
            stack.Reverse();
            return string.Join("/", stack);
        }

        /// <summary>Кисть + все потомки (фаланги всех пальцев), в порядке обхода в глубину.</summary>
        public static void Collect(Transform hand, List<Transform> result)
        {
            result.Clear();
            if (hand == null) return;
            result.Add(hand);
            CollectChildren(hand, result);
        }

        private static void CollectChildren(Transform t, List<Transform> result)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                // Вспомогательные точки (сокет карандаша, гриппы) — не кости пальцев
                string n = c.name.ToLowerInvariant();
                if (n.Contains("socket") || n.Contains("grip") || n.Contains("proxy")) continue;
                result.Add(c);
                CollectChildren(c, result);
            }
        }
    }
}
