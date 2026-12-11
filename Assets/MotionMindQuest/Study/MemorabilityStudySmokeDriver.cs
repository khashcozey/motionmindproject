using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace MotionMind.Study
{
    // Created only by the batch test. Never serialized into a participant scene.
    public class MemorabilityStudySmokeDriver : MonoBehaviour
    {
#if UNITY_EDITOR
        int assertions, errors;
        string messages = "";
        void OnEnable() { Application.logMessageReceived += OnLog; }
        void OnDisable() { Application.logMessageReceived -= OnLog; }
        void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) { errors++; messages += message + "\n"; }
        }
        IEnumerator Start()
        {
            var checks = RunPilot();
            string failure = "";
            while (true) {
                bool more = false;
                try { more = checks.MoveNext(); } catch (Exception error) { failure = error.ToString(); }
                if (failure != "" || !more) break;
                yield return checks.Current;
            }
            var settings = UnityEditor.XR.Management.XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            settings.InitManagerOnStart = SessionState.GetBool("MotionMind.Recall.PreviousXR", true);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            SessionState.SetBool("MotionMind.Recall.Smoke", false);
            bool passed = failure == "" && errors == 0;
            Debug.Log("MOTIONMIND_MEMORABILITY_PLAY_" + (passed ? "OK" : "FAILED") + ": " + assertions
                + " assertions, " + errors + " errors. " + failure + messages);
            if (Application.isBatchMode) EditorApplication.Exit(passed ? 0 : 1);
            else EditorApplication.isPlaying = false;
        }

        IEnumerator RunPilot()
        {
            yield return null;
            var controller = FindObjectOfType<MemorabilityStudyController>();
            Check(controller != null, "New study controller must start in Play mode.");
            controller.requiresHeadset = false;
            controller.SessionOutputRoot = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Library", "MemorabilityPlayChecks",
                Guid.NewGuid().ToString("N"));
            controller.Begin(new StudyConfiguration { participantId = "AUTOMATED_PILOT", pairId = "AUTOMATED_PAIR",
                runId = "AUTOMATED_RUN", seed = 17, pilot = true, drawingSeconds = 0 });
            Check(controller.Protocol != null && controller.Error == null, "Automated pilot must start and create its isolated records.");
            var participantDirectory = controller.Log.participantRecordingDirectory;
            Check(Directory.GetDirectories(participantDirectory).Select(Path.GetFileName).OrderBy(name => name)
                .SequenceEqual(new[] { "ED", "ED-LLM", "UD", "UD-LLM", "XD", "XD-LLM" }),
                "Starting a session must create the six participant block folders.");
            Check(Directory.GetDirectories(participantDirectory).All(block => Directory.GetDirectories(block).Length == 22),
                "Each participant block must contain all 22 named gesture folders.");
            foreach (var block in controller.Protocol.blocks) {
                for (int position = 0; position < block.learningOrder.Length; position++) {
                    int referentId = block.learningOrder[position];
                    string folder = ResearchStorage.GestureDirectory(participantDirectory, block, referentId);
                    Check(Path.GetFileName(folder) == (position + 1).ToString("D2") + " - " + StudyReferents.DisplayPrompt(referentId)
                        && Directory.Exists(folder), "Each block folder must follow its own learning order.");
                }
            }
            var stimulusAnchor = controller.cube.transform.parent.parent;
            Check(stimulusAnchor.name == "World-fixed study stimuli" && !stimulusAnchor.IsChildOf(Camera.main.transform),
                "3D stimuli must be room-fixed rather than parented to the moving head camera.");
            Check(controller.cube.GetComponent<MeshFilter>()?.sharedMesh != null &&
                controller.sphere.GetComponent<MeshFilter>()?.sharedMesh != null &&
                GameObject.Find("Cylinder").GetComponent<MeshFilter>()?.sharedMesh != null &&
                GameObject.Find("Capsule").GetComponent<MeshFilter>()?.sharedMesh != null,
                "All study referents must remain 3D meshes.");
            Check(controller.cube.GetComponent<Renderer>().bounds.size.x > 0.12f &&
                controller.cube.GetComponent<Renderer>().bounds.size.x < 0.3f,
                "The main cube should be visible at a comfortable physical scale.");
            var cube = controller.cube;
            var cubeRenderer = cube.GetComponent<Renderer>();
            var markers = new[] { GameObject.Find("Cylinder").GetComponent<Renderer>(),
                GameObject.Find("Capsule").GetComponent<Renderer>(), controller.sphere.GetComponent<Renderer>() };
            for (int side = 0; side < 2; side++) {
                var clip = cube.runtimeAnimatorController.animationClips.First(item => item.name == StudyReferents.CubeClipNames[side]);
                float direction = side == 0 ? 1 : -1;
                float previous = 0;
                for (int frame = 0; frame <= 60; frame++) {
                    clip.SampleAnimation(cube.gameObject, clip.length * frame / 60);
                    var position = cube.transform.localPosition;
                    Check(Mathf.Abs(position.y) < 0.001f && Mathf.Abs(position.z) < 0.001f &&
                        position.x * direction >= previous,
                        "Side movement must progress directly along the horizontal axis.");
                    previous = position.x * direction;
                }
                Check(markers.All(marker => !cubeRenderer.bounds.Intersects(marker.bounds)),
                    "The final cube position must clear all other objects.");
                float offset = Vector3.Dot(cube.transform.position - markers[1 - side].transform.position, stimulusAnchor.right);
                Check(side == 0 ? offset > 0 : offset < 0, "Cube must end beyond the named reference object.");
            }
            cube.transform.localPosition = Vector3.zero;
            var anchoredPosition = cube.transform.position;
            var instructionCanvas = controller.promptLabel.canvas;
            Check(instructionCanvas.renderMode == RenderMode.WorldSpace && controller.phaseLabel.canvas == instructionCanvas &&
                instructionCanvas.transform.IsChildOf(stimulusAnchor), "Both instructions must use the room-fixed canvas.");
            var feedback = instructionCanvas.transform.Find("Recall feedback");
            Check(feedback != null, "The room-fixed participant display must include recall feedback.");
            var checkmark = feedback.Find("Correct checkmark").gameObject;
            var cross = feedback.Find("Incorrect X").gameObject;
            var aiMessage = feedback.Find("AI recall result").GetComponent<UnityEngine.UI.Text>();
            var aiAnalyzing = feedback.Find("AI analyzing message").GetComponent<UnityEngine.UI.Text>();
            var instructionPosition = instructionCanvas.transform.position;
            var instructionRotation = instructionCanvas.transform.rotation;
            var tutorialCanvas = controller.tutorialSurface.GetComponentInParent<Canvas>(true);
            Check(tutorialCanvas.renderMode == RenderMode.WorldSpace && tutorialCanvas.transform.IsChildOf(stimulusAnchor),
                "The tutorial screen must share the room-fixed study anchor.");
            var tutorialPosition = tutorialCanvas.transform.position;
            var tutorialRotation = tutorialCanvas.transform.rotation;
            var camera = Camera.main.transform;
            var initialHeadPosition = camera.localPosition;
            var initialHeadRotation = camera.localRotation;
            camera.localPosition += Vector3.right * 0.2f;
            camera.localRotation *= Quaternion.Euler(10, 30, 0);
            Check(cube.transform.position == anchoredPosition, "Head translation must not drag the study objects.");
            Check(instructionCanvas.transform.position == instructionPosition && instructionCanvas.transform.rotation == instructionRotation,
                "Moving or turning the headset must not move or turn the instructions.");
            Check(tutorialCanvas.transform.position == tutorialPosition && tutorialCanvas.transform.rotation == tutorialRotation,
                "Moving or turning the headset must not move or turn the tutorial screen.");
            camera.localPosition = initialHeadPosition;
            camera.localRotation = initialHeadRotation;
            var protocol = controller.Protocol;
            int count = 0;
            int llmIncorrectTrials = 0;
            bool checkedUdCreation = false, checkedNoGesture = false;
            while (protocol.Phase != StudyPhase.Completed) {
                if (protocol.HasTrial) {
                    float expectedStartScale = protocol.ReferentId == 14 ? 0.9f : 0.6f;
                    Check(Mathf.Abs(cube.transform.localScale.x - expectedStartScale) < 0.001f,
                        "New cues must begin at their assigned scale, with enlargement only for solo shrink.");
                    Check(controller.promptLabel.text == StudyReferents.DisplayPrompt(protocol.ReferentId), "Participant prompt must match the live protocol referent.");
                    Check(!feedback.gameObject.activeSelf && controller.promptLabel.enabled && !controller.CanShowLlmRecallFeedback,
                        "Each cue must start with fresh instructions and no available AI result.");
                    Check(controller.UseAutomaticGestureRecording == (protocol.Phase == StudyPhase.Training),
                        "Reinforcement and recall must not stop recordings based on hand-motion quiet time.");
                    if (protocol.IsTutorialTraining) {
                        int referent = protocol.ReferentId;
                        Check(!controller.CanAdvanceTrial && !controller.CanManualRespond && !controller.Recording.AwaitingAutomaticAttempt,
                            "Video training must wait for playback without arming gesture capture.");
                        controller.ConfirmPilotTutorial();
                        Check(controller.CanAdvanceTrial && !controller.TutorialPlayed && !controller.ResponseRecorded && !controller.CanManualRespond &&
                            !controller.Recording.CanStart && !controller.Recording.AwaitingAutomaticAttempt,
                            "A pilot placeholder must enable reinforcement without playback, a gesture, or a recording.");
                        controller.Next();
                        Check(controller.Error == null && protocol.Phase == StudyPhase.Reinforcement && protocol.ReferentId == referent &&
                            controller.CanManualRespond, "The participant must first perform the demonstrated gesture during reinforcement.");
                        yield return null;
                        continue;
                    }
                    if (protocol.Phase == StudyPhase.Training && protocol.Source == GestureSource.UD && !checkedUdCreation) {
                        int before = protocol.Responses;
                        controller.DemonstrateObjectAnimation();
                        Check(!controller.ResponseRecorded && protocol.Responses == before, "Demonstration must not count as a participant response.");
                        double demoStart = controller.Now;
                        while (!controller.CanResetObjects && controller.Now - demoStart < 5) yield return null;
                        Check(controller.CanResetObjects, "Demonstration must finish before reset.");
                        controller.ResetObjects();
                        Check(Mathf.Abs(cube.transform.localScale.x - expectedStartScale) < 0.001f,
                            "Reset after a demonstration must restore the assigned cue scale.");
                        controller.MarkGestureCreated();
                        controller.RedefineGesture();
                        Check(!controller.GestureCreated && !controller.ResponseRecorded && protocol.Responses == before,
                            "Redefinition must require a new creation and must not count a response.");
                        checkedUdCreation = true;
                    }
                    bool creation = protocol.ReferentId == 15 || protocol.ReferentId == 20;
                    if (creation) Check(!controller.cube.GetComponent<Renderer>().enabled, "Creation trials must start without the cube.");
                    bool isRecall = protocol.Phase == StudyPhase.Recall;
                    if (isRecall && !protocol.blocks[protocol.BlockIndex].forLlm && protocol.TrialIndex == 0) {
                        controller.RecordEvaluation(GestureEvaluation.Incorrect);
                        Check(cross.activeInHierarchy && !checkmark.activeSelf && !aiMessage.gameObject.activeSelf && !aiAnalyzing.gameObject.activeSelf &&
                            controller.CanAdvanceTrial && !controller.AnimationPending && controller.ExecutedIntentId == 0,
                            "Incorrect regular recall must show the X and allow immediate advancement without animation.");
                    } else if (isRecall && !protocol.blocks[protocol.BlockIndex].forLlm && !checkedNoGesture) {
                        controller.RecordEvaluation(GestureEvaluation.NoGesture);
                        controller.NoObjectResponse();
                        Check(controller.ExecutedIntentId == 0 && controller.CanAdvanceTrial && cross.activeInHierarchy,
                            "No gesture must show the X and can advance without animation.");
                        checkedNoGesture = true;
                    } else if (isRecall && protocol.blocks[protocol.BlockIndex].forLlm && protocol.TrialIndex == 0) {
                        controller.RecordEvaluation(GestureEvaluation.Incorrect);
                        Check(cross.activeInHierarchy && !controller.promptLabel.enabled && controller.CanShowLlmRecallFeedback &&
                            !controller.CanAdvanceTrial && !controller.CanExecuteObjectAction && !controller.AnimationPending &&
                            aiAnalyzing.gameObject.activeInHierarchy && aiAnalyzing.text == "AI is Analyzing the gesture you performed." &&
                            aiAnalyzing.rectTransform.anchoredPosition.y < ((RectTransform)cross.transform).anchoredPosition.y,
                            "An incorrect LLM recall must show the analyzing message below the X and enable the AI buttons.");
                        bool aiCorrect = llmIncorrectTrials++ == 0;
                        if (aiCorrect) {
                            controller.TogglePause();
                            Check(!feedback.gameObject.activeSelf && !controller.CanShowLlmRecallFeedback,
                                "Pausing must hide feedback and disable the AI controls.");
                            controller.TogglePause();
                            Check(cross.activeInHierarchy && aiAnalyzing.gameObject.activeInHierarchy && controller.CanShowLlmRecallFeedback,
                                "Resuming must restore the pending feedback.");
                        }
                        controller.ShowLlmRecallFeedback(aiCorrect);
                        Check(aiMessage.gameObject.activeInHierarchy && !aiAnalyzing.gameObject.activeSelf && !cross.activeSelf && !checkmark.activeSelf &&
                            !controller.CanShowLlmRecallFeedback && aiMessage.text == (aiCorrect ?
                            "AI detected the correct gesture! Good work!" : "AI did not detect the correct gesture!") &&
                            (aiCorrect ? aiMessage.color.g > aiMessage.color.r : aiMessage.color.r > aiMessage.color.g),
                            "The AI result must replace the X with the matching message and color once per trial.");
                        if (aiCorrect) {
                            Check(controller.ExecutedIntentId == protocol.ReferentId && controller.AnimationPending,
                                "AI Correct must start the requested animation immediately.");
                        } else {
                            Check(controller.CanAdvanceTrial && !controller.AnimationPending && controller.ExecutedIntentId == 0,
                                "AI Incorrect must allow immediate advancement without animation.");
                        }
                    } else if (isRecall) {
                        controller.RecordEvaluation(GestureEvaluation.Correct);
                        Check(checkmark.activeInHierarchy && !cross.activeSelf && !aiMessage.gameObject.activeSelf && !aiAnalyzing.gameObject.activeSelf &&
                            !controller.NeedsLlmRecallFeedback && controller.ExecutedIntentId == protocol.ReferentId && controller.AnimationPending,
                            "Correct recall must show the checkmark and start the requested animation immediately in every block.");
                    } else {
                        controller.RecordResponse(true);
                    }
                    Check(controller.ResponseRecorded && controller.Error == null, "A gesture response must record successfully before advancing.");
                    Check(!controller.CanManualRespond, "A completed response must block a second action or evaluation.");
                    if (controller.ExecutedIntentId != 0)
                        Check(!controller.CanAdvanceTrial, "Advancement must wait for the object animation.");
                    if (creation && controller.ExecutedIntentId == protocol.ReferentId)
                        Check(controller.cube.GetComponent<Renderer>().enabled, "Create response must make the cube visible.");
                    if (protocol.ReferentId == 20 && controller.ExecutedIntentId == protocol.ReferentId)
                        Check(controller.sphere.GetComponent<Renderer>().enabled, "Create-both response must make the sphere visible.");
                    count++;
                    double waitStart = controller.Now;
                    while (!controller.CanAdvanceTrial && controller.Now - waitStart < 5) yield return null;
                    Check(controller.CanAdvanceTrial, "Object animation must finish before advancing.");
                    controller.Next();
                }
                else controller.Next();
                Check(controller.Error == null, "Every phase transition must succeed.");
                yield return null;
            }
            Check(count == 308 && protocol.Responses == 308, "The six blocks must complete all 308 gesture response opportunities.");
            Check(checkedUdCreation, "UD creation path must be exercised.");
            var blockFolders = Enumerable.Range(1, protocol.blocks.Length).Select(controller.Log.BlockDirectory).ToArray();
            var events = blockFolders.SelectMany(folder => File.ReadLines(Path.Combine(folder, "events.csv")).Skip(1)).ToArray();
            Check(events.Count(line => line.Contains("\"response_performed\"")) == 302, "Performed response markers must reach disk for animated responses.");
            Check(events.Count(line => line.Contains("\"llm_recall_feedback\",\"Correct\"")) == 1 &&
                events.Count(line => line.Contains("\"llm_recall_feedback\",\"Incorrect\"")) == 2,
                "Manual AI feedback must reach the session log in all three LLM blocks.");
            var woz = blockFolders.SelectMany(folder => File.ReadLines(Path.Combine(folder, "woz-events.csv")).Skip(1)).ToArray();
            Check(!woz.Any(line => line.Contains("\"ED\",\"Training\"") || line.Contains("\"XD\",\"Training\"")),
                "ED/XD video viewings must not produce gesture or object-response records.");
            Check(woz.Count(line => line.Contains("\"Incorrect\"") && line.Contains("\"no_object_response\"")) == 5 &&
                woz.Count(line => line.Contains("\"Incorrect\"") && line.Contains("\"action_executed\"")) == 1,
                "Incorrect final results must log no object response, and an AI-correct result must log its action.");
            Check(woz.Any(line => line.Contains("\"NoGesture\"") && line.Contains("\"no_object_response\"")),
                "No gesture and no response must reach the WoZ log.");
            Check(woz.Count(line => line.Contains("\"object_demonstration\"")) == 1 &&
                woz.Count(line => line.Contains("\"gesture_redefined\"")) == 1,
                "Demonstration and redefinition must have separate events.");
            Check(events.Count(line => line.Contains("\"session_completed\"")) == 1, "Session completion must be recorded exactly once.");
            Check(events.Count(line => line.Contains("\"pilot_tutorial_placeholder\"")) == 88, "All assigned gesture blocks must explicitly log their pilot placeholders.");
            var coding = blockFolders.SelectMany(folder => File.ReadLines(Path.Combine(folder, "recall-coding.csv")).Skip(1)).ToArray();
            Check(coding.Length == 132 && coding.Count(line => line.EndsWith("-LLM\"")) == 66,
                "All 132 recall coding rows must be exported with the regular and LLM blocks distinguished.");
            for (int index = 0; index < blockFolders.Length; index++) {
                var timing = File.ReadAllLines(Path.Combine(blockFolders[index], "timing-events.csv"));
                string block = ",\"" + (index + 1) + "\",\"" + protocol.blocks[index].Label + "\",\"" + protocol.blocks[index].source + "\",";
                Check(timing.Skip(1).All(line => line.Contains(block)) &&
                    timing.Count(line => line.Contains("\"block_completed\"")) == 1,
                    "Each timing log must contain only its own block and a single completion event.");
            }
            Check(!string.IsNullOrEmpty(controller.phaseLabel.text) && controller.phaseLabel.text.Contains("complete"), "Participant display must show completion.");
        }
        void Check(bool success, string message) { assertions++; if (!success) throw new InvalidOperationException(message); }
#endif
    }
}
