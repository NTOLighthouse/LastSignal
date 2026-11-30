using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using System.IO;
using UnityEditor;
#endif

namespace LastSignal
{
    public enum AuthoringHandSide
    {
        Right = 0,
        Left = 1
    }

    /// <summary>
    /// Инструмент ручной настройки поз кисти/пальцев. Вешается на FP_Hands (или любой объект рига).
    /// Edit Pose Mode: ProceduralFingerGrip и SimpleHandIK не трогают кисть/пальцы — вращайте кости в Scene View.
    /// В билде инструмент ничего не делает (EditModeActive всегда false).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HandPoseAuthoringTool : MonoBehaviour
    {
        [Header("Пресет и рука")]
        public HandGripPreset targetPreset;
        public AuthoringHandSide handSide = AuthoringHandSide.Right;

        [Tooltip("Необязательно: кость кисти правой руки (иначе определяется автоматически).")]
        public Transform rightHandBoneOverride;
        [Tooltip("Необязательно: кость кисти левой руки (иначе определяется автоматически).")]
        public Transform leftHandBoneOverride;

        [Header("Ручная настройка")]
        [Tooltip("Пока включено — игра НЕ перезаписывает вращения кисти и пальцев.")]
        public bool editPoseMode = false;

        [Header("Ползунки (применяются к базовой позе на момент 'Сбросить ползунки')")]
        public Vector3 flexAxis = Vector3.left;
        public Vector3 spreadAxis = Vector3.forward;
        [Range(-40f, 100f)] public float flexAll = 0f;
        public List<float> fingerFlex = new List<float>();
        public List<float> fingerSpread = new List<float>();
        public Vector3 wristEulerOffset = Vector3.zero;

        // --- runtime/editor state ---
        private static bool _editActive;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _editActive = false;
        }
        public static bool EditModeActive
        {
            get
            {
#if UNITY_EDITOR
                return _editActive;
#else
                return false;
#endif
            }
        }

        private readonly Dictionary<Transform, Quaternion> _baseline = new Dictionary<Transform, Quaternion>();
        private readonly List<Animator> _disabledAnimators = new List<Animator>();

        private void OnEnable() { RefreshEditState(); }
        private void OnDisable() { _editActive = false; RestoreAnimators(); }
        private void OnValidate() { RefreshEditState(); }

        private void RefreshEditState()
        {
#if UNITY_EDITOR
            _editActive = enabled && editPoseMode;
            if (_editActive)
            {
                if (Application.isPlaying) DisableAnimators();
                if (_baseline.Count == 0) CaptureBaseline();
            }
            else
            {
                RestoreAnimators();
            }
#else
            _editActive = false;
#endif
        }

        private void DisableAnimators()
        {
            Animator[] anims = transform.root.GetComponentsInChildren<Animator>(false);
            for (int i = 0; i < anims.Length; i++)
            {
                if (anims[i] != null && anims[i].enabled)
                {
                    anims[i].enabled = false;
                    _disabledAnimators.Add(anims[i]);
                }
            }
        }

        private void RestoreAnimators()
        {
            for (int i = 0; i < _disabledAnimators.Count; i++)
            {
                if (_disabledAnimators[i] != null) _disabledAnimators[i].enabled = true;
            }
            _disabledAnimators.Clear();
        }

        public Transform ResolveHandBone()
        {
            bool left = handSide == AuthoringHandSide.Left;
            Transform overrideBone = left ? leftHandBoneOverride : rightHandBoneOverride;
            if (overrideBone != null) return overrideBone;

            Transform root = transform.root;
            ProceduralFingerGrip[] grips = root.GetComponentsInChildren<ProceduralFingerGrip>(true);
            for (int i = 0; i < grips.Length; i++)
            {
                if (grips[i].isLeftHand == left && grips[i].handBone != null) return grips[i].handBone;
            }
            SimpleHandIK[] iks = root.GetComponentsInChildren<SimpleHandIK>(true);
            for (int i = 0; i < iks.Length; i++)
            {
                if (iks[i].isLeftHand == left && iks[i].hand != null) return iks[i].hand;
            }
            return null;
        }

        /// <summary>Корни пальцев = прямые дети кисти (без вспомогательных точек).</summary>
        public List<Transform> GetFingerRoots(Transform hand)
        {
            var bones = new List<Transform>();
            HandBoneUtil.Collect(hand, bones);
            var roots = new List<Transform>();
            for (int i = 0; i < bones.Count; i++)
            {
                if (bones[i] != hand && bones[i].parent == hand) roots.Add(bones[i]);
            }
            return roots;
        }

        public void CaptureBaseline()
        {
            _baseline.Clear();
            Transform hand = ResolveHandBone();
            if (hand == null) return;
            var bones = new List<Transform>();
            HandBoneUtil.Collect(hand, bones);
            for (int i = 0; i < bones.Count; i++) _baseline[bones[i]] = bones[i].localRotation;
        }

        public void ResetSliders()
        {
            flexAll = 0f;
            for (int i = 0; i < fingerFlex.Count; i++) fingerFlex[i] = 0f;
            for (int i = 0; i < fingerSpread.Count; i++) fingerSpread[i] = 0f;
            wristEulerOffset = Vector3.zero;
            CaptureBaseline();
        }

        public void ApplySliders()
        {
            Transform hand = ResolveHandBone();
            if (hand == null) return;
            if (_baseline.Count == 0) CaptureBaseline();

            List<Transform> roots = GetFingerRoots(hand);
            while (fingerFlex.Count < roots.Count) fingerFlex.Add(0f);
            while (fingerSpread.Count < roots.Count) fingerSpread.Add(0f);

            Vector3 fAxis = flexAxis.sqrMagnitude > 1e-6f ? flexAxis.normalized : Vector3.left;
            Vector3 sAxis = spreadAxis.sqrMagnitude > 1e-6f ? spreadAxis.normalized : Vector3.forward;

            if (_baseline.TryGetValue(hand, out Quaternion handBase))
                hand.localRotation = handBase * Quaternion.Euler(wristEulerOffset);

            var sub = new List<Transform>();
            for (int r = 0; r < roots.Count; r++)
            {
                sub.Clear();
                sub.Add(roots[r]);
                CollectSub(roots[r], sub);
                float flex = flexAll + fingerFlex[r];
                for (int i = 0; i < sub.Count; i++)
                {
                    if (!_baseline.TryGetValue(sub[i], out Quaternion b)) continue;
                    Quaternion q = b * Quaternion.AngleAxis(flex, fAxis);
                    if (i == 0) q = b * Quaternion.AngleAxis(fingerSpread[r], sAxis) * Quaternion.AngleAxis(flex, fAxis);
                    sub[i].localRotation = q;
                }
            }
        }

        private static void CollectSub(Transform t, List<Transform> list)
        {
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                string n = c.name.ToLowerInvariant();
                if (n.Contains("socket") || n.Contains("grip") || n.Contains("proxy")) continue;
                list.Add(c);
                CollectSub(c, list);
            }
        }

#if UNITY_EDITOR
        public void CaptureToPreset()
        {
            Transform hand = ResolveHandBone();
            if (hand == null || targetPreset == null)
            {
                Debug.LogWarning("[HandPoseAuthoringTool] Нет кисти или targetPreset.");
                return;
            }
            Undo.RecordObject(targetPreset, "Capture Hand Pose");
            targetPreset.isRightHand = handSide == AuthoringHandSide.Right;
            var bones = new List<Transform>();
            HandBoneUtil.Collect(hand, bones);
            for (int i = 0; i < bones.Count; i++)
            {
                targetPreset.SetEuler(HandBoneUtil.GetKey(hand, bones[i]), bones[i].localEulerAngles);
            }
            EditorUtility.SetDirty(targetPreset);
            AssetDatabase.SaveAssets();
            Debug.Log("[HandPoseAuthoringTool] Поза сохранена в " + targetPreset.name + " (" + bones.Count + " костей).");
            ResetSliders();
        }

        public void ApplyPresetPreview()
        {
            Transform hand = ResolveHandBone();
            if (hand == null || targetPreset == null) return;
            var bones = new List<Transform>();
            HandBoneUtil.Collect(hand, bones);
            for (int i = 0; i < bones.Count; i++)
            {
                if (targetPreset.TryGetEuler(HandBoneUtil.GetKey(hand, bones[i]), out Vector3 e))
                {
                    Undo.RecordObject(bones[i], "Apply Hand Preset");
                    bones[i].localEulerAngles = e;
                }
            }
            CaptureBaseline();
            SceneView.RepaintAll();
        }

        public void CreateNewPreset(string poseName)
        {
            const string dir = "Assets/Settings/HandGripPresets";
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (string.IsNullOrWhiteSpace(poseName)) poseName = "NewPose";
            string path = AssetDatabase.GenerateUniqueAssetPath(
                dir + "/" + poseName + (handSide == AuthoringHandSide.Right ? "_R" : "_L") + ".asset");
            var preset = ScriptableObject.CreateInstance<HandGripPreset>();
            preset.poseId = poseName;
            preset.isRightHand = handSide == AuthoringHandSide.Right;
            AssetDatabase.CreateAsset(preset, path);
            AssetDatabase.SaveAssets();
            Undo.RecordObject(this, "Assign preset");
            targetPreset = preset;
            EditorUtility.SetDirty(this);
            EditorGUIUtility.PingObject(preset);
        }
#endif
    }

#if UNITY_EDITOR
    [CustomEditor(typeof(HandPoseAuthoringTool))]
    public sealed class HandPoseAuthoringToolEditor : Editor
    {
        private string _newName = "Pencil";

        public override void OnInspectorGUI()
        {
            var tool = (HandPoseAuthoringTool)target;
            serializedObject.Update();

            EditorGUILayout.PropertyField(serializedObject.FindProperty("targetPreset"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("handSide"), new GUIContent("Рука"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("rightHandBoneOverride"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("leftHandBoneOverride"));

            EditorGUILayout.Space();
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("editPoseMode"),
                new GUIContent("Режим ручной настройки позы (Edit Pose Mode)"));
            if (EditorGUI.EndChangeCheck())
            {
                serializedObject.ApplyModifiedProperties();
                if (tool.editPoseMode) tool.CaptureBaseline();
            }

            Transform hand = tool.ResolveHandBone();
            if (hand == null)
            {
                EditorGUILayout.HelpBox("Кость кисти не найдена. Назначьте её в полях Override.", MessageType.Warning);
            }
            else
            {
                EditorGUILayout.LabelField("Кисть: " + hand.name);
                if (GUILayout.Button("Выбрать кисть в иерархии"))
                {
                    Selection.activeTransform = hand;
                    SceneView.FrameLastActiveSceneView();
                }
                foreach (Transform root in tool.GetFingerRoots(hand))
                {
                    if (GUILayout.Button("Выбрать палец: " + root.name)) Selection.activeTransform = root;
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Ползунки", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("flexAxis"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("spreadAxis"));

            EditorGUI.BeginChangeCheck();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("flexAll"), new GUIContent("Сгибание всех пальцев"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("wristEulerOffset"), new GUIContent("Поворот кисти (Euler)"));
            if (hand != null)
            {
                List<Transform> roots = tool.GetFingerRoots(hand);
                SerializedProperty flex = serializedObject.FindProperty("fingerFlex");
                SerializedProperty spread = serializedObject.FindProperty("fingerSpread");
                while (flex.arraySize < roots.Count) flex.InsertArrayElementAtIndex(flex.arraySize);
                while (spread.arraySize < roots.Count) spread.InsertArrayElementAtIndex(spread.arraySize);
                for (int i = 0; i < roots.Count; i++)
                {
                    SerializedProperty f = flex.GetArrayElementAtIndex(i);
                    SerializedProperty s = spread.GetArrayElementAtIndex(i);
                    f.floatValue = EditorGUILayout.Slider("Сгиб: " + roots[i].name, f.floatValue, -40f, 100f);
                    s.floatValue = EditorGUILayout.Slider("Разведение: " + roots[i].name, s.floatValue, -40f, 40f);
                }
            }
            bool slidersChanged = EditorGUI.EndChangeCheck();
            serializedObject.ApplyModifiedProperties();

            if (slidersChanged && tool.editPoseMode) tool.ApplySliders();
            if (!tool.editPoseMode)
            {
                EditorGUILayout.HelpBox("Включите Edit Pose Mode, чтобы ползунки и ручные повороты работали.", MessageType.Info);
            }
            if (GUILayout.Button("Сбросить ползунки (текущая поза = база)")) tool.ResetSliders();

            EditorGUILayout.Space();
            using (new EditorGUI.DisabledScope(tool.targetPreset == null))
            {
                if (GUILayout.Button("Захватить текущую позу из вьюпорта в пресет", GUILayout.Height(28)))
                    tool.CaptureToPreset();
                if (GUILayout.Button("Применить пресет к руке (Предпросмотр)", GUILayout.Height(28)))
                    tool.ApplyPresetPreview();
            }

            EditorGUILayout.Space();
            _newName = EditorGUILayout.TextField("Имя нового пресета", _newName);
            if (GUILayout.Button("Создать новый пустой пресет"))
                tool.CreateNewPreset(_newName);
        }
    }
#endif
}
