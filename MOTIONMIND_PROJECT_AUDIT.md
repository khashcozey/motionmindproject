# MotionMind project roadmap and implementation audit

Audited: current `wizardOfOz` working tree. This report is based on static inspection. Unity, Windows, OBS, and Quest behavior was not run or verified.

## A. Roadmap status

| Feature | Status | Evidence | Missing work | Priority |
|---|---|---|---|---|
| Quest/OpenXR and hands | Needs Runtime Verification | `Assets/XR/Settings/OpenXRPackageSettings.asset:501`; `Assets/Oculus/OculusProjectConfig.asset:17`; `Assets/Scenes/QuestMemorabilityStudy.unity` | Verify the active hand-tracking path and both hands in Quest. OpenXR hand-tracking entries appear disabled; Meta may supply another path. | P0 |
| Room-space objects and participant UI | Needs Runtime Verification | `Assets/MotionMindQuest/Study/MemorabilityStudyController.cs:194`; `Assets/MotionMindQuest/Study/ManualLlmAssistance.cs:100` | Verify stability, visibility, comfort, and feedback readability in the headset. | P0 |
| 22 actions and Wizard of Oz controls | Partial | `Assets/MotionMindQuest/Study/MemorabilityProtocol.cs:179`; `Assets/MotionMindQuest/Study/MemorabilityStudyController.cs:450`; `Assets/MotionMindQuest/Editor/MemorabilityStudyOperator.cs:211` | IDs, four evaluations, requested/executed action separation, reset, and animation guards exist; test every animation and guard. | P0 |
| UD, ED, XD phases | Partial | `Assets/MotionMindQuest/Study/MemorabilityProtocol.cs:84`; `Assets/MotionMindQuest/Study/MemorabilityStudyController.cs:322` | Creation/redefinition, training, reinforcement, drawing, and recall exist; confirm instructions and scoring against approved materials. | P1 |
| Counts and counterbalancing | Complete in code | `Assets/MotionMindQuest/Study/MemorabilityProtocol.cs:84-149` | Three blocks × 22 referents × training, reinforcement, recall = 198 responses per run. Group assignment is entered manually and needs an enrollment schedule. | P1 |
| ED/XD tutorials | Blocked | `Assets/MotionMindQuest/Study/MemorabilitySessionLog.cs:57`; `StudyMaterials.example.json` | No tutorial video files were found in the repository. Measured sessions require one existing described video for each of 22 ED and 22 XD referents. | P1 |
| OBS and local recording | Needs Runtime Verification | `Assets/MotionMindQuest/Study/ObsGestureRecording.cs:166`; `Assets/MotionMindQuest/Editor/MemorabilityStudyOperator.cs:59` | WebSocket v5, attempts, metadata, verified copy, invalidation, and trial blocking exist. Verify real OBS connection, footage, interruption recovery, and Windows storage. | P0 |
| Manual ChatGPT workflow | Partial | `Assets/MotionMindQuest/Study/ManualLlmAssistance.cs:149`; `Assets/MotionMindQuest/Editor/MemorabilityStudyOperator.cs:119` | Finalized attempt selection, neutral filename, prompt, manual entry, uncertainty, correction, and independent feedback/action controls exist; test end to end. | P0 |
| Windows FFmpeg and async trial safety | Needs Runtime Verification | `Assets/MotionMindQuest/Study/ManualLlmAssistance.cs:58`; `Assets/MotionMindQuest/Editor/MemorabilityStudyChecks.cs:56` | PATH/executable selection and session/trial/recording/operation identity checks exist; Unity regression checks and Windows remux have not run. | P0 |
| Logging and analysis | Partial | `Assets/MotionMindQuest/Study/MemorabilitySessionLog.cs:92`; `Assets/MotionMindQuest/Study/ManualLlmAssistance.cs:126` | Session, events, WoZ, recording, manual LLM, and blank recall coding files exist. Approved scoring and joined-data validation remain. | P1 |

The project models two run conditions, `baseline` and `assisted`, each containing UD, ED, and XD blocks. This yields the six source-by-condition combinations across runs; one session is not six separate settings.

## B. Critical issues

1. **Measured stimuli are absent.** The repository has no ED/XD tutorial videos. The measured-session guard rejects missing files (`MemorabilitySessionLog.cs:57`).
2. **Quest behavior is unverified.** Room anchoring, headset UI, hand representation, and all 22 animations need direct inspection. Disabled OpenXR hand-tracking entries merit investigation, although they do not by themselves prove Meta hand tracking is unavailable.
3. **Upload answer leakage requires human review.** The upload filename is neutral and review confirmation is logged, but software cannot detect a visible target label, object response, or identifying detail in footage (`MemorabilityStudyOperator.cs:148`).
4. **Outcome scoring is not finalized.** `recall-coding.csv` leaves strict and relaxed scores blank. Human evaluation, LLM prediction, feedback, and executed action are separate, but task success and assistance effectiveness need an approved coding rule (`MemorabilitySessionLog.cs:162`).
5. **Manual timing is not server inference timing.** It includes upload, browser work, and researcher entry (`ManualLlmAssistance.cs:229`).

## C. Remaining development tasks

### P0 — Before a full pilot

- Compile and run in Unity 6000.3.21f1 on the Windows research PC.
- Run `MemorabilityStudyChecks.Run` and resolve failed assertions.
- Verify Quest hands, room anchoring, participant text, and all 22 animations and resets.
- Test OBS WebSocket start/stop, repeated attempts, disconnection, and footage framing.
- Test MP4 copy and MKV remux on Windows, including paths with spaces and different drives; verify skip or trial change during preparation cannot update the next trial.

### P1 — Before measured participants

- Supply and validate all 44 ED/XD tutorials, mappings, provenance, and playback.
- Approve the assistance trigger, feedback order, uncertainty/retry handling, and final scoring rubric.
- Establish participant-to-group and condition-order assignment; validate complete baseline and assisted runs and reconcile their logs.
- Confirm that session duration is workable with manual ChatGPT analysis.

### P2 — Later

- Add a joined analysis export after scoring rules are approved.
- Update older study documentation that describes earlier scene or storage behavior.

## D. Windows and Quest testing plan

Use pilot data and the detailed checklist in `WINDOWS_MANUAL_LLM_VALIDATION.md`.

1. Confirm Windows OpenXR runtime, Quest Link, both hands, passthrough, cues, and stable objects.
2. Traverse baseline UD, ED, and XD training, reinforcement, five-minute drawing, and recall; inspect all actions and resets.
3. Record and save two OBS attempts for one trial; inspect filenames, original and copied files, `recordings.csv`, invalidation, and a connection interruption.
4. In an assisted pilot, prepare MP4 and MKV clips, preview and confirm the chosen clip, manually upload it, record a prediction different from the target, show/hide feedback in Quest, apply the predicted action, and advance.
5. Repeat with Uncertain, unavailable/skip, correction after feedback, missing video, and cancellation during preparation. Check session, trial, and recording IDs in every relevant log.
6. Finish a full run and reconcile `session.json`, `events.csv`, `woz-events.csv`, `recordings.csv`, `manual-llm-events.csv`, and `recall-coding.csv`.

## E. Final readiness assessment

| Question | Assessment |
|---|---|
| Unity/Wizard of Oz environment complete? | Implemented in code; not runtime verified. |
| UD, ED, XD workflows complete? | Protocol flow exists; ED/XD measured materials are missing. |
| OBS and local storage ready? | Implemented; Windows/OBS verification required. |
| Manual ChatGPT assistance complete? | Implemented in code; Windows remux and complete workflow unverified. |
| Participant AI feedback complete? | World-space panel exists; Quest visibility unverified. |
| All experimental stimuli available? | No. ED/XD tutorial videos are absent from this checkout. |
| Logging sufficient for analysis? | Substantial event data exists; approved scoring and a reconciliation pilot are still needed. |
| Full baseline pilot possible? | Designed to be possible with marked tutorial placeholders, subject to compilation and Quest/OBS checks. |
| Full assisted pilot possible? | Designed to be possible, subject to those checks plus Windows FFmpeg and manual upload validation. |
| What blocks measured sessions? | Missing ED/XD tutorials, unresolved protocol/scoring decisions, and absent Windows/Quest end-to-end validation. |

## Validation performed

Static file inspection and `git diff --check` passed. Unity compilation, Unity automated checks, Play Mode, Windows FFmpeg, OBS, and Quest hardware tests were not run. Installed Unity editors are 2019.4.4f1 and 6000.6.4f1; the project specifies 6000.3.21f1. Python backend tests could not start because `pytest` is not installed.
