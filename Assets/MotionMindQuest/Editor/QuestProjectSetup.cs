using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace MotionMind.Editor
{
    public static class QuestProjectSetup
    {
        public const string DesktopScene = "Assets/Scenes/ElicitationDesktop.unity";
        public const string LinkScene = "Assets/Scenes/ElicitationQuestLink.unity";
        public const string ManipulationScene = "Assets/Scenes/QuestObjectManipulation.unity";

        public static void Configure()
        {
            if (!File.Exists(".motionmind-migration"))
                throw new InvalidOperationException("Run setup only in the isolated migration project.");

            PlayerSettings.colorSpace = ColorSpace.Linear;
            PlayerSettings.runInBackground = true;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64,
                new[] { UnityEngine.Rendering.GraphicsDeviceType.Direct3D11 });
            var player = new SerializedObject(Unsupported.GetSerializedAssetInterfaceSingleton("PlayerSettings"));
            var input = player.FindProperty("activeInputHandler");
            if (input != null) { input.intValue = 2; player.ApplyModifiedPropertiesWithoutUndo(); }

            ConfigureLoader();
            EnsureTextResources();
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/ElicitationScene.unity");
            DisableLegacyDeviceComponents(scene);
            if (Camera.main == null) throw new InvalidOperationException("Study camera not found.");
            Camera.main.gameObject.AddComponent<QuestSessionStatus>();
            EditorSceneManager.SaveScene(scene, DesktopScene);

            var oldCamera = Camera.main;
            var prefabPath = AssetDatabase.FindAssets("OVRCameraRig t:Prefab")
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(path => path.EndsWith("/OVRCameraRig.prefab", StringComparison.Ordinal));
            if (prefabPath == null) throw new InvalidOperationException("Meta XR camera rig prefab not found.");
            var rigObject = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            rigObject.name = "Quest Link Camera Rig";
            var rig = rigObject.GetComponent<OVRCameraRig>();
            var manager = rigObject.GetComponent<OVRManager>();
            if (manager == null) manager = rigObject.AddComponent<OVRManager>();
            manager.trackingOriginType = OVRManager.TrackingOrigin.EyeLevel;
            manager.isInsightPassthroughEnabled = true;
            rig.usePerEyeCameras = false;
            var camera = rig.centerEyeAnchor.GetComponent<Camera>();
            if (camera == null) throw new InvalidOperationException("Meta XR center-eye camera not found.");
            camera.CopyFrom(oldCamera);
            camera.tag = "MainCamera";
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0, 0, 0, 0);
            oldCamera.enabled = false;
            oldCamera.tag = "Untagged";
            var oldListener = oldCamera.GetComponent<AudioListener>();
            if (oldListener != null) oldListener.enabled = false;
            oldCamera.transform.SetParent(rig.centerEyeAnchor, false);
            oldCamera.transform.localPosition = Vector3.zero;
            oldCamera.transform.localRotation = Quaternion.identity;
            foreach (var canvas in UnityEngine.Object.FindObjectsOfType<Canvas>(true))
                if (canvas.renderMode != RenderMode.ScreenSpaceOverlay) canvas.worldCamera = camera;
            var passthrough = rigObject.AddComponent<OVRPassthroughLayer>();
            passthrough.overlayType = OVROverlay.OverlayType.Underlay;
            passthrough.textureOpacity = 1;
            var status = oldCamera.GetComponent<QuestSessionStatus>();
            status.requiresHeadset = true;
            status.requiresPassthrough = true;
            EnsureHands(rig);
            EditorSceneManager.SaveScene(scene, LinkScene);
            EditorBuildSettings.scenes = new[] {
                new EditorBuildSettingsScene(LinkScene, true),
                new EditorBuildSettingsScene(DesktopScene, true),
                new EditorBuildSettingsScene(ManipulationScene, true)
            };
            if (File.Exists(MemorabilityStudySetup.ScenePath))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Concat(new[] {
                    new EditorBuildSettingsScene(MemorabilityStudySetup.ScenePath, true)
                }).ToArray();
            AssetDatabase.SaveAssets();
            ValidateScene(scene);
            CreateManipulationScene();
            File.WriteAllText(".motionmind-configured", "Unity " + Application.unityVersion + " / Quest Link / Meta XR 74.0.2");
            Debug.Log("MOTIONMIND_SETUP_OK: desktop and Quest Link scenes configured.");
        }

        public static void CreateManipulationScene()
        {
            if (!File.Exists(".motionmind-migration")) throw new InvalidOperationException("Migration copy required.");
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play before creating manipulation scene.");
            var scene = EditorSceneManager.OpenScene(LinkScene);
            var rig = UnityEngine.Object.FindObjectOfType<OVRCameraRig>();
            if (rig == null) throw new InvalidOperationException("Quest rig missing.");
            var trialTypes = new[] { typeof(Initialization), typeof(choseModalityOrder), typeof(changeReferent),
                typeof(changeReferentsSphere), typeof(changeToIdle), typeof(backToIdleSphere),
                typeof(changeModality), typeof(changeBanner_Referent), typeof(Panel1Script),
                typeof(setupOrders), typeof(gazeTracking), typeof(eyeTrackingDate) };
            foreach (var root in scene.GetRootGameObjects())
            foreach (var component in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (component != null && trialTypes.Contains(component.GetType())) component.enabled = false;
            var selection = UnityEngine.Object.FindObjectOfType<choseModalityOrder>(true);
            if (selection != null) selection.gameObject.SetActive(false);
            var popup = GameObject.Find("popupPanel");
            if (popup != null) popup.GetComponent<UnityEngine.UI.Text>().enabled = false;
            GameObject.Find("Modality").GetComponent<UnityEngine.UI.Text>().text = "Hands / controllers: move, rotate, resize";
            GameObject.Find("Referent").GetComponent<UnityEngine.UI.Text>().text = "Pinch or grip to grab. Grab with both hands to resize. Keyboard R resets.";

            var rootObject = new GameObject("World-space manipulable objects");
            var adapter = rootObject.AddComponent<QuestObjectManipulation>();
            adapter.rig = rig;
            string[] names = { "Cylinder", "Sphere", "Cube", "Capsule" };
            adapter.targets = new Transform[names.Length];
            for (int index = 0; index < names.Length; index++) {
                var target = GameObject.Find(names[index]);
                if (target == null || target.GetComponent<Collider>() == null)
                    throw new InvalidOperationException("Manipulation stimulus/collider missing: " + names[index]);
                var animator = target.GetComponent<Animator>();
                if (animator != null) animator.enabled = false;
                target.transform.SetParent(rootObject.transform, false);
                target.transform.localPosition = new Vector3((index - 1.5f) * 0.25f, -0.12f, 0.65f);
                target.transform.localRotation = Quaternion.identity;
                target.transform.localScale = names[index] == "Cube" || names[index] == "Sphere"
                    ? Vector3.one * 0.12f : new Vector3(0.07f, 0.1f, 0.07f);
                target.GetComponent<Renderer>().enabled = true;
                adapter.targets[index] = target.transform;
            }
            var config = OVRProjectConfig.CachedProjectConfig;
            config.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            EditorUtility.SetDirty(config);
            var hands = EnsureHands(rig);
            adapter.leftHand = hands[0]; adapter.rightHand = hands[1];
            for (int side = 0; side < 2; side++) {
                var controllerPrefab = AssetDatabase.FindAssets("OVRControllerPrefab t:Prefab").Select(AssetDatabase.GUIDToAssetPath)
                    .First(path => path.EndsWith("/OVRControllerPrefab.prefab", StringComparison.Ordinal));
                var controllerObject = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(controllerPrefab));
                controllerObject.transform.SetParent(side == 0 ? rig.leftControllerAnchor : rig.rightControllerAnchor, false);
                controllerObject.GetComponent<OVRControllerHelper>().m_controller = side == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            }
            EditorSceneManager.SaveScene(scene, ManipulationScene);
            if (!EditorBuildSettings.scenes.Any(entry => entry.path == ManipulationScene))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes.Concat(new[] { new EditorBuildSettingsScene(ManipulationScene, true) }).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("MOTIONMIND_MANIPULATION_SETUP_OK: four world-space objects, two hands and controllers.");
        }

        static OVRHand[] EnsureHands(OVRCameraRig rig)
        {
            var config = OVRProjectConfig.CachedProjectConfig;
            config.handTrackingSupport = OVRProjectConfig.HandTrackingSupport.ControllersAndHands;
            EditorUtility.SetDirty(config);
            var hands = new OVRHand[2];
            for (int side = 0; side < 2; side++) {
                var anchor = side == 0 ? rig.leftHandAnchor : rig.rightHandAnchor;
                var existing = anchor.GetComponentInChildren<OVRHand>(true);
                var handPrefab = AssetDatabase.FindAssets("OVRHandPrefab t:Prefab").Select(AssetDatabase.GUIDToAssetPath)
                    .First(path => path.EndsWith("/OVRHandPrefab.prefab", StringComparison.Ordinal));
                var handObject = existing != null ? existing.gameObject : (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(handPrefab));
                handObject.name = side == 0 ? "Quest Left Hand" : "Quest Right Hand";
                handObject.transform.SetParent(anchor, false);
                var hand = handObject.GetComponent<OVRHand>();
                var serialized = new SerializedObject(hand);
                serialized.FindProperty("HandType").intValue = side;
                serialized.FindProperty("_pointerPoseRoot").objectReferenceValue = rig.trackingSpace;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                var skeleton = new SerializedObject(handObject.GetComponent<OVRSkeleton>());
                bool xr = OVRRuntimeSettings.Instance.HandSkeletonVersion == OVRHandSkeletonVersion.OpenXR;
                skeleton.FindProperty("_skeletonType").intValue = (int)(xr
                    ? (side == 0 ? OVRSkeleton.SkeletonType.XRHandLeft : OVRSkeleton.SkeletonType.XRHandRight)
                    : (side == 0 ? OVRSkeleton.SkeletonType.HandLeft : OVRSkeleton.SkeletonType.HandRight));
                skeleton.ApplyModifiedPropertiesWithoutUndo();
                var mesh = new SerializedObject(handObject.GetComponent<OVRMesh>());
                mesh.FindProperty("_meshType").intValue = side;
                mesh.ApplyModifiedPropertiesWithoutUndo();
                hands[side] = hand;
            }
            return hands;
        }

        private static void EnsureTextResources()
        {
#if UNITY_6000_0_OR_NEWER
            var settings = Resources.Load<TMPro.TMP_Settings>("TMP Settings");
            var expected = (string)typeof(TMPro.TMP_Settings).GetField("s_CurrentAssetVersion",
                BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var current = settings == null ? null : new SerializedObject(settings).FindProperty("assetVersion");
            if (current != null && current.stringValue == expected) return;
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(TMPro.TMP_Text).Assembly);
            var resources = Path.Combine(package.resolvedPath, "Package Resources", "TMP Essential Resources.unitypackage");
            if (!File.Exists(resources)) throw new InvalidOperationException("Unity 6 TMP essentials package missing.");
            var backup = Path.GetFullPath("../TMP-resources-before-unity6");
            Directory.CreateDirectory(backup);
            const string settingsPath = "Assets/TextMesh Pro/Resources/TMP Settings.asset";
            if (File.Exists(settingsPath) && !File.Exists(Path.Combine(backup, "TMP Settings.asset"))) {
                File.Copy(settingsPath, Path.Combine(backup, "TMP Settings.asset"));
                if (File.Exists(settingsPath + ".meta"))
                    File.Copy(settingsPath + ".meta", Path.Combine(backup, "TMP Settings.asset.meta"));
            }
            AssetDatabase.ImportPackage(resources, false);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log("MotionMind: imported Unity 6 TMP essential resources in the migration copy.");
#endif
        }

        private static void ConfigureLoader()
        {
            const string path = "Assets/MotionMindQuest/XRSettings.asset";
            var targets = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(path);
            if (targets == null) {
                targets = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                AssetDatabase.CreateAsset(targets, path);
            }
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, targets, true);
            if (!targets.HasSettingsForBuildTarget(BuildTargetGroup.Standalone))
                targets.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (!targets.HasManagerSettingsForBuildTarget(BuildTargetGroup.Standalone))
                targets.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Standalone);
            var general = targets.SettingsForBuildTarget(BuildTargetGroup.Standalone);
            general.InitManagerOnStart = true;
            general.AssignedSettings.automaticLoading = true;
            general.AssignedSettings.automaticRunning = true;
            if (!XRPackageMetadataStore.AssignLoader(general.AssignedSettings,
                "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Standalone))
                throw new InvalidOperationException("OpenXR loader assignment failed.");

            // OpenXR's package container is internal; use its public factory via reflection.
            var packageType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("UnityEditor.XR.OpenXR.OpenXRPackageSettings"))
                .FirstOrDefault(type => type != null);
            if (packageType == null) throw new InvalidOperationException("OpenXR settings factory unavailable.");
            packageType.GetMethod("GetOrCreateInstance", BindingFlags.Public | BindingFlags.Static).Invoke(null, null);
            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
            var settings = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
            settings.renderMode = OpenXRSettings.RenderMode.SinglePassInstanced;
            var touch = settings.GetFeature<OculusTouchControllerProfile>();
            if (touch == null) throw new InvalidOperationException("Oculus Touch interaction profile unavailable.");
            touch.enabled = true;
            bool metaEnabled = false;
            foreach (var feature in settings.GetFeatures())
                if (feature != null && feature.GetType().Name == "MetaXRFeature") {
                    feature.enabled = true;
                    EditorUtility.SetDirty(feature);
                    metaEnabled = true;
                }
            if (!metaEnabled) throw new InvalidOperationException("Meta XR OpenXR feature unavailable.");
            EditorUtility.SetDirty(touch);
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(general);
            EditorUtility.SetDirty(targets);
        }

        private static void DisableLegacyDeviceComponents(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true)) {
                if (behaviour == null) continue;
                var type = behaviour.GetType();
                // Disabling this component still runs its Awake service registration.
                // Remove it only from the generated device-specific scene.
                if (type.FullName == "Microsoft.MixedReality.Toolkit.MixedRealityToolkit") {
                    UnityEngine.Object.DestroyImmediate(behaviour);
                    continue;
                }
                if (type.Namespace != null && type.Namespace.StartsWith("Microsoft.MixedReality.Toolkit"))
                    behaviour.enabled = false;
                var left = behaviour as LeftHand;
                var right = behaviour as rightHand;
                var hand = behaviour as showHand;
                if (left != null) { left.enabled = false; if (left.VisualsRoot != null) left.VisualsRoot.SetActive(false); }
                if (right != null) { right.enabled = false; if (right.VisualsRoot != null) right.VisualsRoot.SetActive(false); }
                if (hand != null) { hand.enabled = false; if (hand.VisualsRoot != null) hand.VisualsRoot.SetActive(false); }
            }
        }

        public static void ValidateScene(Scene scene)
        {
            int missing = scene.GetRootGameObjects().Sum(root => root.GetComponentsInChildren<Transform>(true)
                .Sum(transform => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(transform.gameObject)));
            if (missing != 0) throw new InvalidOperationException("Missing scene scripts: " + missing);
            if (UnityEngine.Object.FindObjectOfType<Initialization>() == null || GameObject.Find("Referent") == null)
                throw new InvalidOperationException("Study entry point or referent cue missing.");
            foreach (var animator in UnityEngine.Object.FindObjectsOfType<Animator>())
                if ((animator.gameObject.name == "Cube" || animator.gameObject.name == "Sphere")
                    && animator.runtimeAnimatorController == null)
                    throw new InvalidOperationException("Stimulus Animator controller missing.");
        }

        [MenuItem("Tools/MotionMind/Open Desktop Preview")]
        public static void OpenDesktopScene() { OpenScene(DesktopScene, false); }
        [MenuItem("Tools/MotionMind/Open Quest Link Study")]
        public static void OpenLinkScene() { OpenScene(LinkScene, true); }
        [MenuItem("Tools/MotionMind/Open Hand and Controller Manipulation")]
        public static void OpenManipulationScene() { OpenScene(ManipulationScene, true); }
        [MenuItem("Tools/MotionMind/Run Direct Interaction")]
        public static void RunDirectInteraction()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Stop Play before starting direct interaction.");
            OpenManipulationScene();
            QuestStudyOperator.Open();
            EditorApplication.isPlaying = true;
        }
        [MenuItem("Tools/MotionMind/Create Hand and Controller Manipulation Scene")]
        public static void CreateManipulationSceneMenu() { CreateManipulationScene(); }
        private static void OpenScene(string path, bool xr)
        {
            if (!File.Exists(path)) Configure();
            var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            general.InitManagerOnStart = xr;
            EditorUtility.SetDirty(general);
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(path);
        }
    }
}
