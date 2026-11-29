using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using LastSignal.SwitchboardSystem;

namespace LastSignal.EditorTools
{
    public static class MainMenuSceneBuilder
    {
        private const string MainMenuPath = "Assets/Scenes/MainMenu.unity";
        private const string SampleScenePath = "Assets/Scenes/SampleScene.unity";

        // ВАЖНО: BookHandsIKController НЕ удаляем! Он управляет IK рук для шнуров, радио и торса.
        private static readonly HashSet<string> StoryTypesToRemove = new HashSet<string>(StringComparer.Ordinal)
        {
            "NightSessionManager",
            "DialogueRunner",
            "SwitchboardLineRouter",
            "StoryFlagsState",
            "IntermissionAndEndingUI",
            "SubtitleDialogueUI",
            "HeadphonesActionController",
            "LogbookPencilAnimator",
            "LetterInteraction",
            // Отключаем интерактив книги, чтобы осталась закрытым декоративным пропом
            "BookInspectController",
            "LogbookSpreadController",
            "LogbookSubscribersPage",
            "LogbookNotesPage"
        };

        private static readonly string[] StoryObjectNamePatterns =
        {
            "Subtitle",
            "Intermission",
            "Ending",
            "NightSession",
            "DialogueRunner",
            "StorySystem",
            "StoryManager",
            "StoryFlags",
            "DebugOverlay",
            "DebugMenu"
        };

        [MenuItem("Tools/Last Signal/Setup MainMenu Scene")]
        public static void SetupMainMenuScene()
        {
            if (!File.Exists(SampleScenePath))
            {
                Debug.LogError($"[MainMenuSceneBuilder] SampleScene не найдена по пути: {SampleScenePath}");
                return;
            }

            if (!File.Exists(MainMenuPath))
            {
                Debug.LogError($"[MainMenuSceneBuilder] MainMenu не найдена по пути: {MainMenuPath}");
                return;
            }

            var report = new StringBuilder();
            report.AppendLine("=== MainMenuSceneBuilder Report ===");

            // 1. Всегда пересобираем MainMenu.unity полным копированием файла SampleScene.unity
            //    (сохраняем meta/GUID MainMenu.unity, SampleScene.unity НЕ трогаем),
            //    чтобы 100% сохранились все внутренние ссылки FP_Hands / IK / Switchboard / CameraHandFollow.
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string srcAbs = Path.Combine(projectRoot, SampleScenePath);
            string dstAbs = Path.Combine(projectRoot, MainMenuPath);

            File.Copy(srcAbs, dstAbs, overwrite: true);
            AssetDatabase.ImportAsset(MainMenuPath, ImportAssetOptions.ForceUpdate);
            Scene menuScene = EditorSceneManager.OpenScene(MainMenuPath, OpenSceneMode.Single);
            report.AppendLine("[1] MainMenu.unity пересобрана полным копированием SampleScene.unity (все ссылки FP_Hands и IK сохранены).");

            // 2. Удаляем сюжетные компоненты и дебаг-хелперы (BookHandsIKController сохраняем!).
            int removedComponents = RemoveStoryAndDebugComponents(menuScene, report);
            report.AppendLine($"[2] Удалено сюжетных/дебаг компонентов: {removedComponents}");

            // 3. Выключаем сюжетные UI-оверлеи и письмо (UI_StoryCanvas оставляем ради DiegeticCursor).
            DisableStoryUIAndLetter(menuScene, report);

            // 4. Настраиваем книгу как закрытый декоративный проп ровно НА столешнице.
            SetupClosedBookProp(menuScene, report);

            // 5. Очищаем коммутатор: все 10 ламп Off, никаких надписей «СТАРТ», шнуры полностью интерактивны.
            SetupCleanSwitchboard(menuScene, report);

            // 6. Настраиваем наушники справа на столе как кнопку старта игры (MainMenuHeadphonesStart).
            SetupHeadphonesStartButton(menuScene, report);

            // 7. Сохраняем ТОЛЬКО MainMenu.unity.
            EditorSceneManager.MarkSceneDirty(menuScene);
            EditorSceneManager.SaveScene(menuScene, MainMenuPath);

            // 8. Настраиваем EditorBuildSettings: 0 = MainMenu.unity, 1 = SampleScene.unity.
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(MainMenuPath, true),
                new EditorBuildSettingsScene(SampleScenePath, true)
            };
            report.AppendLine("[8] Build Settings обновлены: 0 = Assets/Scenes/MainMenu.unity, 1 = Assets/Scenes/SampleScene.unity.");

            Debug.Log(report.ToString());
        }

        private static int RemoveStoryAndDebugComponents(Scene scene, StringBuilder report)
        {
            int count = 0;
            var toDestroy = new List<Component>();

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                MonoBehaviour[] behaviours = root.GetComponentsInChildren<MonoBehaviour>(true);
                foreach (MonoBehaviour mb in behaviours)
                {
                    if (mb == null)
                    {
                        continue;
                    }

                    Type t = mb.GetType();
                    string typeName = t.Name;

                    bool isStory = StoryTypesToRemove.Contains(typeName);
                    bool isDebugHelper = (t.Namespace == null || t.Namespace.StartsWith("LastSignal", StringComparison.Ordinal)) &&
                                         (typeName.IndexOf("Debug", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                          typeName.IndexOf("Cheat", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (isStory || isDebugHelper)
                    {
                        toDestroy.Add(mb);
                        report.AppendLine($"  - Remove component: {typeName} on '{GetHierarchyPath(mb.transform)}'");
                    }
                }
            }

            foreach (Component comp in toDestroy)
            {
                if (comp != null)
                {
                    UnityEngine.Object.DestroyImmediate(comp);
                    count++;
                }
            }

            return count;
        }

        private static void DisableStoryUIAndLetter(Scene scene, StringBuilder report)
        {
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                Transform[] allTransforms = root.GetComponentsInChildren<Transform>(true);
                foreach (Transform tr in allTransforms)
                {
                    if (tr == null)
                    {
                        continue;
                    }

                    string n = tr.name;

                    if (n.IndexOf("Letter", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        if (tr.gameObject.activeSelf)
                        {
                            tr.gameObject.SetActive(false);
                            report.AppendLine($"  - Disabled Letter object: '{GetHierarchyPath(tr)}'");
                        }
                        continue;
                    }

                    if (n.Equals("UI_StoryCanvas", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!tr.gameObject.activeSelf)
                        {
                            tr.gameObject.SetActive(true);
                        }
                        continue;
                    }

                    for (int i = 0; i < StoryObjectNamePatterns.Length; i++)
                    {
                        if (n.IndexOf(StoryObjectNamePatterns[i], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (tr.gameObject.activeSelf)
                            {
                                tr.gameObject.SetActive(false);
                                report.AppendLine($"  - Disabled Story/UI object: '{GetHierarchyPath(tr)}'");
                            }
                            break;
                        }
                    }
                }
            }
        }

        private static void SetupClosedBookProp(Scene scene, StringBuilder report)
        {
            Transform logbookRoot = null;
            float deskTopY = 0.7080f;

            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (tr.name.Equals("Logbook_Root.001", StringComparison.OrdinalIgnoreCase))
                    {
                        logbookRoot = tr;
                    }
                    else if (tr.name.Equals("Desk.001", StringComparison.OrdinalIgnoreCase))
                    {
                        Renderer dr = tr.GetComponent<Renderer>();
                        if (dr != null)
                        {
                            deskTopY = dr.bounds.max.y;
                        }
                    }
                }
            }

            if (logbookRoot == null)
            {
                report.AppendLine("[4] WARNING: Logbook_Root.001 не найден.");
                return;
            }

            foreach (Collider col in logbookRoot.GetComponentsInChildren<Collider>(true))
            {
                col.enabled = false;
            }

            foreach (MonoBehaviour mb in logbookRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                string typeName = mb.GetType().Name;
                if (typeName.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    typeName.IndexOf("Hover", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mb.enabled = false;
                }
            }

            string[] openParts =
            {
                "Logbook_Cover.001",
                "Logbook_Page_Left.001",
                "Logbook_Page_Right.001",
                "Logbook_PageBlock.001",
                "Logbook_Bookmark.001"
            };
            foreach (string partName in openParts)
            {
                Transform part = logbookRoot.Find(partName);
                if (part != null && part.gameObject.activeSelf)
                {
                    part.gameObject.SetActive(false);
                }
            }

            Material coverMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/FullScene/Textures/M_Book_Cover.mat");
            Material pageEdgeMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/FullScene/Textures/M_Book_PageEdge.mat");
            Material ribbonMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/FullScene/Textures/M_Book_Ribbon.mat");

            Transform existingClosed = logbookRoot.Find("ClosedLogbook_Prop");
            if (existingClosed != null)
            {
                UnityEngine.Object.DestroyImmediate(existingClosed.gameObject);
            }

            GameObject closedRoot = new GameObject("ClosedLogbook_Prop");
            closedRoot.transform.SetParent(logbookRoot, false);

            Vector3 bookPos = logbookRoot.position;
            closedRoot.transform.position = new Vector3(bookPos.x + 0.02f, deskTopY + 0.0005f, bookPos.z - 0.01f);
            closedRoot.transform.rotation = Quaternion.Euler(0f, -8f, 0f);
            closedRoot.transform.localScale = Vector3.one;

            const float width = 0.166f;
            const float length = 0.226f;
            const float coverThick = 0.0038f;
            const float pagesThick = 0.0175f;
            const float totalThick = coverThick * 2f + pagesThick;

            CreateBookPart(closedRoot.transform, "BottomCover",
                new Vector3(0f, coverThick * 0.5f, 0f),
                new Vector3(width, coverThick, length), coverMat);

            CreateBookPart(closedRoot.transform, "PageBlock",
                new Vector3(0.002f, coverThick + pagesThick * 0.5f, 0f),
                new Vector3(width - 0.009f, pagesThick, length - 0.008f), pageEdgeMat);

            CreateBookPart(closedRoot.transform, "TopCover",
                new Vector3(0f, coverThick + pagesThick + coverThick * 0.5f, 0f),
                new Vector3(width, coverThick, length), coverMat);

            CreateBookPart(closedRoot.transform, "Spine",
                new Vector3(-width * 0.5f + 0.0035f, totalThick * 0.5f, 0f),
                new Vector3(0.007f, totalThick + 0.0006f, length), coverMat);

            CreateBookPart(closedRoot.transform, "RibbonTail",
                new Vector3(0.018f, 0.0012f, -length * 0.5f - 0.018f),
                new Vector3(0.009f, 0.0016f, 0.042f), ribbonMat);

            Bounds closedBounds = new Bounds();
            bool hasBounds = false;
            foreach (Renderer r in closedRoot.GetComponentsInChildren<Renderer>(true))
            {
                if (!hasBounds) { closedBounds = r.bounds; hasBounds = true; }
                else { closedBounds.Encapsulate(r.bounds); }
            }

            report.AppendLine($"[4] Закрытая книга 'ClosedLogbook_Prop' на столе: deskTopY={deskTopY:F4}, bookMinY={closedBounds.min.y:F4}, bookMaxY={closedBounds.max.y:F4}");
        }

        private static void CreateBookPart(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = Quaternion.identity;
            part.transform.localScale = localScale;

            Collider col = part.GetComponent<Collider>();
            if (col != null)
            {
                UnityEngine.Object.DestroyImmediate(col);
            }

            Renderer rend = part.GetComponent<Renderer>();
            if (rend != null && mat != null)
            {
                rend.sharedMaterial = mat;
            }
        }

        private static void SetupCleanSwitchboard(Scene scene, StringBuilder report)
        {
            SwitchboardInteractor interactor = UnityEngine.Object.FindAnyObjectByType<SwitchboardInteractor>();
            if (interactor == null)
            {
                report.AppendLine("[5] WARNING: SwitchboardInteractor не найден в MainMenu.unity!");
                return;
            }

            MainMenuSwitchboardController menuCtrl = interactor.GetComponent<MainMenuSwitchboardController>();
            if (menuCtrl == null)
            {
                menuCtrl = interactor.gameObject.AddComponent<MainMenuSwitchboardController>();
            }

            SerializedObject ctrlSo = new SerializedObject(menuCtrl);
            ctrlSo.FindProperty("interactor").objectReferenceValue = interactor;
            ctrlSo.ApplyModifiedPropertiesWithoutUndo();

            // Гасим ВСЕ 10 сигнальных ламп (ни одна не горит и не мигает)
            PortIndicator[] indicators = UnityEngine.Object.FindObjectsByType<PortIndicator>(FindObjectsInactive.Include);
            foreach (PortIndicator ind in indicators)
            {
                SerializedObject so = new SerializedObject(ind);
                SerializedProperty stateProp = so.FindProperty("currentState");
                if (stateProp != null)
                {
                    stateProp.enumValueIndex = (int)IndicatorState.Off;
                    so.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            report.AppendLine($"[5] Коммутатор очищен: все {indicators.Length} ламп выключены (Off), надписи «СТАРТ» нет, шнуры интерактивны.");
        }

        private static void SetupHeadphonesStartButton(Scene scene, StringBuilder report)
        {
            Transform headphonesRoot = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                foreach (Transform tr in root.GetComponentsInChildren<Transform>(true))
                {
                    if (tr.name.Equals("Headphones_Root.001", StringComparison.OrdinalIgnoreCase))
                    {
                        headphonesRoot = tr;
                        break;
                    }
                }
                if (headphonesRoot != null) break;
            }

            if (headphonesRoot == null)
            {
                report.AppendLine("[6] WARNING: Headphones_Root.001 не найдены в сцене!");
                return;
            }

            // Убеждаемся, что коллайдеры на наушниках включены
            Collider[] cols = headphonesRoot.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                cols[i].enabled = true;
            }

            // Отключаем старый сюжетный WorldHoverLabel (если есть), чтобы не мешал нашей подсказке «Надеть наушники»
            foreach (MonoBehaviour mb in headphonesRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb != null && mb.GetType().Name.Equals("WorldHoverLabel", StringComparison.Ordinal))
                {
                    mb.enabled = false;
                }
            }

            // Убеждаемся, что на наушниках есть MeshOutlineHighlighter для подсветки контура при наведении
            bool hasOutline = false;
            foreach (MonoBehaviour mb in headphonesRoot.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb != null && mb.GetType().Name.IndexOf("Outline", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hasOutline = true;
                    break;
                }
            }

            if (!hasOutline)
            {
                Type outlineType = FindTypeByName("MeshOutlineHighlighter");
                if (outlineType != null)
                {
                    headphonesRoot.gameObject.AddComponent(outlineType);
                    hasOutline = true;
                }
            }

            // Вешаем PrologueLoadingOverlay и MainMenuHeadphonesStart
            PrologueLoadingOverlay prologueOverlay = headphonesRoot.GetComponent<PrologueLoadingOverlay>();
            if (prologueOverlay == null)
            {
                prologueOverlay = headphonesRoot.gameObject.AddComponent<PrologueLoadingOverlay>();
            }

            Texture2D bgTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/UI/PrologueBg.png");
            if (bgTex != null)
            {
                SerializedObject po = new SerializedObject(prologueOverlay);
                po.FindProperty("prologueArt").objectReferenceValue = bgTex;
                po.ApplyModifiedPropertiesWithoutUndo();
            }

            MainMenuHeadphonesStart startBtn = headphonesRoot.GetComponent<MainMenuHeadphonesStart>();
            if (startBtn == null)
            {
                startBtn = headphonesRoot.gameObject.AddComponent<MainMenuHeadphonesStart>();
            }

            SwitchboardInteractor interactor = UnityEngine.Object.FindAnyObjectByType<SwitchboardInteractor>();
            SerializedObject so = new SerializedObject(startBtn);
            so.FindProperty("gameplaySceneName").stringValue = "SampleScene";
            so.FindProperty("hoverPromptText").stringValue = "Надеть наушники";
            so.FindProperty("fadeDuration").floatValue = 0.6f;
            so.FindProperty("prologueOverlay").objectReferenceValue = prologueOverlay;
            so.FindProperty("switchboardInteractor").objectReferenceValue = interactor;
            so.ApplyModifiedPropertiesWithoutUndo();

            report.AppendLine($"[6] Наушники '{GetHierarchyPath(headphonesRoot)}' настроены как кнопка старта с PrologueLoadingOverlay (colliders={cols.Length}, outline={hasOutline}, bgArt={(bgTex != null)}).");
        }

        private static Type FindTypeByName(string typeName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch { continue; }

                for (int i = 0; i < types.Length; i++)
                {
                    if (types[i].Name.Equals(typeName, StringComparison.Ordinal))
                    {
                        return types[i];
                    }
                }
            }
            return null;
        }

        private static string GetHierarchyPath(Transform tr)
        {
            var stack = new Stack<string>();
            while (tr != null)
            {
                stack.Push(tr.name);
                tr = tr.parent;
            }
            return string.Join("/", stack);
        }
    }
}
