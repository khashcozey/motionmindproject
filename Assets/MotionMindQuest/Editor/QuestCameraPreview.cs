using System;
using Meta.XR;
using MotionMind.Study;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionMind.Editor
{
    // Hardware diagnostic only: no participant session, recorded images, or API requests.
    public sealed class QuestCameraPreview : EditorWindow
    {
        [SerializeField] bool requested;
        GameObject cameraObject;
        PassthroughCameraAccess cameraAccess;
        DateTime previousTimestamp;
        int frames;
        bool mockFeed;
        string status = "Start a camera preview to check Quest Link camera access.";

        [MenuItem("Tools/MotionMind/Quest Camera Preview %#k")]
        public static void Open()
        {
            var window = GetWindow<QuestCameraPreview>("Quest camera preview");
            window.minSize = new Vector2(560, 440);
            window.Show();
            window.Focus();
            window.StartPreview();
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
        }

        void CameraLog(string message, string stack, LogType type)
        {
            if (message.IndexOf("Mock CameraPlay", StringComparison.OrdinalIgnoreCase) >= 0)
                mockFeed = true;
        }

        public static void StopForStudySession()
        {
            foreach (var window in Resources.FindObjectsOfTypeAll<QuestCameraPreview>())
            {
                window.requested = false;
                window.ReleaseCamera();
                window.status = "Camera diagnostic stopped for the participant session.";
            }
        }

        void PlayModeChanged(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.ExitingPlayMode) return;
            requested = false;
            ReleaseCamera();
            status = "Preview stopped. Start preview to reconnect.";
        }

        void StartPreview()
        {
            var study = FindFirstObjectByType<MemorabilityStudyController>();
            if (EditorApplication.isPlaying && study != null && study.Protocol != null)
            {
                status = "Stop the current participant run before starting camera diagnostics.";
                return;
            }
            ReleaseCamera();
            frames = 0;
            mockFeed = false;
            previousTimestamp = default;
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                EditorSceneManager.OpenScene(MemorabilityStudySetup.ScenePath);
                EditorApplication.isPlaying = true;
            }
            requested = true;
            status = "Waiting for Quest Link. Wear the headset and open the PC Link dashboard.";
        }

        void Update()
        {
            if (!requested || !EditorApplication.isPlaying) return;
            var study = FindFirstObjectByType<MemorabilityStudyController>();
            if (study != null && study.Protocol != null)
            {
                requested = false;
                ReleaseCamera();
                status = "Camera diagnostic stopped because a participant session started.";
                return;
            }
            if (!OVRPlugin.initialized || !OVRManager.hasVrFocus)
            {
                status = "Waiting for headset focus. Wear the headset with Quest Link open.";
                Repaint();
                return;
            }
            if (cameraAccess == null)
            {
                cameraObject = new GameObject("Quest camera diagnostic");
                cameraObject.hideFlags = HideFlags.HideAndDontSave;
                cameraObject.SetActive(false);
                cameraAccess = cameraObject.AddComponent<PassthroughCameraAccess>();
                cameraAccess.CameraPosition = PassthroughCameraAccess.CameraPositionType.Left;
                cameraAccess.RequestedResolution = new Vector2Int(1280, 960);
                cameraObject.SetActive(true);
            }
            if (!cameraAccess.enabled)
            {
                requested = false;
                status = "Camera could not start. Enable Passthrough Camera API permissions in Meta Horizon Link, then retry.";
            }
            else if (!cameraAccess.IsPlaying)
                status = "Waiting for raw camera frames. Check Meta Horizon Link camera permissions.";
            else
            {
                status = mockFeed ? "TEST PATTERN: Meta SDK is using its mock camera." :
                    "Camera frames arriving. Verify that your room and hands are visible.";
                if (cameraAccess.Timestamp != previousTimestamp)
                {
                    previousTimestamp = cameraAccess.Timestamp;
                    frames++;
                    if (frames == 1)
                        Debug.Log("MOTIONMIND_CAMERA_PREVIEW_FRAMES: source=" + (mockFeed ? "mock" : "camera; verify physical scene") +
                            "; no session or upload.");
                }
            }
            Repaint();
        }

        void ReleaseCamera()
        {
            if (cameraObject != null) DestroyImmediate(cameraObject);
            cameraObject = null;
            cameraAccess = null;
        }

        void OnGUI()
        {
            EditorGUILayout.HelpBox("Camera test only. This preview does not create participant data, save images, or contact the LLM.", MessageType.Info);
            EditorGUILayout.LabelField(status, EditorStyles.wordWrappedLabel);
            EditorGUILayout.LabelField("Live frames received", frames.ToString());
            if (mockFeed)
                EditorGUILayout.HelpBox("These are SDK test frames, not physical camera footage. Verify Link camera permissions and reconnect Quest Link before restarting Play. Do not use this feed for participant data.", MessageType.Warning);
            if (cameraAccess != null && cameraAccess.IsPlaying)
            {
                var texture = cameraAccess.GetTexture();
                if (texture != null)
                {
                    EditorGUILayout.LabelField("Resolution", texture.width + " x " + texture.height);
                    var rect = GUILayoutUtility.GetAspectRect((float)texture.width / texture.height);
                    EditorGUI.DrawPreviewTexture(rect, texture, null, ScaleMode.ScaleToFit);
                }
            }
            if (GUILayout.Button(requested ? "Restart camera preview" : "Start / retry camera preview")) StartPreview();
            if (requested && GUILayout.Button("Stop camera preview"))
            {
                requested = false;
                ReleaseCamera();
                status = "Camera preview stopped.";
            }
            EditorGUILayout.HelpBox("In Meta Horizon Link > Settings > Beta, enable Developer Runtime Features, Passthrough over Link, and Passthrough Camera API permissions. The raw feed shows the physical scene; virtual study objects are not included.", MessageType.None);
        }
    }
}
