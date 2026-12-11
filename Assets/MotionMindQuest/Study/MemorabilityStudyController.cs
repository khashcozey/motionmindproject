using System;
using System.IO;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.Video;
using UnityEngine.XR;

namespace MotionMind.Study
{
    public class MemorabilityStudyController : MonoBehaviour
    {
        public Text phaseLabel, promptLabel;
        public Animator cube, sphere;
        public RawImage tutorialSurface;
        public bool requiresHeadset = true;
        public MemorabilityProtocol Protocol { get; private set; }
        public MemorabilitySessionLog Log { get; private set; }
        public string Error { get; private set; }
        public bool ResponseRecorded { get; private set; }
        public ObsGestureRecording Recording { get; private set; }
        public bool AutomaticGestureRecording { get; set; } = true;
        public bool RequiresManualGestureRecording => Protocol?.Phase == StudyPhase.Reinforcement ||
            (Protocol?.Phase == StudyPhase.Recall && Protocol.configuration.includeLlmBlocks);
        public bool UseAutomaticGestureRecording => AutomaticGestureRecording && Protocol != null && !RequiresManualGestureRecording;
        public bool GestureHandsTracked { get; private set; }
        public ManualLlmAssistance ManualLlm { get; private set; }
        public GestureEvaluation? Evaluation { get; private set; }
        public bool? LlmRecallCorrect { get; private set; }
        public bool NeedsLlmRecallFeedback => Protocol?.Phase == StudyPhase.Recall &&
            Protocol.blocks[Protocol.BlockIndex].forLlm && Evaluation == GestureEvaluation.Incorrect && !LlmRecallCorrect.HasValue;
        public bool CanShowLlmRecallFeedback => NeedsLlmRecallFeedback && Protocol.CanRecordResponse &&
            HeadsetReady && !Recording.BlocksTrial;
        public bool GestureCreated { get; private set; }
        public bool NoGestureCreated { get; private set; }
        public bool GesturePerformed { get; private set; }
        public bool CanChooseObjectResponse => Protocol != null && (Protocol.Phase == StudyPhase.Recall ? Evaluation != null && !NeedsLlmRecallFeedback :
            Protocol.Phase == StudyPhase.Training && Protocol.Source == GestureSource.UD ? GestureCreated || NoGestureCreated : GesturePerformed);
        public bool CanExecuteObjectAction => CanChooseObjectResponse && !NoGestureCreated && Evaluation != GestureEvaluation.NoGesture;
        public string AttemptStatus => Protocol == null ? "" : Protocol.Phase == StudyPhase.Training && Protocol.Source == GestureSource.UD ?
            NoGestureCreated ? "not_created" : GestureCreated ? "created" : "" : Protocol.Phase == StudyPhase.Recall ?
            Evaluation == null ? "" : Evaluation == GestureEvaluation.NoGesture ? "not_attempted" : "attempted" : GesturePerformed ? "performed" : "";
        public int ExecutedIntentId { get; private set; }
        public bool AnimationPending { get; private set; }
        public bool CanResetObjects => Protocol != null && Protocol.HasTrial && !Protocol.Paused && AnimationPending && AnimationFinished && !Recording.BlocksTrial;
        public bool CanAdvanceTrial => Protocol != null && Protocol.HasTrial && !Protocol.Paused && !Recording.BlocksTrial && HeadsetReady && !NeedsLlmRecallFeedback &&
            (Protocol.IsTutorialTraining ? Protocol.TutorialShown && !TutorialPlaying : ResponseRecorded && AnimationFinished);
        public bool CanSkipToRecall => Protocol?.CanSkipToRecall == true && HeadsetReady && !Recording.BlocksTrial && !aborting && !fatalLoggingError;
        public bool CanManualRespond => Protocol != null && Protocol.CanRecordResponse && !ResponseRecorded && !PredictedApplied && !AnimationPending && !Recording.BlocksTrial && HeadsetReady &&
            !(Protocol.configuration.condition == "assisted" && Protocol.Phase == StudyPhase.Recall && UnaidedObservation == null) &&
            !(Protocol.configuration.condition == "assisted" && Protocol.Phase == StudyPhase.Recall && AiState == "analyzing");
        public GestureCapture Capture { get; private set; } = new GestureCapture();
        public string BackendUrl = "http://127.0.0.1:8765";
        public string BackendStatus { get; private set; } = "Not checked";
        public string UnaidedObservation { get; private set; }
        public string AiState { get; private set; } = "idle";
        public string AiError { get; private set; }
        public InferenceEnvelope AiResult { get; private set; }
        public bool PredictedApplied { get; private set; }
        public bool CanAnalyzeAttempt => HeadTracked && (UnaidedObservation == "incomplete" || UnaidedObservation == "unsuccessful");
        public bool CanAskAi => Protocol != null && GestureInference.Eligible(Protocol.configuration, Protocol.Phase,
            Protocol.Paused, ResponseRecorded, CanAnalyzeAttempt,
            Capture.Frozen != null, AiState == "analyzing", PredictedApplied) && !Recording.BlocksTrial;
        int trialEpoch;
        Coroutine pending;
        AiAudit audit;
        public bool TutorialPlaying => preparingVideo || tutorialSurface.gameObject.activeSelf;
        public bool TutorialPlayed { get; private set; }
        // Used by automated Play-mode checks to isolate their pilot records.
        public string SessionOutputRoot { get; set; }
        public double Now => Time.realtimeSinceStartupAsDouble;
        public bool HeadTracked {
            get {
                if (!requiresHeadset) return true;
                var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
                return head.isValid && head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
            }
        }
        public bool HeadsetHasInputFocus => !requiresHeadset || !OVRPlugin.initialized || OVRManager.hasInputFocus;
        public bool HeadsetReady => HeadTracked && HeadsetHasInputFocus;

        GestureMaterials materials;
        Transform worldStimuli;
        RectTransform recallFeedbackPanel;
        GameObject recallCheckmark, recallCross;
        Text recallAiMessage, recallAiAnalyzing;
        static readonly Color RecallGreen = new Color32(90, 242, 128, 255);
        static readonly Color RecallRed = new Color32(255, 88, 88, 255);
        Vector3 initialCubePosition, initialSpherePosition;
        Quaternion initialCubeRotation, initialSphereRotation;
        Vector3 initialCubeScale, initialSphereScale;
        const int SoloShrinkId = 14;
        const float SoloShrinkStartFactor = 1.5f;
        bool enabledStudyMsaa;
        VideoPlayer video;
        RenderTexture videoTexture;
        bool preparingVideo, fatalLoggingError, ending, drawingAlarmPlayed;
        bool aborting, automaticRecordingStarted;
        double lastGestureMotion = double.NegativeInfinity;
        const double GestureQuietSeconds = 1.25;
        const double GestureStartWindowSeconds = 0.35;
        TrackedGestureHand[] gestureHands;
        double animationStartedAt;
        double animationMinimumSeconds;
        bool cubeActionSeen, sphereActionSeen;
        bool animationStartedLogged;
        bool animationCompletedLogged;
        string cubeActionClip, sphereActionClip;
        bool AnimationFinished {
            get {
                if (!AnimationPending) return true;
                bool cubeFinished = ActionAnimatorFinished(cube, cubeActionClip, ref cubeActionSeen);
                bool sphereFinished = ActionAnimatorFinished(sphere, sphereActionClip, ref sphereActionSeen);
                return Now - animationStartedAt >= animationMinimumSeconds && cubeFinished && sphereFinished;
            }
        }

        static bool ActionAnimatorFinished(Animator animator, string expectedClip, ref bool seen)
        {
            if (expectedClip == null) return true;
            if (animator.IsInTransition(0)) return false;
            var clips = animator.GetCurrentAnimatorClipInfo(0);
            bool playing = clips.Length > 0 && clips[0].clip != null && clips[0].clip.name == expectedClip;
            if (playing) {
                seen = true;
                return animator.GetCurrentAnimatorStateInfo(0).normalizedTime >= 1f;
            }
            return seen;
        }

        static float ClipLength(Animator animator, string clipName) => clipName == null ? 0f :
            animator.runtimeAnimatorController.animationClips.First(clip => clip.name == clipName).length;

        void Awake()
        {
            StudyControlInput.Reset();
            Recording = gameObject.AddComponent<ObsGestureRecording>();
            ManualLlm = gameObject.AddComponent<ManualLlmAssistance>();
            initialCubePosition = cube.transform.localPosition;
            initialSpherePosition = sphere.transform.localPosition;
            initialCubeRotation = cube.transform.localRotation;
            initialSphereRotation = sphere.transform.localRotation;
            initialCubeScale = cube.transform.localScale;
            initialSphereScale = sphere.transform.localScale;
            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.isLooping = false;
            video.source = VideoSource.Url;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.audioOutputMode = VideoAudioOutputMode.Direct;
            videoTexture = new RenderTexture(1280, 720, 0);
            video.targetTexture = videoTexture;
            tutorialSurface.texture = videoTexture;
            tutorialSurface.gameObject.SetActive(false);
            video.prepareCompleted += OnVideoPrepared;
            video.loopPointReached += OnVideoEnded;
            video.errorReceived += OnVideoError;
            phaseLabel.text = "Waiting for the researcher";
            promptLabel.text = "Please wait for session setup.";
        }

        void Update()
        {
            if (Protocol == null || fatalLoggingError) return;
            if (AnimationPending) {
                ActionAnimatorFinished(cube, cubeActionClip, ref cubeActionSeen);
                ActionAnimatorFinished(sphere, sphereActionClip, ref sphereActionSeen);
                if (!animationStartedLogged && (cubeActionSeen || sphereActionSeen)) {
                    animationStartedLogged = true;
                    Log.Timing("animation_started", "system", Protocol, actionId: ExecutedIntentId == 0 ? (int?)null : ExecutedIntentId);
                }
                if (!animationCompletedLogged && AnimationFinished) {
                    Log.Timing("animation_completed", "system", Protocol, actionId: ExecutedIntentId == 0 ? (int?)null : ExecutedIntentId);
                    animationCompletedLogged = true;
                }
            }
            if (Protocol.HasTrial && !Protocol.Paused) {
                if (!HeadTracked) Act(() => SetPaused(true, "tracking_lost_session_paused"));
                else if (!HeadsetHasInputFocus) Act(() => SetPaused(true, "headset_input_focus_lost_session_paused"));
            }
            if (Protocol.configuration.condition == "assisted" && Protocol.Phase == StudyPhase.Recall && !Protocol.Paused && !ResponseRecorded) Capture.Update();
            if (Protocol.Phase == StudyPhase.Drawing && !drawingAlarmPlayed && Protocol.DrawingRemaining(Now) <= 0) {
                drawingAlarmPlayed = true;
                Act(() => {
                    Log.Timing("drawing_interval_expired", "system", Protocol);
                    Log.Append("drawing_interval_elapsed", Protocol, Now);
#if UNITY_EDITOR
                    if (!Application.isBatchMode) UnityEditor.EditorApplication.Beep();
#endif
                });
            }
            if (StudyControlInput.Pressed(KeyCode.UpArrow)) {
                Log.Timing(Protocol.IsTutorialTraining ? "begin_reinforcement_clicked" :
                    Protocol.Phase == StudyPhase.Drawing ? "drawing_complete_clicked" :
                    Protocol.Phase == StudyPhase.RecallInstructions ? "begin_recall_clicked" :
                    Protocol.Phase == StudyPhase.BetweenBlocks ? "begin_next_block_clicked" : "next_cue_clicked",
                    "keyboard_shortcut", Protocol);
                Next();
            }
        }

        void LateUpdate()
        {
            if (automaticRecordingStarted && !Recording.Active && !Recording.Busy)
                automaticRecordingStarted = false;

            bool canWatch = UseAutomaticGestureRecording && !aborting && !fatalLoggingError &&
                Protocol.configuration.recordGestures && Protocol.CanRecordResponse &&
                !ResponseRecorded && !AnimationPending && HeadsetReady &&
                Recording.FootageVerified && (automaticRecordingStarted || Recording.AwaitingAutomaticAttempt);
            if (!canWatch) {
                ResetGestureMotion();
                if (automaticRecordingStarted) Recording.StopAndSave();
                return;
            }

            if (gestureHands == null)
                gestureHands = FindObjectsByType<OVRHand>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                    .Select(hand => new TrackedGestureHand(hand)).ToArray();

            double now = Now;
            GestureHandsTracked = false;
            foreach (var hand in gestureHands) {
                if (hand.Sample(automaticRecordingStarted ? 0.015f : 0.025f)) lastGestureMotion = now;
                GestureHandsTracked |= hand.Tracked;
            }

            if (automaticRecordingStarted) {
                if (now - lastGestureMotion >= GestureQuietSeconds && Recording.Duration >= 0.5)
                    Recording.StopAndSave();
            } else if (GestureHandsTracked && now - lastGestureMotion <= GestureStartWindowSeconds && Recording.CanStart) {
                automaticRecordingStarted = true;
                Log.Timing("recording_automatically_triggered", "system", Protocol);
                Recording.StartRecording();
            }
        }

        void ResetGestureMotion()
        {
            GestureHandsTracked = false;
            lastGestureMotion = double.NegativeInfinity;
            if (gestureHands == null) return;
            foreach (var hand in gestureHands) hand.Reset();
        }

        sealed class TrackedGestureHand
        {
            readonly OVRHand hand;
            readonly OVRSkeleton skeleton;
            Vector3[] reference;
            public bool Tracked { get; private set; }

            public TrackedGestureHand(OVRHand hand)
            {
                this.hand = hand;
                skeleton = hand.GetComponent<OVRSkeleton>();
            }

            public void Reset() { Tracked = false; }

            public bool Sample(float distance)
            {
                if (hand == null || !hand.isActiveAndEnabled || !hand.IsDataValid || !hand.IsDataHighConfidence ||
                    hand.IsSystemGestureInProgress || skeleton == null || !skeleton.IsDataValid ||
                    skeleton.Bones == null || skeleton.Bones.Count == 0) {
                    Reset();
                    return false;
                }

                var bones = skeleton.Bones;
                if (reference == null || reference.Length != bones.Count) {
                    reference = new Vector3[bones.Count];
                    Reset();
                }
                bool moved = false;
                if (Tracked) {
                    float threshold = distance * distance;
                    for (int i = 0; i < bones.Count; i++) {
                        if ((bones[i].Transform.position - reference[i]).sqrMagnitude < threshold) continue;
                        moved = true;
                        break;
                    }
                }
                if (!Tracked || moved)
                    for (int i = 0; i < bones.Count; i++) reference[i] = bones[i].Transform.position;
                Tracked = true;
                return moved;
            }
        }

        public void Begin(StudyConfiguration configuration)
        {
            Act(() => {
                if (Protocol != null) throw new InvalidOperationException("A session already exists in this Play run. Stop and restart Play for a new participant.");
                if (!HeadsetReady) throw new InvalidOperationException("The study must be visible in the tracked headset before the session begins.");
                if (string.IsNullOrWhiteSpace(configuration.pairId) || configuration.pairId == "UNASSIGNED" ||
                    string.IsNullOrWhiteSpace(configuration.runId) || configuration.runId == "UNASSIGNED")
                    throw new InvalidOperationException("Enter explicit pair and run IDs.");
                if (!configuration.pilot && (!requiresHeadset || string.IsNullOrWhiteSpace(configuration.recordingReference)))
                    throw new InvalidOperationException("Measured sessions require the headset and an external video-recording reference.");
                materials = string.IsNullOrWhiteSpace(configuration.materialsManifest) ? null : GestureMaterials.Load(configuration.materialsManifest);
                if (!configuration.pilot) {
                    if (materials == null) throw new InvalidOperationException("Original ED/XD tutorial materials are missing. Use a pilot session until they are supplied.");
                    materials.ValidateMeasuredSession();
                }
                var protocol = new MemorabilityProtocol(configuration);
                string researchRoot = SessionOutputRoot ?? ResearchStorage.PrepareRoot(configuration.researchDataDirectory);
                string participantFolder = ResearchStorage.SafeId(protocol.configuration.participantId);
                string participantRecordings = null;
                string outputRoot;
                if (protocol.configuration.includeLlmBlocks) {
                    participantRecordings = Path.Combine(researchRoot, participantFolder);
                    outputRoot = Path.Combine(researchRoot, "Study Sessions", participantFolder);
                    ResearchStorage.PrepareGestureDirectories(participantRecordings, protocol.blocks);
                } else {
                    outputRoot = SessionOutputRoot ?? Path.Combine(researchRoot, participantFolder,
                        configuration.condition == "assisted" ? "LLM_Assisted" : "Baseline");
                }
                var log = new MemorabilitySessionLog(protocol, materials, Now, outputRoot, participantRecordings);
                Protocol = protocol;
                Log = log;
                Log.Timing("begin_participant_session_clicked", "researcher_button", Protocol);
                Recording.BeginSession(log, protocol, this);
                PlaceWorldStimuli();
                Capture.BufferSeconds = configuration.captureSeconds;
                Capture.FrameRate = configuration.captureFps;
                Capture.Width = configuration.captureWidth;
                Capture.Height = configuration.captureHeight;
                if (configuration.condition == "assisted") Capture.UseQuest(this);
                EnterState();
            });
        }

        void PlaceWorldStimuli()
        {
            // The inherited scene places its real 3D meshes under the head camera at z=10.
            // Anchor their parent transforms once, so head motion never drags the stimuli.
            var head = Camera.main;
            if (head == null) throw new InvalidOperationException("The tracked study camera is missing.");
            Vector3 headPosition = head.transform.position;
            Quaternion headRotation = head.transform.rotation;
            var rig = head.GetComponentInParent<OVRCameraRig>();
            var device = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (requiresHeadset && rig != null && rig.trackingSpace != null &&
                device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 trackedPosition) &&
                device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion trackedRotation)) {
                headPosition = rig.trackingSpace.TransformPoint(trackedPosition);
                headRotation = rig.trackingSpace.rotation * trackedRotation;
            }
            var forward = Vector3.ProjectOnPlane(headRotation * Vector3.forward, Vector3.up).normalized;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            worldStimuli = new GameObject("World-fixed study stimuli").transform;
            worldStimuli.position = headPosition + forward * 1.8f - Vector3.up * 0.12f;
            worldStimuli.rotation = Quaternion.LookRotation(forward, Vector3.up);
            worldStimuli.localScale = Vector3.one * 0.2f;

            Place(cube.transform.parent, "CubeParent", new Vector3(1.2f, 0, 0), 1.5f);
            Place(sphere.transform.parent, "SphereParent", new Vector3(-1.2f, 0, 0), 1.4f);
            Place(GameObject.Find("Cylinder")?.transform, "Cylinder", new Vector3(-2.8f, 0, 0), 0.7f);
            Place(GameObject.Find("CapsuleParent")?.transform, "CapsuleParent", new Vector3(2.8f, 0, 0), 1.1f);
            PlaceParticipantInstructions(head);
            PlaceTutorialPanel(head);
            ManualLlm.Initialize(this, promptLabel);
            if (requiresHeadset && QualitySettings.antiAliasing == 0) {
                QualitySettings.antiAliasing = 2;
                enabledStudyMsaa = true;
            }
            head.allowMSAA = true;
        }

        void PlaceTutorialPanel(Camera head)
        {
            var canvas = tutorialSurface.GetComponentInParent<Canvas>(true);
            var panel = (RectTransform)canvas.transform;
            panel.SetParent(worldStimuli, false);
            // Keep the video below the instructions and in front of the stimulus meshes.
            panel.localPosition = new Vector3(0, 0, -1.25f);
            panel.localRotation = Quaternion.identity;
            panel.localScale = Vector3.one * 0.005f;
            canvas.worldCamera = head;
        }

        void PlaceParticipantInstructions(Camera head)
        {
            var canvas = new GameObject("Room-fixed participant instructions", typeof(RectTransform), typeof(Canvas))
                .GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = head;
            var panel = (RectTransform)canvas.transform;
            panel.SetParent(worldStimuli, false);
            panel.localPosition = new Vector3(0, 2.4f, 0);
            panel.localScale = Vector3.one * 0.006f;
            panel.sizeDelta = new Vector2(1000, 230);

            PlaceInstructionLabel(phaseLabel, panel, 45, 52, 40);
            PlaceInstructionLabel(promptLabel, panel, -64, 150, 34);
            if (Protocol.configuration.includeLlmBlocks) CreateRecallFeedback(panel);
        }

        void CreateRecallFeedback(RectTransform instructions)
        {
            var background = new GameObject("Recall feedback", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            recallFeedbackPanel = background.rectTransform;
            recallFeedbackPanel.SetParent(instructions, false);
            recallFeedbackPanel.anchorMin = recallFeedbackPanel.anchorMax = new Vector2(0.5f, 0.5f);
            recallFeedbackPanel.anchoredPosition = Vector2.zero;
            recallFeedbackPanel.sizeDelta = new Vector2(840, 230);
            background.color = new Color32(14, 20, 28, 255);
            background.raycastTarget = false;

            recallCheckmark = new GameObject("Correct checkmark", typeof(RectTransform));
            recallCheckmark.transform.SetParent(recallFeedbackPanel, false);
            // Two overlapping strokes keep the symbol independent of the scene's font.
            AddRecallStroke(recallCheckmark.transform, new Vector2(-48, -20), 70, -45, RecallGreen);
            AddRecallStroke(recallCheckmark.transform, new Vector2(28, 6), 146, 45, RecallGreen);

            recallCross = new GameObject("Incorrect X", typeof(RectTransform));
            recallCross.transform.SetParent(recallFeedbackPanel, false);
            AddRecallStroke(recallCross.transform, Vector2.zero, 170, 45, RecallRed);
            AddRecallStroke(recallCross.transform, Vector2.zero, 170, -45, RecallRed);

            recallAiAnalyzing = new GameObject("AI analyzing message", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            PlaceInstructionLabel(recallAiAnalyzing, recallFeedbackPanel, -73, 68, 34);
            recallAiAnalyzing.font = promptLabel.font;
            recallAiAnalyzing.color = Color.white;
            recallAiAnalyzing.alignment = TextAnchor.MiddleCenter;
            recallAiAnalyzing.text = "AI is Analyzing the gesture you performed.";

            recallAiMessage = new GameObject("AI recall result", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            recallAiMessage.rectTransform.SetParent(recallFeedbackPanel, false);
            recallAiMessage.rectTransform.sizeDelta = new Vector2(790, 200);
            recallAiMessage.font = promptLabel.font;
            recallAiMessage.fontSize = 64;
            recallAiMessage.fontStyle = FontStyle.Bold;
            recallAiMessage.alignment = TextAnchor.MiddleCenter;
            recallAiMessage.resizeTextForBestFit = true;
            recallAiMessage.resizeTextMinSize = 42;
            recallAiMessage.resizeTextMaxSize = 64;
            recallAiMessage.raycastTarget = false;
            recallFeedbackPanel.gameObject.SetActive(false);
        }

        static void AddRecallStroke(Transform symbol, Vector2 position, float length, float rotation, Color color)
        {
            var image = new GameObject("Stroke", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.rectTransform.SetParent(symbol, false);
            image.rectTransform.anchoredPosition = position;
            image.rectTransform.sizeDelta = new Vector2(length, 24);
            image.rectTransform.localRotation = Quaternion.Euler(0, 0, rotation);
            image.color = color;
            image.raycastTarget = false;
        }

        static void PlaceInstructionLabel(Text label, RectTransform panel, float y, float height, int fontSize)
        {
            var rect = label.rectTransform;
            rect.SetParent(panel, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.localRotation = Quaternion.identity;
            rect.localScale = Vector3.one;
            rect.anchoredPosition3D = new Vector3(0, y, 0);
            rect.sizeDelta = new Vector2(panel.sizeDelta.x, height);
            label.alignment = TextAnchor.UpperCenter;
            label.resizeTextForBestFit = false;
            label.fontSize = fontSize;
            label.raycastTarget = false;
        }

        void Place(Transform target, string expectedName, Vector3 position, float scale)
        {
            if (target == null || target.name != expectedName || target.GetComponentInChildren<MeshFilter>() == null)
                throw new InvalidOperationException("Missing 3D study stimulus: " + expectedName);
            target.SetParent(worldStimuli, false);
            target.localPosition = position;
            target.localRotation = Quaternion.identity;
            target.localScale = Vector3.one * scale;
        }

        string AssignedTutorialPath()
        {
            var item = materials?.Find(Protocol.Source, Protocol.ReferentId);
            return string.IsNullOrWhiteSpace(item?.video) ? null : materials.VideoPath(item);
        }

        public void PlayTutorial()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Paused || !HeadsetReady || !Protocol.IsTutorialTraining)
                    throw new InvalidOperationException("Play the video during active ED/XD training with the study visible in the headset.");
                if (TutorialPlaying) throw new InvalidOperationException("Wait for the current playback to finish before replaying.");
                var path = AssignedTutorialPath();
                if (!File.Exists(path))
                    throw new InvalidOperationException("No tutorial video is available for this gesture. Pilot sessions can explicitly mark a placeholder.");
                Log.Append(TutorialPlayed ? "tutorial_replay_requested" : "tutorial_requested",
                    Protocol, Now, Path.GetRelativePath(materials.root, path));
                Log.Timing("tutorial_presentation_requested", "system", Protocol, TutorialPlayed ? "replay" : "first_viewing");
                video.url = new Uri(path).AbsoluteUri;
                preparingVideo = true;
                video.Prepare();
                RefreshLabels();
            });
        }

        public void ConfirmPilotTutorial()
        {
            Act(() => {
                RequireSession();
                if (!Protocol.configuration.pilot) throw new InvalidOperationException("Placeholder tutorials are forbidden in measured sessions.");
                if (TutorialPlaying) throw new InvalidOperationException("Wait for the tutorial to finish.");
                Protocol.ConfirmTutorial();
                Log.Append("pilot_tutorial_placeholder", Protocol, Now, "NOT original ED/XD gesture training");
                RefreshLabels();
            });
        }

        public void RecordEvaluation(GestureEvaluation evaluation)
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || Protocol.Phase != StudyPhase.Recall || Evaluation != null || PredictedApplied)
                    throw new InvalidOperationException("This trial is not ready for gesture evaluation or is already evaluated.");
                Evaluation = evaluation;
                Log.Timing("human_evaluation_" + (evaluation == GestureEvaluation.NoGesture ? "no_gesture" : evaluation.ToString().ToLowerInvariant()), "system", Protocol,
                    human: evaluation);
                Log.Timing("feedback_presentation_requested", "system", Protocol, evaluation.ToString(), human: evaluation);
                Log.Append("gesture_evaluated", Protocol, Now, evaluation.ToString());
                Log.AppendWoZ("gesture_evaluated", Protocol, Now, evaluation, 0);
                if (Protocol.configuration.includeLlmBlocks) {
                    if (evaluation == GestureEvaluation.Correct) AnimateObjectResponse(Protocol.ReferentId);
                    else if (evaluation == GestureEvaluation.Incorrect && !NeedsLlmRecallFeedback) CompleteWithoutObjectAnimation();
                    RefreshLabels();
                }
            });
        }

        public void ShowLlmRecallFeedback(bool correct)
        {
            Act(() => {
                RequireSession();
                if (!CanShowLlmRecallFeedback)
                    throw new InvalidOperationException("Show the AI result after an incorrect recall in an LLM block.");
                Log.Append("llm_recall_feedback", Protocol, Now, correct ? "Correct" : "Incorrect");
                LlmRecallCorrect = correct;
                Log.Timing("feedback_presentation_requested", "system", Protocol, ai: correct);
                if (correct) AnimateObjectResponse(Protocol.ReferentId);
                else CompleteWithoutObjectAnimation();
                RefreshLabels();
            });
        }

        public void RecordGesturePerformed()
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || Protocol.Phase != StudyPhase.Reinforcement || GesturePerformed)
                    throw new InvalidOperationException("Record the performed gesture once during reinforcement.");
                GesturePerformed = true;
                Log.Append("gesture_performed", Protocol, Now);
                Log.AppendWoZ("gesture_performed", Protocol, Now, null, 0, AttemptStatus);
            });
        }

        public void MarkGestureCreated()
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || Protocol.Phase != StudyPhase.Training || Protocol.Source != GestureSource.UD ||
                    GestureCreated || NoGestureCreated) throw new InvalidOperationException("UD gesture creation is not available.");
                GestureCreated = true;
                Log.Append("gesture_created", Protocol, Now);
                Log.AppendWoZ("gesture_created", Protocol, Now, null, 0, AttemptStatus);
            });
        }

        public void RedefineGesture()
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || Protocol.Phase != StudyPhase.Training || Protocol.Source != GestureSource.UD || !GestureCreated)
                    throw new InvalidOperationException("Create a UD gesture before redefining it.");
                GestureCreated = false;
                if (AutomaticGestureRecording && Protocol.configuration.recordGestures) Recording.RecordAnotherAttempt();
                ResetGestureMotion();
                Log.Append("gesture_redefined", Protocol, Now);
                Log.AppendWoZ("gesture_redefined", Protocol, Now, null, 0, "redefinition_pending");
            });
        }

        public void MarkNoGestureCreated()
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || Protocol.Phase != StudyPhase.Training || Protocol.Source != GestureSource.UD ||
                    GestureCreated || NoGestureCreated) throw new InvalidOperationException("UD no-gesture outcome is not available.");
                NoGestureCreated = true;
                Log.Append("no_gesture_created", Protocol, Now);
                Log.AppendWoZ("no_gesture_created", Protocol, Now, null, 0, AttemptStatus);
            });
        }

        public void DemonstrateObjectAnimation()
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || Protocol.Phase != StudyPhase.Training || Protocol.Source != GestureSource.UD ||
                    NoGestureCreated) throw new InvalidOperationException("Demonstration is available during UD gesture creation.");
                ExecuteIntent(Protocol.ReferentId);
                Log.Append("object_demonstration", Protocol, Now, Protocol.ReferentId.ToString());
                Log.AppendWoZ("object_demonstration", Protocol, Now, null, Protocol.ReferentId, "demonstration");
            });
        }

        public void ExecuteManualAction(int intentId)
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || !CanExecuteObjectAction || PredictedApplied || ManualLlm.BlocksAdvance)
                    throw new InvalidOperationException("Record the phase-appropriate gesture before choosing one object response.");
                if (intentId < 1 || intentId > StudyReferents.Prompts.Length) throw new ArgumentOutOfRangeException(nameof(intentId));
                AnimateObjectResponse(intentId);
            });
        }

        void AnimateObjectResponse(int intentId)
        {
            ExecuteIntent(intentId);
            ExecutedIntentId = intentId;
            ResponseRecorded = true;
            Log.Append("response_performed", Protocol, Now);
            Log.Append("animation_command", Protocol, Now, intentId.ToString());
            Log.AppendWoZ("action_executed", Protocol, Now, Evaluation, intentId, AttemptStatus);
        }

        public void ExecuteManualPredictedAction(int id)
        {
            Act(() => {
                RequireSession();
                if (Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" || Evaluation == null ||
                    ResponseRecorded || AnimationPending || Recording.BlocksTrial || id < 1 || id > 22)
                    throw new InvalidOperationException("Cannot apply this manual prediction.");
                ExecuteIntent(id); ExecutedIntentId = id; ResponseRecorded = true;
                Log.Append("manual_prediction_action", Protocol, Now, id.ToString());
                Log.AppendWoZ("manual_prediction_action", Protocol, Now, Evaluation, id);
            });
        }

        public void RecordManualLlmNoResponse()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" || Evaluation == null ||
                    ResponseRecorded || Recording.BlocksTrial) throw new InvalidOperationException("Cannot record no object response.");
                ResponseRecorded = true;
                Log.Append("manual_llm_no_object_response", Protocol, Now);
                Log.AppendWoZ("manual_llm_no_object_response", Protocol, Now, Evaluation, 0);
            });
        }

        public void NoObjectResponse()
        {
            Act(() => {
                RequireSession();
                if (!CanManualRespond || !CanChooseObjectResponse || PredictedApplied || ManualLlm.BlocksAdvance)
                    throw new InvalidOperationException("Record the phase-appropriate gesture before recording no object response.");
                CompleteWithoutObjectAnimation();
            });
        }

        void CompleteWithoutObjectAnimation()
        {
            ResponseRecorded = true;
            Log.Append(Evaluation == GestureEvaluation.NoGesture || NoGestureCreated ? "response_not_attempted" : "response_without_animation", Protocol, Now);
            Log.AppendWoZ("no_object_response", Protocol, Now, Evaluation, 0, AttemptStatus);
        }

        public void ResetObjects()
        {
            Act(() => {
                RequireSession();
                if (!CanResetObjects)
                    throw new InvalidOperationException("Wait for the object animation to finish before resetting.");
                ResetStimulus();
                Log.AppendWoZ("objects_reset", Protocol, Now, Evaluation, ExecutedIntentId);
            });
        }

        // Kept for existing scripted pilot checks; the operator uses explicit evaluation and response controls.
        public void RecordResponse(bool performed)
        {
            if (Protocol.Phase == StudyPhase.Recall) RecordEvaluation(performed ? GestureEvaluation.Correct : GestureEvaluation.NoGesture);
            else if (Protocol.Phase == StudyPhase.Training && Protocol.Source == GestureSource.UD) {
                if (performed) MarkGestureCreated(); else MarkNoGestureCreated();
            } else if (performed) RecordGesturePerformed();
            if (ResponseRecorded || !CanChooseObjectResponse) return;
            if (performed) ExecuteManualAction(Protocol.ReferentId);
            else NoObjectResponse();
        }


        public void ExecuteIntent(int intentId)
        {
            if (Recording.BlocksTrial) throw new InvalidOperationException("Stop and save the OBS recording before animating objects.");
            if (intentId < 1 || intentId > 22) throw new ArgumentOutOfRangeException(nameof(intentId));
            if (intentId == SoloShrinkId || Protocol?.ReferentId == SoloShrinkId)
                RestoreCubeIdle(intentId);
            if (intentId == 15 || intentId == 20) {
                cube.transform.localScale = Vector3.zero;
                cube.GetComponent<Renderer>().enabled = true;
            }
            if (intentId == 20) {
                sphere.transform.localScale = Vector3.zero;
                sphere.GetComponent<Renderer>().enabled = true;
            }
            cube.ResetTrigger("BackToIdle");
            int cubeAnimationId = StudyReferents.CubeAnimationReferent(Protocol.Source, intentId);
            cube.SetTrigger(StudyReferents.CubeTriggers[cubeAnimationId - 1]);
            if (intentId >= 18) {
                sphere.ResetTrigger("BackSphereIdle");
                sphere.SetTrigger(StudyReferents.SphereTriggers[intentId - 18]);
            }
            cubeActionClip = StudyReferents.CubeClipNames[cubeAnimationId - 1];
            sphereActionClip = intentId >= 18 ? StudyReferents.SphereClipNames[intentId - 18] : null;
            animationMinimumSeconds = Math.Max(ClipLength(cube, cubeActionClip), ClipLength(sphere, sphereActionClip));
            cubeActionSeen = sphereActionSeen = false;
            animationStartedLogged = false;
            animationCompletedLogged = false;
            animationStartedAt = Now;
            AnimationPending = true;
            Log.Timing("object_animation_requested", "system", Protocol, actionId: intentId);
        }
        public void CheckBackend() { StartCoroutine(CheckBackendRoutine()); }
        IEnumerator CheckBackendRoutine()
        {
            BackendStatus = "Checking";
            using (var request = UnityWebRequest.Get(BackendUrl.TrimEnd('/') + "/health")) {
                request.timeout = 5;
                yield return request.SendWebRequest();
                BackendStatus = request.result == UnityWebRequest.Result.Success ? request.downloadHandler.text : "Unavailable: " + request.error;
            }
        }
        public void FinishUnaided(GestureEvaluation evaluation)
        {
            if (Recording.BlocksTrial)
                throw new InvalidOperationException("Stop and save the OBS recording before evaluating the gesture.");
            string observation = evaluation switch {
                GestureEvaluation.Correct => "successful",
                GestureEvaluation.Incorrect => "unsuccessful",
                GestureEvaluation.Ambiguous => "incomplete",
                GestureEvaluation.NoGesture => "no_attempt",
                _ => throw new ArgumentOutOfRangeException(nameof(evaluation))
            };
            RecordUnaided(observation);
            if (Error != null) return;
            RecordEvaluation(evaluation);
            if (Error != null || !CanAnalyzeAttempt) return;
            FreezeAttempt();
            if (Error == null) AskAi();
        }

        public void RecordUnaided(string observation)
        {
            Act(() => {
                if (Protocol == null || Protocol.Paused || !HeadTracked || Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" || ResponseRecorded)
                    throw new InvalidOperationException("Unaided observation belongs to assisted recall before the response.");
                if (UnaidedObservation != null) throw new InvalidOperationException("Unaided observation already recorded.");
                if (observation != "successful" && observation != "incomplete" && observation != "unsuccessful" && observation != "no_attempt")
                    throw new ArgumentException("Invalid unaided observation.");
                UnaidedObservation = observation;
                Log.Append("unaided_observation", Protocol, Now, observation);
                WriteAiAudit("unaided_observation", null);
            });
        }
        public void FreezeAttempt()
        {
            Act(() => {
                if (Protocol == null || Protocol.Paused || !CanAnalyzeAttempt || Protocol.Phase != StudyPhase.Recall ||
                    Protocol.configuration.condition != "assisted" || ResponseRecorded || PredictedApplied)
                    throw new InvalidOperationException("Capture is available during assisted recall only.");
                var attempt = Capture.Freeze(Log.directory);
                WriteAiAudit("attempt_frozen", null);
                Log.Append("attempt_frozen", Protocol, Now, attempt.attemptId);
            });
        }
        public void DiscardAttempt() { CancelAi(); Capture.Discard(); AiResult = null; AiState = "idle"; }
        public void AskAi()
        {
            Act(() => {
                if (!CanAskAi) throw new InvalidOperationException("Record unaided observation and freeze an attempt during assisted recall first.");
                if (AiResult != null) throw new InvalidOperationException("Dismiss the previous result before another request.");
                double preparationStart = Now;
                var request = GestureInference.Prepare(Capture.Frozen, Protocol.configuration.submittedFrameCap);
                int preparationMs = (int)Math.Round((Now - preparationStart) * 1000);
                double submittedAt = Now;
                var frames = Capture.Frozen.frames;
                int count = request.frames.Length;
                audit = CreateAudit("submitted");
                audit.requestId = request.request_id;
                audit.triggerReason = UnaidedObservation;
                audit.preparationMs = preparationMs;
                audit.captureDurationMs = (int)Math.Round(Capture.Frozen.frames.Last().monotonicMs - Capture.Frozen.frames.First().monotonicMs);
                audit.submittedFiles = new string[count]; audit.submittedHashes = new string[count]; audit.submittedTimestampsMs = new int[count];
                for (int i = 0; i < count; i++) {
                    int index = (int)Math.Round((double)i * (frames.Length - 1) / (count - 1));
                    audit.submittedFiles[i] = frames[index].file;
                    audit.submittedHashes[i] = frames[index].sha256;
                    audit.submittedTimestampsMs[i] = request.frames[i].t_ms;
                }
                AppendAudit(audit);
                AiState = "analyzing"; AiError = null;
                int epoch = trialEpoch;
                string session = Log.sessionId;
                pending = StartCoroutine(GestureInference.Send(BackendUrl, request, (result, error) => {
                    pending = null;
                    if (epoch != trialEpoch || Log == null || Log.sessionId != session || Protocol.Phase != StudyPhase.Recall) return;
                    Act(() => {
                        AiResult = result; AiError = error;
                        AiState = error == null ? (result.result.status == "predicted" ? "completed" : "abstained") : "failed";
                        audit.response = result; audit.error = error; audit.eventType = AiState;
                        audit.totalMs = (int)Math.Round((Now - submittedAt) * 1000) + preparationMs;
                        AppendAudit(audit);
                    });
                }));
            });
        }
        public void CancelAi()
        {
            if (pending != null) { StopCoroutine(pending); pending = null; AiState = "canceled"; WriteAiAudit("canceled", null); }
            trialEpoch++;
        }
        public void DismissAi()
        {
            Act(() => {
                if (AiResult == null || PredictedApplied) return;
                var entry = CreateAudit(AiResult.result.status == "predicted" ? "prediction_rejected" : "dismissed");
                entry.requestId = AiResult.request_id;
                AppendAudit(entry);
                AiResult = null;
                AiState = "dismissed";
            });
        }
        public void ApplyPredictedResponse()
        {
            Act(() => {
                if (Protocol == null || Protocol.Paused || !HeadTracked || Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" ||
                    ResponseRecorded || PredictedApplied || AiResult == null || AiResult.result.status != "predicted" || !GestureInference.Valid(AiResult))
                    throw new InvalidOperationException("No valid prediction can be applied to this trial.");
                int id = AiResult.result.intent_id;
                var confirmation = CreateAudit("prediction_confirmed");
                confirmation.requestId = AiResult.request_id;
                AppendAudit(confirmation);
                ExecuteIntent(id);
                ExecutedIntentId = id;
                Log.AppendWoZ("ai_action_executed", Protocol, Now, Evaluation, id);
                PredictedApplied = true;
                var entry = CreateAudit("prediction_applied"); entry.appliedIntentId = id; entry.requestId = AiResult.request_id; AppendAudit(entry);
                Log.Append("ai_prediction_animation_command", Protocol, Now, id.ToString());
            });
        }
        public void RecordAssistedOutcome(bool attempted)
        {
            Act(() => {
                if (Protocol == null || Protocol.Paused || !HeadTracked || Protocol.Phase != StudyPhase.Recall ||
                    Protocol.configuration.condition != "assisted" || ResponseRecorded || Evaluation == null ||
                    string.IsNullOrEmpty(UnaidedObservation) || Recording.BlocksTrial)
                    throw new InvalidOperationException("Record the unaided evaluation and stop the recording first.");
                if (AiState == "analyzing") throw new InvalidOperationException("Cancel or wait for analysis first.");
                if (Evaluation != null && attempted == (Evaluation == GestureEvaluation.NoGesture))
                    throw new InvalidOperationException("Assisted outcome conflicts with the recorded gesture evaluation.");
                ResponseRecorded = true;
                Log.Append(attempted ? "assisted_trial_attempted" : "assisted_trial_no_attempt", Protocol, Now);
                Log.AppendWoZ("assisted_outcome", Protocol, Now, Evaluation, ExecutedIntentId, attempted ? "attempted" : "not_attempted");
                WriteAiAudit("trial_outcome_recorded", null);
            });
        }
        AiAudit CreateAudit(string type) => new AiAudit { eventType = type, utc = DateTime.UtcNow.ToString("O"),
            sessionId = Log.sessionId, participantId = Protocol.configuration.participantId, pairId = Protocol.configuration.pairId,
            runId = Protocol.configuration.runId, condition = Protocol.configuration.condition, source = Protocol.Source.ToString(),
            phase = Protocol.Phase.ToString(), block = Protocol.BlockIndex + 1, trial = Protocol.TrialIndex + 1,
            targetId = Protocol.ReferentId, attemptId = Capture.Frozen?.attemptId,
            clipDirectory = Capture.Frozen == null ? null : Path.Combine(Log.directory, "attempts", Capture.Frozen.attemptId),
            unaidedObservation = UnaidedObservation };
        void WriteAiAudit(string type, string error) { if (Log == null) return; var item = CreateAudit(type); item.error = error; AppendAudit(item); }
        void AppendAudit(AiAudit item) { File.AppendAllText(Path.Combine(Log.directory, "ai-events-v1.jsonl"), JsonUtility.ToJson(item) + "\n"); }

        public void Next()
        {
            Act(() => {
                RequireSession();
                if (Recording.BlocksTrial) throw new InvalidOperationException("Stop and save OBS recording before advancing.");
                Log.Append("advance_requested", Protocol, Now);
                if (Protocol.IsTutorialTraining) {
                    if (!CanAdvanceTrial) throw new InvalidOperationException("Finish video playback and return to the study in the headset before reinforcement.");
                    Protocol.AdvanceBoundary(Now);
                }
                else if (Protocol.HasTrial) {
                    if (NeedsLlmRecallFeedback) throw new InvalidOperationException("Show the AI result before advancing.");
                    if (!CanAdvanceTrial || ManualLlm.BlocksAdvance) throw new InvalidOperationException("Complete or explicitly skip manual LLM assistance and wait for the object response before advancing.");
                    ManualLlm.TrialCompleted();
                    ManualLlm.Hide();
                    Log.AppendWoZ("trial_completed", Protocol, Now, Evaluation, ExecutedIntentId, AttemptStatus);
                    Log.Timing("trial_completed", "system", Protocol, human: Evaluation,
                        ai: LlmRecallCorrect, actionId: ExecutedIntentId == 0 ? (int?)null : ExecutedIntentId);
                    if (Protocol.Phase == StudyPhase.Recall && Protocol.TrialIndex == 21)
                        Log.Timing("block_completed", "system", Protocol);
                    Protocol.CompleteResponse(Now);
                }
                else {
                    if ((Protocol.Phase == StudyPhase.RecallInstructions || Protocol.Phase == StudyPhase.BetweenBlocks) && !HeadsetReady)
                        throw new InvalidOperationException("Return to the study in the tracked headset before beginning another trial block.");
                    Protocol.AdvanceBoundary(Now);
                }
                EnterState();
                if (Protocol.Phase == StudyPhase.Reinforcement && Recording.CanStart) {
                    Log.Timing("recording_automatically_triggered", "system", Protocol);
                    Recording.StartRecording();
                }
            });
        }

        public void SkipToRecall()
        {
            Act(() => {
                RequireSession();
                if (!CanSkipToRecall)
                    throw new InvalidOperationException("To skip to test, resume training or reinforcement with tracking active and finish any OBS recording.");
                Log.Append("skip_to_recall", Protocol, Now);
                Protocol.SkipToRecall();
                EnterState();
            });
        }

        public void TogglePause()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Paused && !HeadsetReady)
                    throw new InvalidOperationException("Return to the study in the tracked headset before resuming.");
                SetPaused(!Protocol.Paused, Protocol.Paused ? "resumed" : "paused");
            });
        }

        void SetPaused(bool paused, string eventType)
        {
            Protocol.SetPaused(paused);
            if (paused) {
                CancelAi();
                if (video.isPlaying) video.Pause();
            }
            else if (tutorialSurface.gameObject.activeSelf) video.Play();
            Log.Append(eventType, Protocol, Now);
            Log.Timing(eventType == "resumed" ? "tracking_recovered_or_resumed" :
                eventType.Contains("tracking") || eventType.Contains("focus") ? "tracking_interrupted" : "session_paused", "system", Protocol, eventType);
            RefreshLabels();
        }

        public void AddNote(string note) { Act(() => { RequireSession(); Log.Append("researcher_note", Protocol, Now, note); }); }

        public void Abort()
        {
            if (aborting) return;
            aborting = true;
            if (Recording.BlocksTrial) { StartCoroutine(Recording.StopForAbort(CompleteAbort)); return; }
            CompleteAbort();
        }

        void CompleteAbort()
        {
            Act(() => {
                RequireSession();
                CancelAi();
                Protocol.Abort();
                StopTutorial();
                Log.Append("session_aborted", Protocol, Now);
                Log.Timing("session_aborted", "system", Protocol);
                RefreshLabels();
            });
        }

        void EnterState()
        {
            automaticRecordingStarted = false;
            ResetGestureMotion();
            ManualLlm.ResetTrial();
            CancelAi();
            ResponseRecorded = false;
            Evaluation = null;
            LlmRecallCorrect = null;
            GestureCreated = NoGestureCreated = GesturePerformed = false;
            ExecutedIntentId = 0;
            AnimationPending = false;
            UnaidedObservation = null;
            AiResult = null; AiState = "idle"; AiError = null; PredictedApplied = false;
            Capture.Reset();
            TutorialPlayed = false;
            drawingAlarmPlayed = false;
            StopTutorial();
            ResetStimulus();
            Log.Append(Protocol.Phase == StudyPhase.Completed ? "session_completed" : "state_entered", Protocol, Now);
            Log.Timing(Protocol.Phase == StudyPhase.Completed ? "session_completed" : "phase_entered", "system", Protocol);
            if (Protocol.Phase == StudyPhase.Training && Protocol.TrialIndex == 0)
                Log.Timing("block_started", "system", Protocol);
            if (Protocol.HasTrial) Log.Timing("cue_presentation_requested", "system", Protocol);
            if (Protocol.Phase == StudyPhase.Drawing) Log.Timing("drawing_interval_started", "system", Protocol);
            if (Protocol.Phase == StudyPhase.RecallInstructions) Log.Timing("recall_instructions_displayed", "system", Protocol);
            RefreshLabels();
            if (Protocol.IsTutorialTraining && (!Protocol.configuration.pilot || File.Exists(AssignedTutorialPath())))
                PlayTutorial();
        }

        void ResetStimulus()
        {
            AnimationPending = false;
            cubeActionClip = sphereActionClip = null;
            // Clear every old action before restoring the original stimulus state.
            foreach (var trigger in StudyReferents.CubeTriggers) cube.ResetTrigger(trigger);
            foreach (var trigger in StudyReferents.SphereTriggers) sphere.ResetTrigger(trigger);
            cube.ResetTrigger("BackToIdle");
            sphere.ResetTrigger("BackSphereIdle");
            RestoreCubeIdle(Protocol.ReferentId);
            RestoreIdle(sphere, "sphereIdlet", initialSpherePosition, initialSphereRotation, initialSphereScale);
            cube.GetComponent<Renderer>().enabled = !(Protocol.HasTrial && (Protocol.ReferentId == 15 || Protocol.ReferentId == 20));
            sphere.GetComponent<Renderer>().enabled = !(Protocol.HasTrial && Protocol.ReferentId == 20);
        }

        void RestoreCubeIdle(int referentId)
        {
            bool soloShrink = referentId == SoloShrinkId;
            RestoreIdle(cube, soloShrink ? "cubeIdleSoloShrink" : "cubeIdle", initialCubePosition, initialCubeRotation,
                initialCubeScale * (soloShrink ? SoloShrinkStartFactor : 1f));
        }

        static void RestoreIdle(Animator animator, string state, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            animator.Play(state, 0, 0);
            animator.Update(0);
            animator.transform.SetLocalPositionAndRotation(position, rotation);
            animator.transform.localScale = scale;
        }

        void RefreshLabels()
        {
            RefreshRecallFeedback();
            string prefix = Protocol.configuration.pilot ? "PILOT — " : "";
            if (Protocol.Paused) { phaseLabel.text = prefix + "Paused"; promptLabel.text = "Please wait for the researcher."; return; }
            switch (Protocol.Phase) {
                case StudyPhase.Training:
                    phaseLabel.text = prefix + (Protocol.Source == GestureSource.UD ? "Create your gesture" :
                        Protocol.TutorialShown && !TutorialPlaying ? "Wait for the researcher" : "Watch the gesture video"); break;
                case StudyPhase.Reinforcement:
                    phaseLabel.text = prefix + (Protocol.Source == GestureSource.UD ? "Repeat the same gesture" : "Perform the gesture from the video"); break;
                case StudyPhase.Recall: phaseLabel.text = prefix + "Recall the gesture you learned"; break;
                case StudyPhase.Drawing:
                    phaseLabel.text = prefix + "Drawing break";
                    promptLabel.text = "Remove the headset and draw your favourite animal for five minutes. The researcher will tell you when to return."; return;
                case StudyPhase.RecallInstructions:
                    phaseLabel.text = prefix + "Recall instructions";
                    promptLabel.text = "For each command, perform the same gesture you learned earlier. Read these instructions aloud and ask any questions before continuing."; return;
                case StudyPhase.BetweenBlocks:
                    phaseLabel.text = prefix + "Block finished"; promptLabel.text = "Please wait for the next gesture set."; return;
                case StudyPhase.Completed:
                    phaseLabel.text = prefix + "Session complete"; promptLabel.text = "Thank you for participating."; return;
                default: phaseLabel.text = prefix + "Session stopped"; promptLabel.text = "Please wait for the researcher."; return;
            }
            promptLabel.text = StudyReferents.DisplayPrompt(Protocol.ReferentId);
        }

        void RefreshRecallFeedback()
        {
            if (recallFeedbackPanel == null) return;
            bool visible = !fatalLoggingError && !Protocol.Paused && Protocol.Phase == StudyPhase.Recall && Evaluation.HasValue;
            recallFeedbackPanel.gameObject.SetActive(visible);
            phaseLabel.enabled = promptLabel.enabled = !visible;
            if (!visible) return;

            bool showAi = LlmRecallCorrect.HasValue;
            bool showAnalyzing = NeedsLlmRecallFeedback;
            recallCheckmark.SetActive(!showAi && Evaluation == GestureEvaluation.Correct);
            recallCross.SetActive(!showAi && Evaluation != GestureEvaluation.Correct);
            var crossRect = (RectTransform)recallCross.transform;
            crossRect.anchoredPosition = showAnalyzing ? new Vector2(0, 38) : Vector2.zero;
            recallAiAnalyzing.gameObject.SetActive(showAnalyzing);
            recallAiMessage.gameObject.SetActive(showAi);
            if (showAi) {
                bool correct = LlmRecallCorrect.Value;
                recallAiMessage.color = correct ? RecallGreen : RecallRed;
                recallAiMessage.text = correct ? "AI detected the correct gesture! Good work!" : "AI did not detect the correct gesture!";
            }
        }

        void OnVideoPrepared(VideoPlayer player)
        {
            if (!preparingVideo || Protocol?.IsTutorialTraining != true || fatalLoggingError) return;
            preparingVideo = false;
            tutorialSurface.gameObject.SetActive(true);
            if (!Protocol.Paused && HeadsetReady) {
                player.Play();
                Log.Timing("tutorial_playback_started", "system", Protocol);
            }
        }
        void OnVideoEnded(VideoPlayer player)
        {
            if (Protocol?.IsTutorialTraining != true || !tutorialSurface.gameObject.activeSelf) return;
            StopTutorial();
            if (Protocol.Paused || !HeadsetReady) return;
            Act(() => {
                if (!Protocol.TutorialShown) Protocol.ConfirmTutorial();
                Log.Append(TutorialPlayed ? "tutorial_replay_completed" : "tutorial_completed", Protocol, Now);
                Log.Timing("tutorial_playback_completed", "system", Protocol);
                TutorialPlayed = true;
                RefreshLabels();
            });
        }
        void OnVideoError(VideoPlayer player, string message)
        {
            if (!TutorialPlaying) return;
            StopTutorial();
            Act(() => {
                Log.Append("tutorial_error", Protocol, Now, message);
                Log.Timing("tutorial_playback_failed", "system", Protocol, message);
                Error = "Tutorial playback failed: " + message;
                RefreshLabels();
            });
        }

        void StopTutorial()
        {
            preparingVideo = false;
            tutorialSurface.gameObject.SetActive(false);
            video.Stop();
        }

        void RequireSession() { if (Protocol == null) throw new InvalidOperationException("Start a session first."); }
        void Act(Action action)
        {
            if (fatalLoggingError) return;
            try { Error = null; action(); }
            catch (Exception error) {
                Error = error.Message;
                if (error is IOException || error is UnauthorizedAccessException) {
                    fatalLoggingError = true;
                    Error = "DATA LOGGING STOPPED: " + Error + ". End this run and recover storage before starting another session.";
                    video?.Pause();
                    RefreshRecallFeedback();
                    phaseLabel.text = "Session stopped";
                    promptLabel.text = "Please wait for the researcher.";
                }
                Debug.LogError("Memorability study: " + error, this);
            }
        }

        void OnDestroy()
        {
            if (enabledStudyMsaa && QualitySettings.antiAliasing == 2) QualitySettings.antiAliasing = 0;
            CancelAi();
            if (!ending && Log != null && Protocol.Phase != StudyPhase.Completed && Protocol.Phase != StudyPhase.Aborted) {
                ending = true;
                try { Log.Append("session_interrupted", Protocol, Now, "Play stopped or scene unloaded; do not treat as complete"); }
                catch (Exception error) { Debug.LogError("Could not record session interruption: " + error.Message); }
                try { Log.Timing("session_interrupted", "system", Protocol); }
                catch (Exception error) { Debug.LogError("Could not record timing interruption: " + error.Message); }
            }
            if (videoTexture != null) { videoTexture.Release(); Destroy(videoTexture); }
        }
    }
}
