using System;
using System.IO;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using MotionMind.Study;
using UnityEditor;
using UnityEngine;

namespace MotionMind.Editor
{
    public class MemorabilityStudyOperator : EditorWindow
    {
        StudyConfiguration configuration = new StudyConfiguration { pairId = "", runId = "" };
        string note = "";
        const string ObsEndpointKey = "MotionMind.ObsEndpoint";
        string obsEndpoint, obsSetupMessage, reviewedTestFile;
        [NonSerialized] string obsPassword;
        ObsGestureRecording configuredRecording;
        bool launchingObs, obsSettingsDirty;
        string invalidReason = "";
        int manualRecordingIndex, manualPredictionIndex;
        string displayedTrialKey, selectedRecordingId;
        bool showRecordingSettings, showSessionDetails, showRecordingRecovery, showAssistanceRecovery, showLegacyInstantAssistance;
        string manualResponse = "", manualModel = "ChatGPT Plus", manualReason = "", manualConfidence = "Medium";
        string ffmpegPath, researchRoot;
        KeyCode recordingStartKey, recordingStopKey;
        Vector2 scroll;
        int replayIndex;
        Texture2D replayTexture;
        string replayFile;
        bool replayPlaying;
        double replayLastStep;
        static void Click(MemorabilityStudyController study, string flag, Action action, string value = "", string source = "researcher_button")
        {
            GestureEvaluation? human = flag.StartsWith("human_evaluation_") &&
                Enum.TryParse(value, out GestureEvaluation parsed) ? parsed : (GestureEvaluation?)null;
            bool? ai = flag == "ai_evaluation_correct_clicked" ? true :
                flag == "ai_evaluation_incorrect_clicked" ? false : (bool?)null;
            int? actionId = (flag == "individual_action_clicked" || flag == "execute_requested_action_clicked") &&
                int.TryParse(value, out int selected) ? selected : (int?)null;
            study.Log.Timing(flag, source, study.Protocol, value, human: human, ai: ai, actionId: actionId);
            action();
        }

        [MenuItem("Tools/MotionMind/Memorability Study Operator")]
        public static void Open()
        {
            var window = GetWindow<MemorabilityStudyOperator>("Memorability study");
            window.minSize = new Vector2(560, 620);
            window.Show();
        }
        void OnEnable()
        {
            if (string.IsNullOrEmpty(configuration.materialsManifest))
                configuration.materialsManifest = GestureMaterials.BundledManifestPath;
            ffmpegPath = EditorPrefs.GetString("MotionMind.FfmpegExecutable", "");
            researchRoot = EditorPrefs.GetString("MotionMind.ResearchDataDirectory", "");
            recordingStartKey = (KeyCode)EditorPrefs.GetInt("MotionMind.ObsStartKey", (int)KeyCode.F11);
            recordingStopKey = (KeyCode)EditorPrefs.GetInt("MotionMind.ObsStopKey", (int)KeyCode.F12);
            obsEndpoint = EditorPrefs.GetString(ObsEndpointKey, ObsGestureRecording.DefaultEndpoint);
            LoadObsPassword();
        }

        void LoadObsPassword()
        {
            obsPassword = "";
            if (Application.platform != RuntimePlatform.WindowsEditor) return;
            try { obsPassword = ObsCredential.Read(obsEndpoint); }
            catch (Win32Exception error) { obsSetupMessage = "Could not read Windows credentials. " + error.Message; }
        }

        void OnInspectorUpdate()
        {
            if (replayPlaying && EditorApplication.timeSinceStartup - replayLastStep >= 0.125) {
                var study = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
                var count = study?.Capture?.Frozen?.frames?.Length ?? 0;
                if (count > 0) replayIndex = (replayIndex + 1) % count;
                replayLastStep = EditorApplication.timeSinceStartup;
            }
            Repaint();
        }

        void OnGUI()
        {
            if (Event.current.type == EventType.KeyDown && EditorApplication.isPlaying) {
                var live = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
                if (live != null && live.Protocol != null) {
                    if (Event.current.keyCode == recordingStartKey && live.Recording.CanStart) { Click(live, "start_recording_clicked", live.Recording.StartRecording, source: "keyboard_shortcut"); Event.current.Use(); }
                    else if (Event.current.keyCode == recordingStopKey && live.Recording.CanStop) { Click(live, "stop_recording_clicked", live.Recording.StopAndSave, source: "keyboard_shortcut"); Event.current.Use(); }
                }
            }
            scroll = EditorGUILayout.BeginScrollView(scroll);
            try { Draw(); } finally { EditorGUILayout.EndScrollView(); }
        }

        void DrawAssistance(MemorabilityStudyController study)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Assisted recall", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Camera", study.Capture.Source?.Status ?? "Not initialized");
            EditorGUILayout.LabelField("Backend", study.BackendStatus);
            study.BackendUrl = EditorGUILayout.TextField("PC backend", study.BackendUrl);
            if (GUILayout.Button("Check backend readiness")) study.CheckBackend();
            if (study.Capture.Source != null && !study.Capture.Source.Ready && GUILayout.Button("OFFLINE TEST: select recorded JPG folder")) {
                var path = EditorUtility.OpenFolderPanel("Replay frames (offline testing only)", "", "");
                if (!string.IsNullOrEmpty(path)) try { study.Capture.UseReplay(path); } catch (Exception e) { Debug.LogError(e.Message); }
            }
            var preview = study.Capture.Preview;
            if (preview != null) GUILayout.Label(preview, GUILayout.Width(320), GUILayout.Height(240));
            EditorGUILayout.LabelField("Buffered frames", study.Capture.BufferedFrames.ToString());
            if (!string.IsNullOrEmpty(study.Capture.Warning)) EditorGUILayout.HelpBox(study.Capture.Warning, MessageType.Warning);
            if (study.UnaidedObservation == null) {
                using (new EditorGUI.DisabledScope(study.Protocol.Paused || !study.HeadTracked || study.ResponseRecorded || study.Recording.BlocksTrial)) {
                    if (GUILayout.Button("Correct")) study.FinishUnaided(GestureEvaluation.Correct);
                    if (GUILayout.Button("Incomplete / ambiguous — analyze gesture")) study.FinishUnaided(GestureEvaluation.Ambiguous);
                    if (GUILayout.Button("Incorrect — analyze gesture")) study.FinishUnaided(GestureEvaluation.Incorrect);
                    if (GUILayout.Button("No gesture")) study.FinishUnaided(GestureEvaluation.NoGesture);
                }
            } else EditorGUILayout.LabelField("Unaided observation", study.UnaidedObservation);
            if (study.Capture.Frozen == null) {
                if (study.CanAnalyzeAttempt && !study.ResponseRecorded && !study.Protocol.Paused && !study.Recording.BlocksTrial) {
                    if (GUILayout.Button("Freeze and save preceding gesture attempt")) study.FreezeAttempt();
                }
            } else {
                var attempt = study.Capture.Frozen;
                EditorGUILayout.LabelField("Attempt", attempt.attemptId + " / " + attempt.provenance);
                replayIndex = EditorGUILayout.IntSlider("Replay frame", replayIndex, 0, attempt.frames.Length - 1);
                if (GUILayout.Button(replayPlaying ? "Pause replay" : "Play replay")) replayPlaying = !replayPlaying;
                var file = Path.Combine(study.Log.directory, "attempts", attempt.attemptId, attempt.frames[replayIndex].file);
                if (file != replayFile) {
                    if (replayTexture == null) replayTexture = new Texture2D(2, 2);
                    replayTexture.LoadImage(File.ReadAllBytes(file)); replayFile = file;
                }
                GUILayout.Label(replayTexture, GUILayout.Width(320), GUILayout.Height(240));
                EditorGUILayout.LabelField("Frame time", attempt.frames[replayIndex].monotonicMs.ToString("F1") + " ms");
                if (!study.ResponseRecorded && !study.PredictedApplied && GUILayout.Button("Discard and re-record")) {
                    study.DiscardAttempt(); replayFile = null; replayIndex = 0; replayPlaying = false;
                }
            }
            using (new EditorGUI.DisabledScope(!study.CanAskAi || study.AiResult != null))
                if (GUILayout.Button("Ask AI: identify intent")) study.AskAi();
            EditorGUILayout.LabelField("AI state", study.AiState);
            if (study.AiState == "analyzing" && GUILayout.Button("Cancel analysis")) study.CancelAi();
            if (!string.IsNullOrEmpty(study.AiError)) EditorGUILayout.HelpBox(study.AiError, MessageType.Error);
            if (study.AiResult != null) {
                var result = study.AiResult.result;
                EditorGUILayout.LabelField("Result", result.status == "predicted" ?
                    result.intent_id + " — " + StudyReferents.DisplayPrompt(result.intent_id) : result.status);
                EditorGUILayout.HelpBox(result.observable_evidence, MessageType.Info);
                using (new EditorGUI.DisabledScope(study.Protocol.Paused || !study.HeadTracked || study.ResponseRecorded || study.PredictedApplied)) {
                    if (result.status == "predicted" && GUILayout.Button("Participant confirmed — apply prediction")) study.ApplyPredictedResponse();
                    if (GUILayout.Button(result.status == "predicted" ? "Participant rejected prediction" : "Dismiss")) study.DismissAi();
                }
            }
            if (!study.ResponseRecorded && study.Evaluation != null && !study.Protocol.Paused && study.AiState != "analyzing") {
                bool attempted = study.Evaluation != GestureEvaluation.NoGesture;
                if (GUILayout.Button(attempted ? "Record attempted trial outcome" : "Record no-attempt outcome"))
                    study.RecordAssistedOutcome(attempted);
            }
        }

        void DrawObsConnection(ObsGestureRecording recording)
        {
            if (recording != null && configuredRecording != recording) {
                configuredRecording = recording;
                string savedEndpoint = EditorPrefs.GetString(ObsEndpointKey, ObsGestureRecording.DefaultEndpoint);
                string savedPassword = obsPassword;
                if (obsSettingsDirty && Application.platform == RuntimePlatform.WindowsEditor) {
                    try { savedPassword = ObsCredential.Read(savedEndpoint); }
                    catch (Win32Exception error) {
                        savedPassword = "";
                        obsSetupMessage = "Could not read Windows credentials. " + error.Message;
                    }
                }
                recording.Connect(savedEndpoint, savedPassword);
            }

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("OBS", recording?.ConnectionStatus ?? "Start Play to connect", EditorStyles.boldLabel);
            if (recording?.ConnectionStatus == "OBS Not Running")
                EditorGUILayout.HelpBox("Open OBS Studio, then enable its WebSocket server under Tools > WebSocket Server Settings.", MessageType.Info);
            else if (recording?.ConnectionStatus == "Disconnected")
                EditorGUILayout.HelpBox("Check OBS WebSocket Server Settings and make sure the port matches. Unity will retry automatically.", MessageType.Warning);
            else if (recording?.ConnectionStatus == "Authentication Failed")
                EditorGUILayout.HelpBox("Update the password in Advanced Settings, then reconnect.", MessageType.Warning);
            if (!string.IsNullOrEmpty(recording?.SceneWarning))
                EditorGUILayout.HelpBox(recording.SceneWarning, MessageType.Warning);
            if (!string.IsNullOrEmpty(obsSetupMessage))
                EditorGUILayout.HelpBox(obsSetupMessage, MessageType.Info);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(recording == null || !recording.CanConnect || recording.Active || obsSettingsDirty))
                if (GUILayout.Button(recording?.ConnectionStatus == "Connected" ? "Reconnect" : "Connect"))
                    recording.Connect(obsEndpoint, obsPassword);
            using (new EditorGUI.DisabledScope(launchingObs || Application.platform != RuntimePlatform.WindowsEditor))
                if (GUILayout.Button("Open OBS Studio")) LaunchObs();
            EditorGUILayout.EndHorizontal();

            showRecordingSettings = EditorGUILayout.Foldout(showRecordingSettings, "Advanced Settings", true);
            if (showRecordingSettings) {
                EditorGUI.BeginChangeCheck();
                string endpoint = EditorGUILayout.TextField("WebSocket endpoint", obsEndpoint);
                if (EditorGUI.EndChangeCheck()) {
                    obsEndpoint = endpoint;
                    LoadObsPassword();
                    obsSettingsDirty = true;
                }
                EditorGUI.BeginChangeCheck();
                obsPassword = EditorGUILayout.PasswordField("WebSocket password", obsPassword);
                if (EditorGUI.EndChangeCheck()) obsSettingsDirty = true;
                using (new EditorGUI.DisabledScope(recording != null && (!recording.CanConnect || recording.Active))) {
                    if (GUILayout.Button("Save OBS Settings")) SaveObsSettings(recording);
                    if (GUILayout.Button("Clear Saved OBS Password")) ClearObsPassword(recording);
                }
                EditorGUI.BeginChangeCheck();
                ffmpegPath = EditorGUILayout.TextField("FFmpeg executable", ffmpegPath);
                bool ffmpegChanged = EditorGUI.EndChangeCheck();
                if (GUILayout.Button("Select ffmpeg.exe")) {
                    var selected = EditorUtility.OpenFilePanel("Select ffmpeg.exe", "", "exe");
                    if (!string.IsNullOrEmpty(selected)) { ffmpegPath = selected; ffmpegChanged = true; }
                }
                if (ffmpegChanged) EditorPrefs.SetString("MotionMind.FfmpegExecutable", ffmpegPath);
                EditorGUILayout.HelpBox("In OBS, open Tools > WebSocket Server Settings. Enable the server, retain authentication, and match the port and password here. If 4455 is in use, choose a free port in OBS and update the endpoint. FFmpeg is needed for MKV preparation.", MessageType.Info);
                if (!string.IsNullOrEmpty(recording?.ConnectionDetails))
                    EditorGUILayout.HelpBox(recording.ConnectionDetails, MessageType.Info);
            }

            if (recording != null) DrawObsTest(recording);
            EditorGUILayout.EndVertical();
        }

        void SaveObsSettings(ObsGestureRecording recording)
        {
            if (!Uri.TryCreate(obsEndpoint.Trim(), UriKind.Absolute, out var endpoint) || endpoint.Scheme != "ws" ||
                !endpoint.IsLoopback || !string.IsNullOrEmpty(endpoint.UserInfo) || !string.IsNullOrEmpty(endpoint.Query) ||
                !string.IsNullOrEmpty(endpoint.Fragment)) {
                obsSetupMessage = "Enter a local ws:// endpoint, such as " + ObsGestureRecording.DefaultEndpoint;
                return;
            }
            try {
                if (Application.platform == RuntimePlatform.WindowsEditor) ObsCredential.Write(endpoint.AbsoluteUri, obsPassword);
                else if (!string.IsNullOrEmpty(obsPassword)) {
                    obsSetupMessage = "Saving OBS passwords requires Windows Credential Manager.";
                    return;
                }
                obsEndpoint = endpoint.AbsoluteUri;
                EditorPrefs.SetString(ObsEndpointKey, obsEndpoint);
                obsSettingsDirty = false;
                obsSetupMessage = null;
                recording?.Connect(obsEndpoint, obsPassword);
            } catch (Win32Exception error) { obsSetupMessage = "Could not save Windows credentials. " + error.Message; }
        }

        void ClearObsPassword(ObsGestureRecording recording)
        {
            string savedEndpoint = EditorPrefs.GetString(ObsEndpointKey, ObsGestureRecording.DefaultEndpoint);
            try {
                if (Application.platform == RuntimePlatform.WindowsEditor) ObsCredential.Write(savedEndpoint, "");
                obsEndpoint = savedEndpoint;
                obsPassword = "";
                obsSettingsDirty = false;
                obsSetupMessage = "Saved OBS password cleared.";
                recording?.Connect(obsEndpoint, "");
            } catch (Win32Exception error) { obsSetupMessage = "Could not clear Windows credentials. " + error.Message; }
        }

        async void LaunchObs()
        {
            launchingObs = true;
            try {
                obsSetupMessage = await Task.Run(() => {
                    foreach (string variable in new[] { "ProgramW6432", "ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA" }) {
                        string root = Environment.GetEnvironmentVariable(variable);
                        if (string.IsNullOrEmpty(root)) continue;
                        foreach (string folder in new[] { "obs-studio", Path.Combine("Programs", "obs-studio") }) {
                            string executable = Path.Combine(root, folder, "bin", "64bit", "obs64.exe");
                            if (!File.Exists(executable)) continue;
                            using (System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(executable) {
                                WorkingDirectory = Path.GetDirectoryName(executable), UseShellExecute = true
                            })) { }
                            return null;
                        }
                    }
                    return "OBS Studio was not found in the usual locations. Open it from the Windows Start menu.";
                });
            } catch (Exception error) { obsSetupMessage = "Could not open OBS Studio. " + error.Message; }
            finally { launchingObs = false; Repaint(); }
        }

        static class ObsCredential
        {
            const int NotFound = 1168;
            const int Generic = 1;
            const int LocalMachine = 2;

            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
            struct Credential
            {
                public uint flags, type;
                public string targetName, comment;
                public System.Runtime.InteropServices.ComTypes.FILETIME lastWritten;
                public uint credentialBlobSize;
                public IntPtr credentialBlob;
                public uint persist, attributeCount;
                public IntPtr attributes;
                public string targetAlias, userName;
            }

            [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            static extern bool CredRead(string target, int type, int flags, out IntPtr credential);
            [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            static extern bool CredWrite(ref Credential credential, int flags);
            [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            static extern bool CredDelete(string target, int type, int flags);
            [DllImport("advapi32.dll")]
            static extern void CredFree(IntPtr credential);

            static string Target(string endpoint) => "MotionMind/OBS/" +
                (Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ? uri.AbsoluteUri : endpoint);

            public static string Read(string endpoint)
            {
                if (!CredRead(Target(endpoint), Generic, 0, out IntPtr pointer)) {
                    int error = Marshal.GetLastWin32Error();
                    if (error == NotFound) return "";
                    throw new Win32Exception(error);
                }
                try {
                    var credential = Marshal.PtrToStructure<Credential>(pointer);
                    return credential.credentialBlobSize == 0 ? "" :
                        Marshal.PtrToStringUni(credential.credentialBlob, (int)credential.credentialBlobSize / sizeof(char));
                } finally { CredFree(pointer); }
            }

            public static void Write(string endpoint, string password)
            {
                string target = Target(endpoint);
                if (string.IsNullOrEmpty(password)) {
                    if (!CredDelete(target, Generic, 0)) {
                        int error = Marshal.GetLastWin32Error();
                        if (error != NotFound) throw new Win32Exception(error);
                    }
                    return;
                }
                IntPtr blob = Marshal.StringToCoTaskMemUni(password);
                try {
                    var credential = new Credential {
                        type = Generic, targetName = target, persist = LocalMachine,
                        credentialBlob = blob, credentialBlobSize = (uint)(password.Length * sizeof(char))
                    };
                    if (!CredWrite(ref credential, 0)) throw new Win32Exception(Marshal.GetLastWin32Error());
                } finally { Marshal.ZeroFreeCoTaskMemUnicode(blob); }
            }
        }

        void DrawObsTest(ObsGestureRecording recording)
        {
            if (recording.FootageVerified && !showRecordingSettings) return;
            EditorGUILayout.HelpBox("Start and stop a test recording here, preview the saved clip, then confirm it shows the Quest hand footage. This enables trial recording.", MessageType.Info);
            if (recording.ShowTestStatus) EditorGUILayout.LabelField(recording.RecordingStatus);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!recording.CanStartTest))
                if (GUILayout.Button("Start Test Recording")) {
                    reviewedTestFile = null;
                    recording.StartTest();
                }
            using (new EditorGUI.DisabledScope(!recording.CanStopTest))
                if (GUILayout.Button("Stop Test Recording")) recording.StopTest();
            using (new EditorGUI.DisabledScope(recording.LastTestFile == null))
                if (GUILayout.Button("Preview Test Recording")) {
                    EditorUtility.OpenWithDefaultApp(recording.LastTestFile);
                    reviewedTestFile = recording.LastTestFile;
                }
            EditorGUILayout.EndHorizontal();
            using (new EditorGUI.DisabledScope(!recording.CanVerifyFootage || recording.FootageVerified || reviewedTestFile != recording.LastTestFile))
                if (GUILayout.Button(recording.FootageVerified ? "Hand footage verified" : "Confirm I saw the intended hand footage"))
                    recording.ConfirmFootage();
            if (recording.ShowTestStatus && !string.IsNullOrEmpty(recording.Error))
                EditorGUILayout.HelpBox(recording.Error, MessageType.Warning);
        }

        void DrawRecording(MemorabilityStudyController study)
        {
            var recording = study.Recording;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Record gesture", EditorStyles.boldLabel);
            if (study.Protocol.configuration.recordGestures && !study.RequiresManualGestureRecording)
                using (new EditorGUI.DisabledScope(recording.Active || recording.Busy))
                    study.AutomaticGestureRecording = EditorGUILayout.ToggleLeft("Record automatically when hands move", study.AutomaticGestureRecording);
            string status = recording.RecordingStatus;
            if (!recording.BlocksTrial && study.Protocol.configuration.recordGestures && !study.ResponseRecorded &&
                !recording.FootageVerified && recording.ConnectionStatus == "Connected")
                status = "Complete the OBS footage check above";
            else if (recording.CanStart && study.UseAutomaticGestureRecording && recording.AwaitingAutomaticAttempt)
                status = study.GestureHandsTracked ? "Armed. Waiting for hand movement." : "Armed. Waiting for Quest hand tracking.";
            else if (recording.CanStart && status != "Recording Failed") status = "Ready to Record";
            EditorGUILayout.LabelField("Recording", status);
            EditorGUILayout.LabelField("Duration", TimeSpan.FromSeconds(recording.Duration).ToString(@"hh\:mm\:ss"));
            EditorGUILayout.LabelField("Current attempt", recording.CurrentAttemptNumber.ToString());
            if (recording.LastSavedFile != null) EditorGUILayout.LabelField("Last saved", Path.GetFileName(recording.LastSavedFile));
            if (!string.IsNullOrEmpty(recording.Error)) EditorGUILayout.HelpBox(recording.Error, MessageType.Error);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!recording.CanStart))
                if (GUILayout.Button("Start Recording (" + recordingStartKey + ")")) Click(study, "start_recording_clicked", recording.StartRecording);
            using (new EditorGUI.DisabledScope(!recording.CanStop))
                if (GUILayout.Button("Stop & Save (" + recordingStopKey + ")")) Click(study, "stop_recording_clicked", recording.StopAndSave);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(recording.LastSavedFile == null))
                if (GUILayout.Button("Preview Recording")) EditorUtility.OpenWithDefaultApp(recording.LastSavedFile);
            using (new EditorGUI.DisabledScope(!Directory.Exists(recording.RecordingFolder)))
                if (GUILayout.Button(study.Log.participantRecordingDirectory == null ? "Open Recording Folder" : "Open Gesture Folder"))
                    EditorUtility.RevealInFinder(recording.RecordingFolder);
            EditorGUILayout.EndHorizontal();
            if (recording.CanRetrySave && GUILayout.Button("Retry Saving Recording"))
                Click(study, "retry_saving_recording_clicked", recording.RetrySave);
            using (new EditorGUI.DisabledScope(!recording.CanRetry))
                if (GUILayout.Button("Record Another Attempt")) Click(study, "record_another_attempt_clicked", recording.RecordAnotherAttempt);
            showRecordingRecovery = EditorGUILayout.Foldout(showRecordingRecovery, "Recording recovery", true);
            if (showRecordingRecovery) {
                invalidReason = EditorGUILayout.TextField("Invalid reason", invalidReason);
                using (new EditorGUI.DisabledScope(!recording.CanFlagInvalid || string.IsNullOrWhiteSpace(invalidReason)))
                    if (GUILayout.Button("Flag Recording as Invalid")) { Click(study, "flag_recording_invalid_clicked", () => recording.FlagInvalid(invalidReason), invalidReason); invalidReason = ""; }
            }
            EditorGUILayout.EndVertical();
        }

        void DrawManualLlm(MemorabilityStudyController study)
        {
            var manual = study.ManualLlm;
            manual.FfmpegExecutable = ffmpegPath;
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("3  •  Manual LLM assistance", EditorStyles.boldLabel);
            if (study.Evaluation == null) EditorGUILayout.HelpBox("First save the gesture, then record the human recall evaluation above.", MessageType.Info);
            EditorGUILayout.LabelField("Status", manual.Status);
            EditorGUILayout.LabelField("Prediction", manual.PredictionRecorded ?
                (manual.PredictedId == 0 ? "Uncertain" : manual.PredictedId + " — " + ManualLlmAssistanceLabel(manual.PredictedId)) : "Pending");
            EditorGUILayout.LabelField("Feedback", manual.FeedbackVisible ? "Visible" : "Hidden");
            EditorGUILayout.LabelField("Object response", study.ResponseRecorded ? (study.ExecutedIntentId == 0 ? "None" : study.ExecutedIntentId.ToString()) : "Pending");
            var attempts = study.Recording.CurrentTrialSavedAttempts;
            string[] labels = new string[attempts.Count];
            for (int i = 0; i < attempts.Count; i++) labels[i] = "Attempt " + attempts[i].attemptNumber + " — " + attempts[i].recordingId;
            if (attempts.Count > 0) {
                int selected = -1;
                for (int i = 0; i < attempts.Count; i++) if (attempts[i].recordingId == selectedRecordingId) selected = i;
                if (selected < 0) selected = attempts.Count - 1;
                manualRecordingIndex = EditorGUILayout.Popup("Saved attempt", selected, labels);
                selectedRecordingId = attempts[manualRecordingIndex].recordingId;
            }
            else EditorGUILayout.HelpBox("No finalized recording for this trial.", MessageType.Info);
            using (new EditorGUI.DisabledScope(!manual.CanPrepare || attempts.Count == 0))
                if (GUILayout.Button("Prepare Video for ChatGPT")) {
                    try { manual.Prepare(attempts[manualRecordingIndex]); }
                    catch (Exception error) { EditorUtility.DisplayDialog("Video preparation unavailable", error.Message, "OK"); }
                }
            if (!string.IsNullOrEmpty(manual.Error)) EditorGUILayout.HelpBox(manual.Error, MessageType.Error);
            if (!string.IsNullOrEmpty(manual.PreparedPath)) {
                EditorGUILayout.SelectableLabel(manual.PreparedPath, GUILayout.Height(32));
                if (GUILayout.Button("Open Prepared Video Folder")) EditorUtility.RevealInFinder(Path.GetDirectoryName(manual.PreparedPath));
                if (GUILayout.Button("Open Prepared Video")) EditorUtility.OpenWithDefaultApp(manual.PreparedPath);
                EditorGUILayout.HelpBox("Preview the entire clip. Confirm it is suitable under the approved protocol and contains no visible target gesture, task label, object response, or identifying information.", MessageType.Warning);
                using (new EditorGUI.DisabledScope(manual.VideoReviewed))
                    if (GUILayout.Button("Confirm video reviewed and suitable for upload")) manual.ConfirmVideoReview();
                if (manual.VideoReviewed) EditorGUILayout.LabelField("Video review", "Confirmed and logged");
            }
            using (new EditorGUI.DisabledScope(!manual.VideoReviewed)) {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("Copy Standardized Prompt")) EditorGUIUtility.systemCopyBuffer = ManualLlmAssistance.StandardPrompt;
                if (GUILayout.Button("Open ChatGPT")) Application.OpenURL("https://chatgpt.com");
                EditorGUILayout.EndHorizontal();
            }
            using (new EditorGUI.DisabledScope(!manual.VideoReviewed || manual.AnalysisStarted))
                if (GUILayout.Button("Manual analysis started")) manual.StartAnalysis();
            using (new EditorGUI.DisabledScope(!manual.AnalysisStarted || manual.ResultAvailable))
                if (GUILayout.Button("ChatGPT result available")) manual.ConfirmResultAvailable();
            string[] options = new string[24]; options[0] = "Select ChatGPT result…"; options[1] = "Uncertain";
            for (int i = 1; i <= 22; i++) options[i + 1] = i + " — " + ManualLlmAssistanceLabel(i);
            manualPredictionIndex = EditorGUILayout.Popup("Recognized Gesture", manualPredictionIndex, options);
            manualConfidence = EditorGUILayout.Popup("Confidence", manualConfidence == "High" ? 0 : manualConfidence == "Low" ? 2 : 1,
                new[] { "High", "Medium", "Low" }) switch { 0 => "High", 2 => "Low", _ => "Medium" };
            manualModel = EditorGUILayout.TextField("Model label / version", manualModel);
            EditorGUILayout.LabelField("Original LLM response");
            manualResponse = EditorGUILayout.TextArea(manualResponse, GUILayout.MinHeight(54));
            using (new EditorGUI.DisabledScope(!manual.CanRecord || !manual.ResultAvailable || manualPredictionIndex == 0 || string.IsNullOrWhiteSpace(manualModel))) {
                if (!manual.PredictionRecorded && GUILayout.Button("Record LLM Prediction")) manual.RecordPrediction(manualPredictionIndex - 1, manualConfidence, manualModel, manualResponse);
                if (manual.PredictionRecorded && GUILayout.Button("Correct Entered Prediction")) {
                    if (!manual.FeedbackShownThisTrial || EditorUtility.DisplayDialog("Correct a displayed prediction?", "The participant may already have seen the earlier result. Both entries will remain in the event log.", "Record correction", "Cancel"))
                        manual.RecordPrediction(manualPredictionIndex - 1, manualConfidence, manualModel, manualResponse, true);
                }
            }
            if (manual.FeedbackShownThisTrial) EditorGUILayout.HelpBox("The participant has seen feedback on this trial. Corrections remain in the audit log; hide and show again to display the corrected result.", MessageType.Warning);
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("4  •  Participant feedback and object response", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!manual.PredictionRecorded || manual.Skipped || manual.FeedbackVisible || study.Recording.BlocksTrial))
                if (GUILayout.Button("Show Recognized Gesture")) manual.Show();
            using (new EditorGUI.DisabledScope(!manual.FeedbackVisible))
                if (GUILayout.Button("Hide Recognized Gesture")) manual.Hide();
            EditorGUILayout.EndHorizontal();
            using (new EditorGUI.DisabledScope(!manual.FeedbackVisible))
                if (GUILayout.Button("Clear LLM Feedback")) manual.Hide();
            EditorGUILayout.BeginHorizontal();
            using (new EditorGUI.DisabledScope(!manual.PredictionRecorded || manual.PredictedId == 0 || study.ResponseRecorded))
                if (GUILayout.Button("Apply Predicted Action")) manual.Apply();
            using (new EditorGUI.DisabledScope(!manual.PredictionRecorded || study.ResponseRecorded))
                if (GUILayout.Button("No Object Response")) manual.NoResponse();
            EditorGUILayout.EndHorizontal();
            showAssistanceRecovery = EditorGUILayout.Foldout(showAssistanceRecovery, "Unavailable or skip recovery", true);
            if (showAssistanceRecovery) {
            manualReason = EditorGUILayout.TextField("Reason", manualReason);
            using (new EditorGUI.DisabledScope(!manual.Eligible || manual.Resolved || string.IsNullOrWhiteSpace(manualReason)))
                if (GUILayout.Button("Mark LLM Unavailable / Skip Assistance") &&
                    EditorUtility.DisplayDialog("Skip manual assistance?", "This reason will be logged. Record the object response separately before advancing.", "Skip assistance", "Cancel")) manual.Skip(manualReason);
            }
            EditorGUILayout.EndVertical();
        }
        static string ManualLlmAssistanceLabel(int id) => ManualLlmAssistance.ActionNames[id - 1];

        void DrawManualResponse(MemorabilityStudyController study)
        {
            var protocol = study.Protocol;
            EditorGUILayout.Space();
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(protocol.Phase == StudyPhase.Recall ? "2  •  Human recall evaluation" : "2  •  Gesture and object response", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Requested action", protocol.ReferentId + " — " + StudyReferents.DisplayPrompt(protocol.ReferentId));
            if (protocol.Phase == StudyPhase.Recall)
                EditorGUILayout.LabelField("Recall evaluation", study.Evaluation?.ToString() ?? "Pending");
            else EditorGUILayout.LabelField("Gesture status", study.AttemptStatus == "" ? "Pending" : study.AttemptStatus);
            EditorGUILayout.LabelField("Object response", study.ResponseRecorded ?
                (study.ExecutedIntentId == 0 ? "None" : study.ExecutedIntentId + " — " + StudyReferents.DisplayPrompt(study.ExecutedIntentId)) : "Pending");
            if (protocol.Phase == StudyPhase.Training && protocol.Source == GestureSource.UD) {
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.NoGestureCreated))
                    if (GUILayout.Button("Demonstrate Object Animation")) Click(study, "demonstrate_object_animation_clicked", study.DemonstrateObjectAnimation);
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.GestureCreated || study.NoGestureCreated)) {
                    if (GUILayout.Button("Gesture Created")) Click(study, "gesture_created_clicked", study.MarkGestureCreated);
                    if (GUILayout.Button("No Gesture Created")) Click(study, "no_gesture_created_clicked", study.MarkNoGestureCreated);
                }
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.GestureCreated))
                    if (GUILayout.Button("Redefine Gesture")) Click(study, "redefine_gesture_clicked", study.RedefineGesture);
            } else if (protocol.Phase != StudyPhase.Recall) {
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.GesturePerformed))
                    if (GUILayout.Button("Gesture Performed")) Click(study, "gesture_performed_clicked", study.RecordGesturePerformed);
            } else {
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || study.Evaluation != null)) {
                    EditorGUILayout.BeginHorizontal();
                    if (GUILayout.Button("Correct")) Click(study, "human_evaluation_correct_clicked", () => study.RecordEvaluation(GestureEvaluation.Correct), "Correct");
                    if (GUILayout.Button("Incorrect")) Click(study, "human_evaluation_incorrect_clicked", () => study.RecordEvaluation(GestureEvaluation.Incorrect), "Incorrect");
                    if (GUILayout.Button("Ambiguous")) Click(study, "human_evaluation_ambiguous_clicked", () => study.RecordEvaluation(GestureEvaluation.Ambiguous), "Ambiguous");
                    if (GUILayout.Button("No Gesture")) Click(study, "human_evaluation_no_gesture_clicked", () => study.RecordEvaluation(GestureEvaluation.NoGesture), "NoGesture");
                    EditorGUILayout.EndHorizontal();
                }
                if (study.NeedsLlmRecallFeedback) {
                    EditorGUILayout.HelpBox("Review the saved clip in ChatGPT. Ask it to pick one of the 22 gestures, then compare its answer with the requested action.", MessageType.Info);
                    using (new EditorGUI.DisabledScope(!study.CanShowLlmRecallFeedback)) {
                        EditorGUILayout.BeginHorizontal();
                        if (GUILayout.Button("AI Correct")) Click(study, "ai_evaluation_correct_clicked", () => study.ShowLlmRecallFeedback(true), "Correct");
                        if (GUILayout.Button("AI Incorrect")) Click(study, "ai_evaluation_incorrect_clicked", () => study.ShowLlmRecallFeedback(false), "Incorrect");
                        EditorGUILayout.EndHorizontal();
                    }
                } else if (study.LlmRecallCorrect.HasValue) {
                    EditorGUILayout.LabelField("AI feedback shown", study.LlmRecallCorrect.Value ? "Correct" : "Incorrect");
                }
            }
            bool showResponseControls = protocol.Phase != StudyPhase.Recall || !protocol.configuration.includeLlmBlocks ||
                (study.CanChooseObjectResponse && !study.ResponseRecorded);
            if (showResponseControls && (protocol.Phase != StudyPhase.Recall || protocol.configuration.condition != "assisted" || study.ManualLlm.Skipped)) {
                if (study.ManualLlm.Skipped) EditorGUILayout.LabelField("After skipped assistance — choose the object response", EditorStyles.miniBoldLabel);
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanExecuteObjectAction))
                    if (GUILayout.Button("Execute Requested Action")) Click(study, "execute_requested_action_clicked", () => study.ExecuteManualAction(protocol.ReferentId), protocol.ReferentId.ToString());
                using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanChooseObjectResponse))
                    if (GUILayout.Button("No Object Response")) Click(study, "no_object_response_clicked", study.NoObjectResponse);
            }

            if (showResponseControls && protocol.Phase == StudyPhase.Recall && protocol.configuration.condition != "assisted")
            foreach (var category in new[] { "Movement", "Rotation", "Scaling", "Abstract Actions" }) {
                EditorGUILayout.LabelField(category, EditorStyles.boldLabel);
                int column = 0;
                for (int id = 1; id <= StudyReferents.Prompts.Length; id++) {
                    if (StudyReferents.Category(id) != category) continue;
                    if (column++ % 2 == 0) EditorGUILayout.BeginHorizontal();
                    var previous = GUI.backgroundColor;
                    if (id == protocol.ReferentId) GUI.backgroundColor = new Color(0.55f, 0.9f, 0.55f);
                    int actionId = id;
                    using (new EditorGUI.DisabledScope(!study.CanManualRespond || !study.CanExecuteObjectAction || study.ManualLlm.BlocksAdvance))
                        if (GUILayout.Button(id + " — " + StudyReferents.DisplayPrompt(id), GUILayout.MinWidth(250)))
                            Click(study, "individual_action_clicked", () => study.ExecuteManualAction(actionId), actionId.ToString());
                    GUI.backgroundColor = previous;
                    if (column % 2 == 0) EditorGUILayout.EndHorizontal();
                }
                if (column % 2 != 0) EditorGUILayout.EndHorizontal();
            }
            using (new EditorGUI.DisabledScope(!study.CanResetObjects))
                if (GUILayout.Button("Reset Objects")) Click(study, "reset_objects_clicked", study.ResetObjects);
            if (study.AnimationPending && !study.CanResetObjects && !study.CanAdvanceTrial)
                EditorGUILayout.HelpBox("Waiting for the object animation to finish before the next cue.", MessageType.Info);
            EditorGUILayout.EndVertical();
        }

        void DrawNextStep(MemorabilityStudyController study)
        {
            var protocol = study.Protocol;
            string next;
            if (protocol.Paused) next = "Resume the session.";
            else if (study.RequiresManualGestureRecording && study.Recording.CanStop) next = "Select Stop & Save when the gesture is finished.";
            else if (study.Recording.Active || study.Recording.Busy) next = "Watch the OBS recording status above.";
            else if (study.Recording.BlocksTrial) next = "Resolve the OBS recording state.";
            else if (protocol.IsTutorialTraining) {
                if (study.TutorialPlaying) next = "The assigned video is playing or loading in the headset.";
                else if (!protocol.TutorialShown) next = "Play the assigned video in the headset.";
                else if (study.TutorialPlayed) next = "Replay if the participant missed the clip, or begin reinforcement when they are ready.";
                else next = "Begin reinforcement when the participant is ready.";
            }
            else if (study.NeedsLlmRecallFeedback) next = "Review the gesture in ChatGPT and show the AI result.";
            else if (protocol.CanRecordResponse && protocol.configuration.recordGestures && !study.CanChooseObjectResponse &&
                !study.Recording.FootageVerified) next = "Finish the OBS footage check before the participant gestures.";
            else if (study.UseAutomaticGestureRecording && study.Recording.AwaitingAutomaticAttempt)
                next = study.Recording.ConnectionStatus != "Connected" ? "Wait for Unity to connect to OBS." :
                    study.GestureHandsTracked ? "Have the participant perform the gesture. OBS saves after the hands settle." :
                    "Wait for Quest hand tracking or use the manual recording controls.";
            else if (protocol.Phase == StudyPhase.Recall && protocol.configuration.recordGestures &&
                study.Recording.CurrentTrialSavedAttempts.Count == 0 && study.Evaluation == null)
                next = "Select Start Recording before the gesture, then Stop & Save before scoring recall.";
            else if (study.Evaluation == null && protocol.Phase == StudyPhase.Recall) next = "Record the human recall evaluation.";
            else if (protocol.Phase == StudyPhase.Recall && protocol.configuration.condition == "assisted" && !study.ManualLlm.Resolved) {
                var manual = study.ManualLlm;
                if (study.Recording.CurrentTrialSavedAttempts.Count == 0) next = "Save a valid gesture recording, or document why assistance is unavailable.";
                else if (manual.Preparing) next = "Wait for video preparation to finish.";
                else if (string.IsNullOrEmpty(manual.PreparedPath)) next = "Select an attempt and prepare the video.";
                else if (!manual.AnalysisStarted) next = "Review the prepared clip, then copy the prompt and open ChatGPT.";
                else if (!manual.ResultAvailable) next = "Wait for ChatGPT, then confirm that its result is available.";
                else if (!manual.PredictionRecorded) next = "Select and record ChatGPT's prediction.";
                else next = "Choose when to show feedback and whether to apply the predicted action.";
            }
            else if (!study.ResponseRecorded) next = "Record the object response.";
            else if (!study.CanAdvanceTrial) next = "Wait for the animation to finish.";
            else next = "Ready for the next cue.";
            EditorGUILayout.HelpBox("NEXT STEP  •  " + next, MessageType.Info);
        }

        void Draw()
        {
            EditorGUILayout.HelpBox("Score recall and trigger object responses here. For incorrect recalls in LLM blocks, review the clip in ChatGPT and enter the AI result here.", MessageType.Info);
            var study = UnityEngine.Object.FindObjectOfType<MemorabilityStudyController>();
            if (!EditorApplication.isPlaying) {
                EditorGUILayout.HelpBox("Use Run Memorability Study, then enter the session details here. This does not start a participant record automatically.", MessageType.Info);
                DrawObsConnection(null);
                if (GUILayout.Button("Run Memorability Study")) { MemorabilityStudySetup.RunStudy(); GUIUtility.ExitGUI(); }
                return;
            }
            if (study == null) { EditorGUILayout.HelpBox("The memorability scene is not active. Stop Play and use Run Memorability Study.", MessageType.Warning); return; }
            DrawObsConnection(study.Recording);
            if (study.Error != null) EditorGUILayout.HelpBox(study.Error, MessageType.Error);
            if (study.Protocol == null) {
                configuration.pairId = EditorGUILayout.TextField("Pair / study ID", configuration.pairId);
                configuration.runId = EditorGUILayout.TextField("Run ID", configuration.runId);
                configuration.approvedExternalProcessing = EditorGUILayout.Toggle("Approved recording + external processing", configuration.approvedExternalProcessing);
                configuration.participantId = EditorGUILayout.TextField("Participant ID (pseudonym)", configuration.participantId);
                configuration.includeLlmBlocks = !EditorGUILayout.Toggle("Legacy three-block mode", !configuration.includeLlmBlocks);
                if (!configuration.includeLlmBlocks) {
                    configuration.condition = EditorGUILayout.Popup("Condition", configuration.condition == "assisted" ? 1 : 0,
                        new[] { "baseline", "assisted" }) == 1 ? "assisted" : "baseline";
                    configuration.assignedConditionOrder = EditorGUILayout.Popup("Assigned order",
                        configuration.assignedConditionOrder == "assisted-first" ? 1 : 0,
                        new[] { "baseline-first", "assisted-first" }) == 1 ? "assisted-first" : "baseline-first";
                    configuration.runOrdinal = EditorGUILayout.IntSlider("Run ordinal", configuration.runOrdinal, 1, 2);
                } else configuration.condition = "baseline";
                configuration.group = EditorGUILayout.IntSlider("Latin-square group", configuration.group, 1,
                    configuration.includeLlmBlocks ? MemorabilityProtocol.FullStudyGroupCount : 3);
                configuration.seed = EditorGUILayout.IntField("Randomization seed", configuration.seed);
                if (GUILayout.Button("Choose a new seed")) configuration.seed = Guid.NewGuid().GetHashCode();
                configuration.pilot = EditorGUILayout.Toggle("PILOT / not measured data", configuration.pilot);
                if (configuration.pilot)
                    EditorGUILayout.HelpBox("Pilot sessions may use explicitly marked tutorial placeholders. They are not a replication with the original gesture sets.", MessageType.Warning);
                configuration.materialsManifest = EditorGUILayout.TextField("Tutorial manifest JSON", configuration.materialsManifest);
                if (GUILayout.Button("Select tutorial manifest")) {
                    var selected = EditorUtility.OpenFilePanel("Original gesture tutorial manifest", "", "json");
                    if (!string.IsNullOrEmpty(selected)) configuration.materialsManifest = selected;
                }
                if (configuration.condition == "assisted") {
                    configuration.captureSeconds = EditorGUILayout.IntSlider("Buffer seconds", configuration.captureSeconds, 3, 15);
                    configuration.captureFps = EditorGUILayout.IntSlider("Capture FPS", configuration.captureFps, 2, 15);
                    configuration.captureWidth = EditorGUILayout.IntField("Frame width", configuration.captureWidth);
                    configuration.captureHeight = EditorGUILayout.IntField("Frame height", configuration.captureHeight);
                    configuration.submittedFrameCap = EditorGUILayout.IntSlider("Submitted frame cap", configuration.submittedFrameCap, 2, GestureInference.MaxFrames);
                    EditorGUILayout.LabelField("Reference policy", "none (semantic only)");
                }
                configuration.recordingReference = EditorGUILayout.TextField("External video reference", configuration.recordingReference);
                researchRoot = EditorGUILayout.TextField("Research Data Directory", researchRoot);
                if (GUILayout.Button("Browse Storage Location")) {
                    var chosen = EditorUtility.OpenFolderPanel("Research Data Directory", researchRoot, "");
                    if (!string.IsNullOrEmpty(chosen)) researchRoot = chosen;
                }
                string shownRoot = string.IsNullOrWhiteSpace(researchRoot) ?
                    Path.Combine(Application.persistentDataPath, "MemorabilitySessions") : researchRoot;
                using (new EditorGUI.DisabledScope(!Directory.Exists(shownRoot)))
                    if (GUILayout.Button("Open Research Data Directory")) EditorUtility.RevealInFinder(shownRoot);
                EditorPrefs.SetString("MotionMind.ResearchDataDirectory", researchRoot);
                configuration.researchDataDirectory = researchRoot;
                if (configuration.pilot) configuration.recordGestures = EditorGUILayout.Toggle("Record gestures with OBS", configuration.recordGestures);
                else configuration.recordGestures = true;
                recordingStartKey = (KeyCode)EditorGUILayout.EnumPopup("Start recording key", recordingStartKey);
                recordingStopKey = (KeyCode)EditorGUILayout.EnumPopup("Stop recording key", recordingStopKey);
                if (recordingStartKey == recordingStopKey || recordingStartKey == KeyCode.UpArrow || recordingStopKey == KeyCode.UpArrow ||
                    recordingStartKey == KeyCode.RightArrow || recordingStopKey == KeyCode.RightArrow)
                    EditorGUILayout.HelpBox("Choose different recording keys; Up/Right Arrow are reserved for study controls.", MessageType.Error);
                else {
                    EditorPrefs.SetInt("MotionMind.ObsStartKey", (int)recordingStartKey);
                    EditorPrefs.SetInt("MotionMind.ObsStopKey", (int)recordingStopKey);
                }

                bool shortcutConflict = recordingStartKey == recordingStopKey ||
                    recordingStartKey == KeyCode.UpArrow || recordingStopKey == KeyCode.UpArrow ||
                    recordingStartKey == KeyCode.RightArrow || recordingStopKey == KeyCode.RightArrow;
                if (study.Recording.BlocksTrial) {
                    string details = study.Recording.RecordingStatus;
                    if (study.Recording.Uncertain || details == "OBS recording outside study")
                        details += " Check OBS and stop the active recording there if appropriate.";
                    else if (study.Recording.CanStopTest)
                        details += " Use Stop Test Recording above.";
                    EditorGUILayout.HelpBox("Session start is paused while OBS is busy or its recording state is unresolved. " + details,
                        MessageType.Warning);
                }
                using (new EditorGUI.DisabledScope(shortcutConflict || study.Recording.BlocksTrial))
                    if (GUILayout.Button("Begin participant session")) {
                        QuestCameraPreview.OpenForStudy();
                        study.Begin(configuration);
                    }
                return;
            }

            var protocol = study.Protocol;
            string trialKey = study.Log.sessionId + "/" + protocol.BlockIndex + "/" + protocol.Phase + "/" + protocol.TrialIndex;
            if (displayedTrialKey != trialKey) {
                displayedTrialKey = trialKey; selectedRecordingId = null; manualRecordingIndex = manualPredictionIndex = 0;
                manualResponse = manualReason = "";
            }
            EditorGUILayout.LabelField(protocol.configuration.pilot ? "PILOT SESSION" : "MEASURED SESSION", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(protocol.configuration.participantId + "  •  " + protocol.BlockLabel + "  •  " + protocol.Phase +
                (protocol.HasTrial ? "  •  Trial " + (protocol.TrialIndex + 1) + "/22" : ""), EditorStyles.largeLabel);
            var elapsed = study.Log.SessionElapsed;
            EditorGUILayout.LabelField("Session timer", string.Format("{0:00}:{1:00}:{2:00}.{3:000}",
                (int)elapsed.TotalHours, elapsed.Minutes, elapsed.Seconds, elapsed.Milliseconds));
            EditorGUILayout.LabelField("Timing", protocol.configuration.participantId + " • " + protocol.BlockLabel + " • " + protocol.Phase +
                (protocol.HasTrial ? " • " + (protocol.TrialIndex + 1) : "") + " • " + study.Log.TimingStatus);
            EditorGUILayout.LabelField("Last timing event", study.Log.LastTimingEvent + "  " + study.Log.LastTimingUtc);
            if (protocol.Paused) EditorGUILayout.HelpBox("Session paused. Resume after the interruption is resolved.", MessageType.Warning);
            if (!study.HeadTracked) EditorGUILayout.HelpBox("Headset tracking unavailable. Participant actions are paused.", MessageType.Warning);
            else if (!study.HeadsetHasInputFocus)
                EditorGUILayout.HelpBox("Return to the study in the headset to continue.", MessageType.Warning);
            if (protocol.HasTrial) DrawNextStep(study);
            showSessionDetails = EditorGUILayout.Foldout(showSessionDetails, "Session details and files", true);
            if (showSessionDetails) {
                EditorGUILayout.LabelField("Session ID", study.Log.sessionId);
                EditorGUILayout.LabelField("Run ID", protocol.configuration.runId);
                if (!protocol.configuration.includeLlmBlocks)
                    EditorGUILayout.LabelField("Condition / run", protocol.configuration.condition + " / " + protocol.configuration.runOrdinal);
                EditorGUILayout.LabelField("Block", (protocol.BlockIndex + 1) + " of " + protocol.blocks.Length);
                EditorGUILayout.LabelField("Responses", protocol.Responses + " / " + protocol.TotalResponses);
                EditorGUILayout.SelectableLabel(study.Log.directory, GUILayout.Height(28));
                if (GUILayout.Button("Open session folder")) EditorUtility.RevealInFinder(study.Log.directory);
                if (GUILayout.Button("Open current block logs"))
                    EditorUtility.RevealInFinder(study.Log.BlockDirectory(protocol.BlockIndex + 1));
                if (study.Log.participantRecordingDirectory != null && GUILayout.Button("Open participant recordings"))
                    EditorUtility.RevealInFinder(study.Log.participantRecordingDirectory);
            }
            if (protocol.HasTrial) {
                EditorGUILayout.LabelField("Trial / referent", (protocol.TrialIndex + 1) + " of 22 / " + protocol.ReferentId);
                EditorGUILayout.HelpBox(StudyReferents.DisplayPrompt(protocol.ReferentId), MessageType.None);
                if (protocol.IsTutorialTraining) {
                    if (!study.TutorialPlaying) {
                        using (new EditorGUI.DisabledScope(protocol.Paused || !study.HeadsetReady)) {
                            if (!protocol.TutorialShown || study.TutorialPlayed) {
                                if (GUILayout.Button(study.TutorialPlayed ? "Replay gesture video" : "Play assigned gesture tutorial"))
                                    Click(study, study.TutorialPlayed ? "replay_gesture_video_clicked" : "play_assigned_gesture_tutorial_clicked", study.PlayTutorial);
                            }
                            if (protocol.configuration.pilot && !protocol.TutorialShown && GUILayout.Button("PILOT ONLY: use tutorial placeholder"))
                                Click(study, "pilot_tutorial_placeholder_clicked", study.ConfirmPilotTutorial);
                        }
                    }
                } else {
                    DrawRecording(study);
                    DrawManualResponse(study);
                    if (protocol.Phase == StudyPhase.Recall && protocol.configuration.condition == "assisted") {
                        DrawManualLlm(study);
                        showLegacyInstantAssistance = EditorGUILayout.Foldout(showLegacyInstantAssistance, "Legacy Instant backend controls", true);
                        if (showLegacyInstantAssistance) DrawAssistance(study);
                    }
                }
                EditorGUILayout.Space();
                using (new EditorGUI.DisabledScope(!study.CanAdvanceTrial || study.ManualLlm.BlocksAdvance))
                    if (GUILayout.Button(protocol.IsTutorialTraining ? "Begin reinforcement (Up arrow)" : "Next phase / cue (Up arrow)", GUILayout.Height(32)))
                        Click(study, protocol.IsTutorialTraining ? "begin_reinforcement_clicked" : "next_cue_clicked", study.Next);
                if (protocol.CanSkipToRecall)
                    using (new EditorGUI.DisabledScope(!study.CanSkipToRecall))
                        if (GUILayout.Button("Skip to Test")) Click(study, "skip_to_test_clicked", study.SkipToRecall);
            }
            else if (protocol.Phase == StudyPhase.Drawing) {
                double remaining = protocol.DrawingRemaining(study.Now);
                EditorGUILayout.HelpBox("Headset off: participant draws their favourite animal. Remaining: " + Math.Ceiling(remaining) + " seconds. Pausing does not stop the retention interval.", MessageType.Info);
                using (new EditorGUI.DisabledScope(protocol.Paused || remaining > 0))
                    if (GUILayout.Button("Drawing complete → show recall instructions")) Click(study, "drawing_complete_clicked", study.Next);
            }
            else if (protocol.Phase == StudyPhase.RecallInstructions || protocol.Phase == StudyPhase.BetweenBlocks) {
                using (new EditorGUI.DisabledScope(protocol.Paused || !study.HeadsetReady))
                    if (GUILayout.Button(protocol.Phase == StudyPhase.RecallInstructions ? "Instructions read aloud / questions answered → begin recall" :
                        "Begin " + protocol.blocks[protocol.BlockIndex + 1].Label + " block"))
                        Click(study, protocol.Phase == StudyPhase.RecallInstructions ? "begin_recall_clicked" : "begin_next_block_clicked", study.Next);
            }
            if (protocol.Phase == StudyPhase.Completed || protocol.Phase == StudyPhase.Aborted) {
                EditorGUILayout.HelpBox("Session ended. Preserve the session folder and external recording. Use the recall-coding.csv in each block folder to code that block. Stop and restart Play for another participant.", MessageType.Info);
                return;
            }
            using (new EditorGUI.DisabledScope(protocol.Paused && !study.HeadsetReady))
                if (GUILayout.Button(protocol.Paused ? "Resume session" : "Pause session"))
                    Click(study, protocol.Paused ? "resume_session_clicked" : "pause_session_clicked", study.TogglePause);
            note = EditorGUILayout.TextField("Researcher note", note);
            if (GUILayout.Button("Record note / video synchronization marker")) { Click(study, "record_note_clicked", () => study.AddNote(note), note); note = ""; }
            if (GUILayout.Button("Abort session"))
                if (EditorUtility.DisplayDialog("End this session?",
                    "This will stop and save any confirmed study recording, retain existing records, and mark the session aborted.",
                    "Abort", "Continue")) Click(study, "abort_session_clicked", study.Abort);
        }
    }
}
