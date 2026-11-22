using System;
using System.IO;
using System.Linq;
using MotionMind.Study;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

namespace MotionMind.Editor
{
    public static class MemorabilityStudySetup
    {
        public const string ScenePath = "Assets/Scenes/QuestMemorabilityStudy.unity";

        [MenuItem("Tools/MotionMind/Configure Quest Camera Access")]
        public static void ConfigureQuestCameraAccess()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before configuring Quest camera access.");
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var config = OVRProjectConfig.CachedProjectConfig;
            if (config == null) throw new InvalidOperationException("Wait for Meta XR to finish importing, then retry.");
            config.insightPassthroughSupport = OVRProjectConfig.FeatureSupport.Supported;
            config.isPassthroughCameraAccessEnabled = true;
            OVRProjectConfig.CommitProjectConfig(config);

            EditorSceneManager.OpenScene(ScenePath);
            var manager = UnityEngine.Object.FindFirstObjectByType<OVRManager>();
            if (manager == null) throw new InvalidOperationException("The study scene's Quest camera rig is missing.");
            var serializedManager = new SerializedObject(manager);
            var permission = serializedManager.FindProperty("requestPassthroughCameraAccessPermissionOnStartup");
            if (permission == null) throw new InvalidOperationException("The installed Meta Core SDK lacks camera permission support.");
            permission.boolValue = true;
            serializedManager.ApplyModifiedPropertiesWithoutUndo();
            PrefabUtility.RecordPrefabInstancePropertyModifications(manager);
            EditorSceneManager.SaveScene(manager.gameObject.scene);
            AssetDatabase.SaveAssets();

            Debug.Log("MOTIONMIND_MRUK_CONFIGURED: " + typeof(Meta.XR.PassthroughCameraAccess).FullName +
                " installed; project camera capability and study permission request enabled. Verify raw frames over Link separately.");
        }

        public static void ConfigureQuestCameraAccessAndCheck()
        {
            ConfigureQuestCameraAccess();
            MemorabilityStudyChecks.Run();
            QuestManipulationChecks.Run();
        }

        [MenuItem("Tools/MotionMind/Create Memorability Study Scene")]
        public static void CreateScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before creating the study scene.");
            if (File.Exists(ScenePath)) throw new InvalidOperationException("The study scene already exists. Open it rather than overwriting a configured study scene.");
            var scene = EditorSceneManager.OpenScene(QuestProjectSetup.LinkScene);
            var legacy = new[] { typeof(Initialization), typeof(choseModalityOrder), typeof(changeReferent),
                typeof(changeReferentsSphere), typeof(changeToIdle), typeof(backToIdleSphere), typeof(changeModality),
                typeof(changeBanner_Referent), typeof(Panel1Script), typeof(setupOrders), typeof(gazeTracking),
                typeof(eyeTrackingDate), typeof(QuestSessionStatus), typeof(QuestObjectManipulation) };
            foreach (var root in scene.GetRootGameObjects())
            foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (component != null && legacy.Contains(component.GetType())) component.enabled = false;
            var selector = UnityEngine.Object.FindObjectOfType<choseModalityOrder>(true);
            if (selector != null) selector.gameObject.SetActive(false);
            var popup = GameObject.Find("popupPanel");
            if (popup != null) popup.GetComponent<Text>().enabled = false;

            var studyObject = new GameObject("Gesture memorability study");
            var study = studyObject.AddComponent<MemorabilityStudyController>();
            study.phaseLabel = GameObject.Find("Modality").GetComponent<Text>();
            study.promptLabel = GameObject.Find("Referent").GetComponent<Text>();
            study.cube = GameObject.Find("Cube").GetComponent<Animator>();
            study.sphere = GameObject.Find("Sphere").GetComponent<Animator>();
            study.requiresHeadset = true;
            study.phaseLabel.text = "Waiting for the researcher";
            study.promptLabel.text = "Please wait for session setup.";

            var canvasObject = new GameObject("Gesture tutorial display", typeof(RectTransform), typeof(Canvas));
            canvasObject.transform.SetParent(Camera.main.transform, false);
            canvasObject.transform.localPosition = new Vector3(0, 0.08f, 1.3f);
            canvasObject.transform.localRotation = Quaternion.identity;
            canvasObject.transform.localScale = Vector3.one * 0.001f;
            var canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = Camera.main;
            var canvasRect = canvasObject.GetComponent<RectTransform>();
            canvasRect.sizeDelta = new Vector2(960, 540);
            var imageObject = new GameObject("Tutorial video", typeof(RectTransform), typeof(RawImage));
            imageObject.transform.SetParent(canvasObject.transform, false);
            var imageRect = imageObject.GetComponent<RectTransform>();
            imageRect.anchorMin = Vector2.zero; imageRect.anchorMax = Vector2.one;
            imageRect.offsetMin = imageRect.offsetMax = Vector2.zero;
            study.tutorialSurface = imageObject.GetComponent<RawImage>();
            study.tutorialSurface.raycastTarget = false;
            EditorSceneManager.SaveScene(scene, ScenePath);
            if (!EditorBuildSettings.scenes.Any(item => item.path == ScenePath))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Concat(new[] { new EditorBuildSettingsScene(ScenePath, true) }).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("MOTIONMIND_MEMORABILITY_SCENE_OK: separate WoZ study scene created; practice scenes unchanged.");
        }

        internal static void OpenQuestStudyScene()
        {
            if (!File.Exists(ScenePath)) CreateScene();
            var general = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(UnityEditor.BuildTargetGroup.Standalone);
            general.InitManagerOnStart = true;
            EditorUtility.SetDirty(general);
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("Tools/MotionMind/Run Memorability Study")]
        public static void RunStudy()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before starting a new study run.");
            OpenQuestStudyScene();
            MemorabilityStudyOperator.Open();
            EditorApplication.isPlaying = true;
            QuestCameraPreview.OpenForStudy();
        }
    }
}
