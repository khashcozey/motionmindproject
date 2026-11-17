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
        public GestureCapture Capture { get; private set; } = new GestureCapture();
        public string BackendUrl = "http://127.0.0.1:8765";
        public string BackendStatus { get; private set; } = "Not checked";
        public string UnaidedObservation { get; private set; }
        public string AiState { get; private set; } = "idle";
        public string AiError { get; private set; }
        public InferenceEnvelope AiResult { get; private set; }
        public bool PredictedApplied { get; private set; }
        public bool CanAskAi => Protocol != null && GestureInference.Eligible(Protocol.configuration, Protocol.Phase,
            Protocol.Paused, ResponseRecorded, !string.IsNullOrEmpty(UnaidedObservation),
            Capture.Frozen != null, AiState == "analyzing", PredictedApplied);
        int trialEpoch;
        Coroutine pending;
        AiAudit audit;
        public bool TutorialPlaying => video != null && (video.isPlaying || preparingVideo);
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

        GestureMaterials materials;
        VideoPlayer video;
        RenderTexture videoTexture;
        bool preparingVideo, fatalLoggingError, ending, drawingAlarmPlayed;

        void Awake()
        {
            StudyControlInput.Reset();
            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.isLooping = false;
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
            if (Protocol.configuration.condition == "assisted" && Protocol.Phase == StudyPhase.Recall && !Protocol.Paused && !ResponseRecorded) Capture.Update();
            if (Protocol.HasTrial && !Protocol.Paused && !HeadTracked) {
                Act(() => {
                    CancelAi();
                    Protocol.SetPaused(true);
                    video.Pause();
                    Log.Append("tracking_lost_session_paused", Protocol, Now);
                    RefreshLabels();
                });
            }
            if (Protocol.Phase == StudyPhase.Drawing && !drawingAlarmPlayed && Protocol.DrawingRemaining(Now) <= 0) {
                drawingAlarmPlayed = true;
                Act(() => {
                    Log.Append("drawing_interval_elapsed", Protocol, Now);
#if UNITY_EDITOR
                    if (!Application.isBatchMode) UnityEditor.EditorApplication.Beep();
#endif
                });
            }
            if (StudyControlInput.Pressed(KeyCode.RightArrow)) RecordResponse(true);
            if (StudyControlInput.Pressed(KeyCode.UpArrow)) Next();
        }

        public void Begin(StudyConfiguration configuration)
        {
            Act(() => {
                if (Protocol != null) throw new InvalidOperationException("A session already exists in this Play run. Stop and restart Play for a new participant.");
                if (!HeadTracked) throw new InvalidOperationException("The participant must wear the headset with Quest Link tracking active before the session begins.");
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
                var log = new MemorabilitySessionLog(protocol, materials, Now, SessionOutputRoot);
                Protocol = protocol;
                Log = log;
                Capture.BufferSeconds = configuration.captureSeconds;
                Capture.FrameRate = configuration.captureFps;
                Capture.Width = configuration.captureWidth;
                Capture.Height = configuration.captureHeight;
                if (configuration.condition == "assisted") Capture.UseQuest(this);
                EnterState();
            });
        }

        public void PlayTutorial()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Paused || Protocol.Phase != StudyPhase.Training || Protocol.Source == GestureSource.UD)
                    throw new InvalidOperationException("Tutorials are available during ED/XD training only.");
                if (TutorialPlaying || Protocol.TutorialShown) throw new InvalidOperationException("This tutorial has already started or finished.");
                var item = materials?.Find(Protocol.Source, Protocol.ReferentId);
                if (item == null || string.IsNullOrWhiteSpace(item.video) || !File.Exists(materials.VideoPath(item)))
                    throw new InvalidOperationException("No tutorial video is available for this gesture. Pilot sessions can explicitly mark a placeholder.");
                Log.Append("tutorial_requested", Protocol, Now, item.video);
                video.url = new Uri(materials.VideoPath(item)).AbsoluteUri;
                preparingVideo = true;
                video.Prepare();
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

        public void RecordResponse(bool performed)
        {
            Act(() => {
                RequireSession();
                if (!HeadTracked) throw new InvalidOperationException("Wear the headset and wait for head tracking before recording a response.");
                if (Protocol.configuration.condition == "assisted" && Protocol.Phase == StudyPhase.Recall)
                    throw new InvalidOperationException("Use the assisted recall outcome controls; do not trigger the requested response.");
                if (!Protocol.CanRecordResponse || ResponseRecorded) throw new InvalidOperationException("This trial is not ready for a response, or its response was already recorded.");
                if (!performed && Protocol.Phase != StudyPhase.Recall)
                    throw new InvalidOperationException("Training and reinforcement require a performed gesture. No-attempt responses belong to recall.");
                Log.Append(performed ? "response_performed" : "response_not_attempted", Protocol, Now);
                if (performed) {
                    ExecuteIntent(Protocol.ReferentId);
                    Log.Append("animation_command", Protocol, Now);
                }
                ResponseRecorded = true;
            });
        }


        public void ExecuteIntent(int intentId)
        {
            if (intentId < 1 || intentId > 22) throw new ArgumentOutOfRangeException(nameof(intentId));
            if (intentId == 15 || intentId == 20) cube.GetComponent<Renderer>().enabled = true;
            if (intentId == 20) sphere.GetComponent<Renderer>().enabled = true;
            cube.ResetTrigger("BackToIdle");
            cube.SetTrigger(StudyReferents.CubeTriggers[intentId - 1]);
            if (intentId >= 18) {
                sphere.ResetTrigger("BackSphereIdle");
                sphere.SetTrigger(StudyReferents.SphereTriggers[intentId - 18]);
            }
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
        public void RecordUnaided(string observation)
        {
            Act(() => {
                if (Protocol == null || Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" || ResponseRecorded)
                    throw new InvalidOperationException("Unaided observation belongs to assisted recall before the response.");
                if (UnaidedObservation != null) throw new InvalidOperationException("Unaided observation already recorded.");
                if (observation != "incomplete" && observation != "unsuccessful" && observation != "no_attempt")
                    throw new ArgumentException("Invalid unaided observation.");
                UnaidedObservation = observation;
                Log.Append("unaided_observation", Protocol, Now, observation);
                WriteAiAudit("unaided_observation", null);
            });
        }
        public void FreezeAttempt()
        {
            Act(() => {
                if (Protocol == null || Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" || ResponseRecorded || PredictedApplied)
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
                    AiResult = result; AiError = error;
                    AiState = error == null ? (result.result.status == "predicted" ? "completed" : "abstained") : "failed";
                    audit.response = result; audit.error = error; audit.eventType = AiState;
                    audit.totalMs = (int)Math.Round((Now - submittedAt) * 1000) + preparationMs;
                    AppendAudit(audit);
                }));
            });
        }
        public void CancelAi()
        {
            if (pending != null) { StopCoroutine(pending); pending = null; AiState = "canceled"; WriteAiAudit("canceled", null); }
            trialEpoch++;
        }
        public void DismissAi() { if (AiState == "analyzing") CancelAi(); AiResult = null; AiState = "dismissed"; WriteAiAudit("dismissed", null); }
        public void ApplyPredictedResponse()
        {
            Act(() => {
                if (Protocol == null || Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" ||
                    ResponseRecorded || PredictedApplied || AiResult == null || AiResult.result.status != "predicted" || !GestureInference.Valid(AiResult))
                    throw new InvalidOperationException("No valid prediction can be applied to this trial.");
                int id = AiResult.result.intent_id;
                ExecuteIntent(id);
                PredictedApplied = true;
                var entry = CreateAudit("prediction_applied"); entry.appliedIntentId = id; entry.requestId = AiResult.request_id; AppendAudit(entry);
                Log.Append("ai_prediction_animation_command", Protocol, Now, id.ToString());
            });
        }
        public void RecordAssistedOutcome(bool attempted)
        {
            Act(() => {
                if (Protocol == null || Protocol.Phase != StudyPhase.Recall || Protocol.configuration.condition != "assisted" || ResponseRecorded ||
                    string.IsNullOrEmpty(UnaidedObservation)) throw new InvalidOperationException("Record unaided observation first.");
                if (AiState == "analyzing") throw new InvalidOperationException("Cancel or wait for analysis first.");
                ResponseRecorded = true;
                Log.Append(attempted ? "assisted_trial_attempted" : "assisted_trial_no_attempt", Protocol, Now);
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
                Log.Append("advance_requested", Protocol, Now);
                if (Protocol.HasTrial) {
                    if (!ResponseRecorded) throw new InvalidOperationException("Record the performed gesture or no-attempt response before advancing.");
                    Protocol.CompleteResponse(Now);
                }
                else {
                    if ((Protocol.Phase == StudyPhase.RecallInstructions || Protocol.Phase == StudyPhase.BetweenBlocks) && !HeadTracked)
                        throw new InvalidOperationException("Wait for head tracking before beginning another trial block.");
                    Protocol.AdvanceBoundary(Now);
                }
                EnterState();
            });
        }

        public void TogglePause()
        {
            Act(() => {
                RequireSession();
                if (Protocol.Paused && !HeadTracked) throw new InvalidOperationException("Restore headset tracking before resuming a trial.");
                Protocol.SetPaused(!Protocol.Paused);
                if (Protocol.Paused) video.Pause();
                else if (tutorialSurface.gameObject.activeSelf && !Protocol.TutorialShown && !preparingVideo) video.Play();
                Log.Append(Protocol.Paused ? "paused" : "resumed", Protocol, Now);
                RefreshLabels();
            });
        }

        public void AddNote(string note) { Act(() => { RequireSession(); Log.Append("researcher_note", Protocol, Now, note); }); }

        public void Abort()
        {
            Act(() => {
                RequireSession();
                CancelAi();
                Protocol.Abort();
                video.Stop();
                preparingVideo = false;
                Log.Append("session_aborted", Protocol, Now);
                RefreshLabels();
            });
        }

        void EnterState()
        {
            CancelAi();
            ResponseRecorded = false;
            UnaidedObservation = null;
            AiResult = null; AiState = "idle"; AiError = null; PredictedApplied = false;
            Capture.Reset();
            preparingVideo = false;
            drawingAlarmPlayed = false;
            video.Stop();
            tutorialSurface.gameObject.SetActive(false);
            // Clear every old action before restoring the original stimulus state.
            foreach (var trigger in StudyReferents.CubeTriggers) cube.ResetTrigger(trigger);
            foreach (var trigger in StudyReferents.SphereTriggers) sphere.ResetTrigger(trigger);
            cube.SetTrigger("BackToIdle");
            sphere.SetTrigger("BackSphereIdle");
            cube.GetComponent<Renderer>().enabled = !(Protocol.HasTrial && (Protocol.ReferentId == 15 || Protocol.ReferentId == 20));
            sphere.GetComponent<Renderer>().enabled = !(Protocol.HasTrial && Protocol.ReferentId == 20);
            Log.Append(Protocol.Phase == StudyPhase.Completed ? "session_completed" : "state_entered", Protocol, Now);
            RefreshLabels();
        }

        void RefreshLabels()
        {
            string prefix = Protocol.configuration.pilot ? "PILOT — " : "";
            if (Protocol.Paused) { phaseLabel.text = prefix + "Paused"; promptLabel.text = "Please wait for the researcher."; return; }
            switch (Protocol.Phase) {
                case StudyPhase.Training:
                    phaseLabel.text = prefix + (Protocol.Source == GestureSource.UD ? "Create your gesture" : "Learn the gesture shown in the tutorial"); break;
                case StudyPhase.Reinforcement: phaseLabel.text = prefix + "Repeat the same gesture"; break;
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
            promptLabel.text = StudyReferents.Prompts[Protocol.ReferentId - 1];
        }

        void OnVideoPrepared(VideoPlayer player)
        {
            if (!preparingVideo || Protocol == null || Protocol.Phase != StudyPhase.Training) return;
            preparingVideo = false;
            tutorialSurface.gameObject.SetActive(true);
            if (!Protocol.Paused) player.Play();
        }
        void OnVideoEnded(VideoPlayer player)
        {
            if (Protocol == null || Protocol.Phase != StudyPhase.Training || Protocol.TutorialShown) return;
            Act(() => {
                Protocol.ConfirmTutorial();
                Log.Append("tutorial_completed", Protocol, Now);
                tutorialSurface.gameObject.SetActive(false);
            });
        }
        void OnVideoError(VideoPlayer player, string message)
        {
            preparingVideo = false;
            player.Stop();
            tutorialSurface.gameObject.SetActive(false);
            if (Log != null) Act(() => Log.Append("tutorial_error", Protocol, Now, message));
            Error = "Tutorial playback failed: " + message;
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
                    phaseLabel.text = "Session stopped";
                    promptLabel.text = "Please wait for the researcher.";
                }
                Debug.LogError("Memorability study: " + Error);
            }
        }

        void OnDestroy()
        {
            CancelAi();
            if (!ending && Log != null && Protocol.Phase != StudyPhase.Completed && Protocol.Phase != StudyPhase.Aborted) {
                ending = true;
                try { Log.Append("session_interrupted", Protocol, Now, "Play stopped or scene unloaded; do not treat as complete"); }
                catch (Exception error) { Debug.LogError("Could not record session interruption: " + error.Message); }
            }
            if (videoTexture != null) { videoTexture.Release(); Destroy(videoTexture); }
        }
    }
}
