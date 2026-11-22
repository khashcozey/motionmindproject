using System;
using Meta.XR;
using MotionMind.Study;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionMind.Editor
{
    // Researcher-only desktop display of the Quest RGB texture.
    public sealed class QuestCameraPreview : EditorWindow
    {
        [SerializeField] bool requested, showOutputOnPlay;
        GameObject cameraObject;
        PassthroughCameraAccess cameraAccess;
        [SerializeField] PassthroughCameraAccess.CameraPositionType cameraSide = PassthroughCameraAccess.CameraPositionType.Left;
        QuestRgbOutput output;
        DateTime previousTimestamp;
        double firstFrameAt, lastFrameAt, focusSince = -1, nextCameraAttempt;
        int frames, cameraAttempts;
        bool mockFeed, frameOrderFailed, retryCamera, providerStartFailed;
        OVRHand[] hands = Array.Empty<OVRHand>();
        Vector2 scroll;
        const double FrameTimeout = 1.0;
        const double FocusSettleSeconds = 2;
        const double RetryDelaySeconds = 3;
        const int MaxCameraAttempts = 3;

        internal Texture LiveTexture => requested && !mockFeed && !frameOrderFailed && frames > 0 &&
            EditorApplication.isPlaying && OVRManager.hasVrFocus && cameraAccess != null && cameraAccess.IsPlaying &&
            EditorApplication.timeSinceStartup - lastFrameAt < FrameTimeout ? cameraAccess.GetTexture() : null;
        string status = "Start a camera preview to check Quest Link camera access.";

        [MenuItem("Tools/MotionMind/Quest Camera Preview %#k")]
        public static void Open()
        {
            var window = GetWindow<QuestCameraPreview>("Quest camera preview");
            window.minSize = new Vector2(560, 440);
            window.Show();
            window.Focus();
            if (!window.requested) window.StartPreview();
        }

        void OnEnable()
        {
            EditorApplication.playModeStateChanged += PlayModeChanged;
            Application.logMessageReceived += CameraLog;
        }
        void OnDisable()
        {
            EditorApplication.playModeStateChanged -= PlayModeChanged;
            Application.logMessageReceived -= CameraLog;
            ReleaseCamera();
            if (output != null) output.Close();
        }

        void CameraLog(string message, string stack, LogType type)
        {
            if (!requested) return;
            if (message.IndexOf("Mock CameraPlay", StringComparison.OrdinalIgnoreCase) >= 0)
                mockFeed = true;
            if (message.IndexOf("xrStartPassthroughCameraProviderMETAX1 failed", StringComparison.OrdinalIgnoreCase) >= 0)
                providerStartFailed = true;
        }

        public static void OpenForStudy()
        {
            var window = GetWindow<QuestCameraPreview>("Quest camera preview", false);
            window.minSize = new Vector2(560, 440);
            window.requested = true;
            if (EditorApplication.isPlaying) window.ShowOutput();
            else window.showOutputOnPlay = true;
        }

        void ShowOutput()
        {
            if (output != null) return;
            output = CreateInstance<QuestRgbOutput>();
            output.titleContent = new GUIContent("MotionMind Quest RGB - OBS Test");
            output.minSize = new Vector2(320, 240);
            output.Source = this;
            output.ShowUtility();
        }

        void PlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && requested && showOutputOnPlay)
            {
                showOutputOnPlay = false;
                ShowOutput();
            }
            if (state != PlayModeStateChange.ExitingPlayMode) return;
            if (output != null) output.Close();
            requested = false;
            focusSince = -1;
            cameraAttempts = 0;
            hands = Array.Empty<OVRHand>();
            ReleaseCamera();
            status = "Preview stopped. Start preview to reconnect.";
        }

        void StartPreview()
        {
            ReleaseCamera();
            frames = 0;
            firstFrameAt = lastFrameAt = 0;
            mockFeed = frameOrderFailed = providerStartFailed = false;
            previousTimestamp = default;
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                MemorabilityStudySetup.OpenQuestStudyScene();
                EditorApplication.isPlaying = true;
            }
            cameraAttempts = 0;
            nextCameraAttempt = 0;
            retryCamera = true;
            requested = true;
            status = "Waiting for Quest Link. Wear the headset and open the PC Link dashboard.";
        }

        void Update()
        {
            if (!requested || !EditorApplication.isPlaying) return;
            double now = EditorApplication.timeSinceStartup;
            if (!OVRPlugin.initialized || !OVRManager.hasVrFocus)
            {
                if (focusSince >= 0)
                {
                    focusSince = -1;
                    nextCameraAttempt = 0;
                    cameraAttempts = 0;
                    previousTimestamp = default;
                    firstFrameAt = lastFrameAt = 0;
                    frames = 0;
                }
                status = !OVRPlugin.initialized ? "Meta XR has not initialized. Enter Quest Link and restart Unity Play mode." :
                    !OVRManager.isHmdPresent ? "Meta XR is running but has no headset. Reconnect Quest Link." :
                    "The headset is connected. Put it on and return to the Unity study from the Link dashboard.";
                RefreshWindows();
                return;
            }
            if (focusSince < 0) focusSince = now;
            if (cameraAccess == null)
                cameraAccess = FindFirstObjectByType<PassthroughCameraAccess>();
            if (retryCamera || cameraAccess == null || !cameraAccess.enabled)
            {
                if (cameraAttempts >= MaxCameraAttempts)
                {
                    status = providerStartFailed ? "Meta Link rejected RGB startup after three attempts. Reconnect the headset, then restart the preview." :
                        "The Meta SDK could not start the RGB camera. Check Link camera permissions, then restart the preview.";
                    RefreshWindows();
                    return;
                }
                if (now - focusSince < FocusSettleSeconds || now < nextCameraAttempt)
                {
                    status = "Waiting for steady Link focus before starting the RGB camera.";
                    RefreshWindows();
                    return;
                }
                var study = FindFirstObjectByType<MemorabilityStudyController>();
                if (IsRecording(study))
                {
                    status = "Camera restart is waiting for the current recording to finish.";
                    RefreshWindows();
                    return;
                }
                StartCamera(study);
                cameraAttempts++;
                nextCameraAttempt = now + RetryDelaySeconds;
                if (!cameraAccess.enabled)
                {
                    status = "The camera start failed. Waiting to retry while Link stays focused.";
                    RefreshWindows();
                    return;
                }
            }
            if (!cameraAccess.IsPlaying)
                status = "Waiting for raw camera frames. Check Meta Horizon Link camera permissions.";
            else
            {
                DateTime timestamp = cameraAccess.Timestamp;
                if (timestamp != default && previousTimestamp != default && timestamp < previousTimestamp)
                    frameOrderFailed = true;
                if (!frameOrderFailed && timestamp > previousTimestamp && cameraAccess.GetTexture() != null)
                {
                    previousTimestamp = timestamp;
                    lastFrameAt = EditorApplication.timeSinceStartup;
                    if (frames++ == 0)
                    {
                        firstFrameAt = lastFrameAt;
                        if (!mockFeed) Debug.Log("MOTIONMIND_CAMERA_PREVIEW_FRAMES: Quest camera candidate; verify physical scene.");
                    }
                }
                status = mockFeed ? "SDK test pattern. Camera-only output is blank." :
                    frameOrderFailed ? "Camera timestamp moved backwards. Restart the preview." :
                    LiveTexture == null ? "Waiting for a fresh camera frame." :
                    "Camera frames arriving. Verify that your room and hands are visible.";
            }
            RefreshWindows();
        }

        void StartCamera(MemorabilityStudyController study)
        {
            retryCamera = false;
            mockFeed = providerStartFailed = false;
            if (cameraAccess != null)
            {
                cameraAccess.enabled = false;
                cameraAccess.enabled = true;
                return;
            }

            cameraObject = new GameObject("Quest RGB camera");
            if (study != null) cameraObject.transform.SetParent(study.transform, false);
            cameraObject.hideFlags = HideFlags.HideInHierarchy;
            cameraObject.SetActive(false);
            cameraAccess = cameraObject.AddComponent<PassthroughCameraAccess>();
            cameraAccess.CameraPosition = cameraSide;
            cameraAccess.RequestedResolution = new Vector2Int(1280, 960);
            cameraObject.SetActive(true);
        }

        static bool IsRecording(MemorabilityStudyController study) =>
            study != null && study.Recording != null && (study.Recording.Active || study.Recording.Busy);

        void RefreshWindows()
        {
            Repaint();
            if (output != null) output.Repaint();
        }

        void ReleaseCamera()
        {
            var study = cameraObject != null ? cameraObject.GetComponentInParent<MemorabilityStudyController>() : null;
            // Assisted capture may share this component. Let the study scene own its lifetime once a session begins.
            if (cameraObject != null && (study == null || study.Protocol == null)) DestroyImmediate(cameraObject);
            cameraObject = null;
            cameraAccess = null;
            RefreshWindows();
        }

        void OnInspectorUpdate()
        {
            if (!EditorApplication.isPlaying) return;
            if (hands.Length == 0 || Array.Exists(hands, hand => hand == null))
                hands = FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Repaint();
        }

        void DrawHandStatus()
        {
            if (!EditorApplication.isPlaying) return;
            string tracking = !OVRPlugin.initialized ? "Waiting for Meta XR" :
                !OVRManager.hasVrFocus ? "Waiting for the study to regain headset focus" :
                OVRPlugin.GetHandTrackingEnabled() ? "Active" : "Inactive. Enable headset hand tracking and set down both controllers.";
            EditorGUILayout.LabelField("Virtual hands", tracking, EditorStyles.wordWrappedLabel);
            if (hands.Length == 0)
                EditorGUILayout.HelpBox("No Meta hand prefabs found in this scene.", MessageType.Warning);
            foreach (var hand in hands)
            {
                if (hand == null) continue;
                var visual = hand.GetComponent<OVRMeshRenderer>();
                var renderer = hand.GetComponent<SkinnedMeshRenderer>();
                string mesh = visual == null ? "Mesh component missing" :
                    !visual.IsInitialized ? "Mesh initializing" :
                    renderer != null && renderer.enabled ? "Mesh enabled" : "Mesh hidden";
                string pose = hand.IsTracked ? "Tracking " + hand.HandConfidence : "Waiting for tracked pose";
                EditorGUILayout.LabelField(hand.name, pose + " / " + mesh);
            }
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            try { DrawPreview(); }
            finally { EditorGUILayout.EndScrollView(); }
        }

        void DrawPreview()
        {
            EditorGUILayout.HelpBox("Researcher desktop preview of the Quest RGB feed. Use the study operator to control OBS recording.", MessageType.Info);
            DrawHandStatus();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Physical RGB camera", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
            var study = FindFirstObjectByType<MemorabilityStudyController>();
            using (new EditorGUI.DisabledScope(requested || (study != null && study.Protocol != null)))
                cameraSide = (PassthroughCameraAccess.CameraPositionType)EditorGUILayout.EnumPopup("RGB camera", cameraSide);
            if (cameraAccess != null)
                EditorGUILayout.LabelField("Active camera", cameraAccess.CameraPosition.ToString());
            EditorGUILayout.LabelField("Live frames received", frames.ToString());
            if (frames > 1 && lastFrameAt > firstFrameAt)
                EditorGUILayout.LabelField("Observed preview rate", ((frames - 1) / (lastFrameAt - firstFrameAt)).ToString("F1") + " fps");
            using (new EditorGUI.DisabledScope(LiveTexture == null))
                if (GUILayout.Button("Open camera-only desktop window"))
                {
                    ShowOutput();
                    output.Focus();
                }
            if (mockFeed)
                EditorGUILayout.HelpBox("These are SDK test frames, not physical camera footage. Verify Link camera permissions and reconnect Quest Link before restarting Play. Do not use this feed for participant data.", MessageType.Warning);
            var texture = LiveTexture;
            if (texture != null)
            {
                EditorGUILayout.LabelField("Resolution", texture.width + " x " + texture.height);
                var rect = GUILayoutUtility.GetAspectRect((float)texture.width / texture.height);
                GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit, false);
            }
            using (new EditorGUI.DisabledScope(IsRecording(study)))
            {
                if (GUILayout.Button(requested ? "Restart camera preview" : "Start / retry camera preview")) StartPreview();
                if (requested && GUILayout.Button("Stop camera preview"))
                {
                    requested = false;
                    ReleaseCamera();
                    status = "Camera preview stopped.";
                }
            }
            EditorGUILayout.HelpBox("In Meta Horizon Link > Settings > Developer (Beta on some versions), enable Developer Runtime Features, Passthrough over Link, and Passthrough Camera API permissions. The raw feed shows the physical scene; virtual study objects are not included.", MessageType.None);
        }
    }

    // Desktop-only test surface. Keep controls and the study's rendered view out of the OBS source.
    public sealed class QuestRgbOutput : EditorWindow
    {
        internal QuestCameraPreview Source { get; set; }

        void OnGUI()
        {
            var area = new Rect(0, 0, position.width, position.height);
            EditorGUI.DrawRect(area, Color.black);
            var texture = Source != null ? Source.LiveTexture : null;
            if (texture != null)
                GUI.DrawTexture(area, texture, ScaleMode.ScaleToFit, false);
        }
    }
}
