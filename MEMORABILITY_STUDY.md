# Gesture memorability study on Quest 3

This Unity project contains the six-block study, its tutorial videos, recording
controls, and a separate direct-interaction practice scene.

The paper is **Recall This Gesture? Investigating Gesture Memorability in Extended
Reality**, DOI [10.1109/TVCG.2026.3678203](https://doi.org/10.1109/TVCG.2026.3678203).
Section IV describes Wizard of Oz control: the participant performs a gesture and
the researcher triggers the object's response. Pinch/grip recognition in the practice
scene is not used to judge or execute measured gestures.

## What is implemented

### Recent work (November 2026)

- Merged the `WizardOfOZ` animation corrections into `wizardOfOZ`: adjusted movement
  and rotation clips, added the solo-shrink clip and cue scale, and extended animation
  checks.
- Added OBS WebSocket recording controls, automatic capture triggered by tracked hand
  motion, manual start/stop and retry controls, saved-attempt validation, and recording
  logs. Added a Quest RGB camera-only desktop window that OBS can capture.
- Added a researcher-operated manual ChatGPT workflow for the legacy assisted mode:
  prepare and review a clip, record a prediction or uncertainty, show participant
  feedback, and trigger the selected action independently.
- Expanded the study to six blocks: ED, UD, XD and their LLM counterparts. Groups 1–3
  start with regular blocks; groups 4–6 start with LLM blocks. Added participant,
  block, and gesture recording folders and 132-row recall coding sheets.
- The researcher reports that Quest camera recording and hand visibility in the
  headset now work. These observations have not been reproduced by automated tests
  in this checkout; check saved footage before collecting measured data.

- Three gesture sources: ED (elicitation-defined), UD (user-defined), XD (expert-defined).
- Groups 1–3 start with the regular blocks. Groups 4–6 start with the LLM blocks.
  Each group uses the same source order for both sets of blocks.
- Each block has 22 training and reinforcement pairs. In ED and XD, the participant
  watches the assigned video in the headset and first performs the gesture during
  reinforcement. In UD, the participant creates a gesture and repeats it during
  reinforcement. The same procedure applies in the matching LLM blocks.
- After the 22 pairs, the participant takes a 300-second drawing break. A PC alarm
  signals when the operator can give the recall instructions and begin the 22 recall trials.
  The six blocks have 88 assigned tutorial viewings and 308 gesture response opportunities,
  including 132 recall trials.
- Separate researcher commands for response animation, no gesture attempt, and next cue.
- Session-specific participant records, saved random orders, event timing, external
  recording references, notes/synchronization markers, and blank recall coding sheets.
- Pause/resume and abort. Losing head tracking or headset input focus during a trial
  pauses the session. Select **Resume session** after returning to the study.
  Drawing time is real elapsed time and continues during operator pauses.

## What is still needed before claiming a reproduction

The repository includes the researcher-supplied ED and XD demonstrations. Confirm
their correspondence to the published gesture sets in Appendix D, and obtain the
original participant instructions and approved scoring rubric before claiming a
reproduction. [Publisher page](https://ieeexplore.ieee.org/document/11457803/) ·
[Author's paper copy](https://nuilab.org/pubs/10.1109_TVCG.2026.3678203.pdf)

Two implementation choices remain to be checked against those original materials:

1. This app uses independent seeded Fisher–Yates orders for learning and recall.
   The paper specifies block counterbalancing but does not fully specify within-block
   orders. Every actual order is saved in the session metadata.
2. Tutorials are presented on a video panel inside the headset, including their audio.
   Confirm the original tutorial presentation location and instructions. The participant
   instructions in this version are a paraphrased implementation, not the original script.

Hardware is also an adaptation: Quest 3 video passthrough replaces HoloLens 2 optical
see-through. The study objects are anchored in room space. Confirm stimulus
distance, angular size, visibility, and comfort in a headset pilot. This scene has no
eye-gaze recording or automatic correctness scoring. Optional semantic AI assistance is
researcher-triggered during assisted recall; see `instant_backend/README.md`.
An unnamed, time-zero callback was removed from `cubeSelect.anim` because Unity raised
an animation error when selecting the cube. Its animation curves and timing are unchanged.

All these choices are recorded in `session.json`. The code's material checks do not
establish that supplied clips match the published gestures, or replace a researcher
checking the complete procedure against the authors' materials.

## Prepare the gesture materials

The operator defaults to the repository's [StudyMaterials.json](StudyMaterials.json).
It maps each of the 22 commands to an MP4 in [StudyMaterials/ED](StudyMaterials/ED)
and another in [StudyMaterials/XD](StudyMaterials/XD). The videos retain their
supplied filenames. The mapping uses the action name because the source numbering
differs from Unity's referent IDs. For example, `1_createED.mp4` demonstrates
Unity referent 15, **Create object**. Regular and LLM blocks share the videos for
their gesture source.

The supplied ED files for **Destroy yellow cube** (referent 16, `3_destroyED.mp4`)
and **Select yellow cube** (referent 17, `5_selectED.mp4`) contain identical footage.
Confirm the intended demonstrations for these two commands before collecting measured ED trials.

Researcher headset review identified reversed object-animation directions for the four
XD rotation cues: **Spin yellow cube left/right** and **Rotate yellow cube up/down**.
The XD and XD-LLM object responses use the opposite yaw/pitch clips for referents 9–12.
The written cues, tutorial videos, and ED/UD object responses are unchanged.

Researcher review found that the supplied ED vertical-movement filenames describe the
opposite gestures in their footage. The manifest therefore assigns `14_move_downED.mp4`
to **Move yellow cube up** (referent 3) and `13_move_upED.mp4` to **Move yellow cube down**
(referent 4). This applies to ED and ED-LLM; the participant cue text and XD videos are unchanged.

To use a different set, copy `StudyMaterials.example.json`, fill in its provenance
and tutorial entries, and choose **Select tutorial manifest** in the operator.
Relative video paths resolve from the manifest's folder.

Measured-session setup rejects missing, duplicate, undescribed, or nonexistent video
entries. It also requires an external participant recording reference and the
300-second interval. The operator can begin ED/XD reinforcement after playback finishes.
The manifest SHA-256 is recorded for provenance; retain the exact manifest and media
with the study records because hashing the manifest does not hash the video bytes.

## Run a pilot

1. Use the same wired Quest Link setup as the working practice app. Keep Meta Link's
   Developer Runtime Features and Passthrough over Link enabled. Set Meta Link as
   Windows' active OpenXR runtime if the blue default-runtime banner is still present.
2. Open this project in Unity 6000.3.21f1.
3. Choose **Tools → MotionMind → Run Memorability Study**.
4. In the **Memorability study** operator window, enter a pseudonymous participant ID,
   the assigned Latin-square group, and a randomization seed. Choose a new seed when
   appropriate; keep a saved seed to reproduce a particular schedule.
5. Leave **PILOT / not measured data** enabled while original materials or procedure
   details are missing. Pilot displays and records are explicitly marked.
6. Configure OBS and confirm a test recording shows the participant's full gestures,
   including both hands. The study operator can start, stop, save, and retry recordings;
   see the Windows/Quest validation section below.
7. With the participant wearing the headset and tracking active, begin the session.
8. In ED/XD training, the assigned clip starts automatically on a room-fixed screen.
   If the participant missed it, choose **Replay gesture video** before beginning
   reinforcement. When the participant is ready, choose **Begin reinforcement**.
   The participant then performs the demonstrated gesture for the same command.
   For a pilot without working media, **PILOT ONLY: use tutorial placeholder**
   exercises this transition. In UD training, ask the participant to invent a
   gesture, record the creation outcome, choose the object response, and advance
   to reinforcement. **Skip to Test** opens the current block’s first recall cue
   directly from training or reinforcement and logs the skip in `events.csv`.
9. Entering reinforcement requests an OBS recording automatically when OBS and the
   footage check are ready. After the participant finishes the gesture, select
   **Stop & Save**, then **Gesture Performed** and the object response. If OBS was
   not ready when reinforcement began, select **Start Recording** before the
   participant moves. Reinforcement recordings do not stop after a quiet interval.
   During recall in all six blocks, select **Start Recording**
   before the gesture and **Stop & Save** afterward. **Correct** shows a large green
   checkmark and starts the requested movement. In a regular block, **Incorrect**
   shows a red X and lets you select **Next phase / cue** immediately. **Ambiguous**
   and **No Gesture** also show the X and keep their own scores in the log.
   In an LLM block, **Incorrect** also shows “AI is Analyzing the gesture you performed.”
   below the X. Review the saved clip in ChatGPT and ask it
   to choose one of the 22 gestures. Compare its answer with the cue and select
   **AI Correct** or **AI Incorrect** to show the corresponding message in the
   headset. **AI Correct** starts the requested movement. **AI Incorrect** lets
   you select **Next phase / cue** immediately. After a movement, wait for the
   animation to finish before advancing.
10. After all training/reinforcement pairs, the participant removes the headset and
    draws their favourite animal. The operator sees the timer. The app prevents early
    entry into recall; it does not automatically begin trials when the alarm sounds.
11. Restore the headset, show/read recall instructions, resolve questions, and begin
    recall. Tutorials are unavailable in recall. Continue to the next block when done.
12. Preserve the session folder and its matching external recording. Stop and restart
    Play for a new participant. Use a new session rather than attempting to resume a
    crashed run; interruption/abort events distinguish incomplete records.

To turn off the Quest palm-pinch menu shortcut, turn off **Hand and Body Tracking**
in **Settings → Hands & body** on the headset. With headset hand tracking off, use
the manual OBS recording controls. [Meta Quest hand tracking settings](https://www.meta.com/help/quest/290147772643252/)

**Tools → MotionMind → Run Direct Interaction** still launches the separate grabbing
practice scene. Practice with fixed gestures before a measured session can prime a
participant's gesture choices; match any familiarization to the agreed protocol.

## Data and scoring

The Memorability Study Operator runs six blocks per participant.

| Latin-square group | Block order |
| --- | --- |
| 1 | ED → UD → XD → ED-LLM → UD-LLM → XD-LLM |
| 2 | XD → ED → UD → XD-LLM → ED-LLM → UD-LLM |
| 3 | UD → XD → ED → UD-LLM → XD-LLM → ED-LLM |
| 4 | ED-LLM → UD-LLM → XD-LLM → ED → UD → XD |
| 5 | XD-LLM → ED-LLM → UD-LLM → XD → ED → UD |
| 6 | UD-LLM → XD-LLM → ED-LLM → UD → XD → ED |

Every block uses training, reinforcement, the drawing interval and recall. The seed
sets separate learning and recall orders for each block. The LLM blocks follow the
same human scoring controls and save footage for manual LLM review. The operator
records the AI result before advancing from an incorrectly recalled gesture.

The selected **Research Data Directory** contains a participant folder with `UD`, `XD`,
`ED`, `UD-LLM`, `XD-LLM` and `ED-LLM` subfolders. Each block contains 22 gesture
folders numbered `01`–`22` in that block's learning order, followed by the cue shown
in Unity. For example, if the seventh gesture learned in an `UD-LLM` block is Roll
yellow cube clockwise, `p002/UD-LLM/07 - Roll yellow cube clockwise/` holds its
training, reinforcement, and recall clips and any retries. Recall uses a separately
shuffled order, but its clips go into the matching numbered learning folder.
Reusing a participant ID with a different learning order or an older unnumbered
layout is rejected to avoid mixing recordings; preserve the existing data and use
a new participant ID.
Use **Open Gesture Folder** for the current cue or **Open participant recordings**
under **Session details and files**. Unity saves the clips locally for manual upload.

Session records go to `Study Sessions/<participant>/Session_<unique-session-id>/`
under the same research directory. The default research directory is
`Application.persistentDataPath/MemorabilitySessions`.

- `session.json`: participant label, pilot flag, group, seed, actual learning/recall
  orders, block folder names in study order, recording reference, materials
  provenance/hash, versions, and adaptations.
- `materials-manifest.json`: an exact copy of the supplied manifest when one is used.
  Its raw file SHA-256 matches the hash in session metadata. Retain the media separately.

Each block gets a folder such as `Block_01_ED` or `Block_04_ED-LLM` inside the
session. The number follows the participant's assigned order. The app creates
each folder when its block starts and writes events as they happen. Use **Open
current block logs** under **Session details and files** to find the active folder.

- `events.csv`: fixed 13-column UTF-8 CSV with UTC timestamps and unscaled elapsed time,
  phase, source, block, referent, trial index, event, and notes. Quoted commas/newlines
  and computer locales do not change its column structure. `gesture_evaluated` records
  the human score and `llm_recall_feedback` records whether ChatGPT matched the cue.
- `timing-events.csv`: timestamped event markers, including `block_completed`.
  Elapsed time and sequence numbers continue across blocks within the session.
- `woz-events.csv`: gesture assessments and researcher-triggered responses.
- `recordings.csv`: recording attempts and paths relative to the session directory.
- `manual-llm-events.csv` and `ai-events-v1.jsonl`: manual and automatic assistance
  audit trails when those workflows are used.
- `recall-coding.csv`: 22 rows for that block's referents, with blank scores and coder fields.

Match event markers to the external video using the session/recording reference and
recorded synchronization notes. In ED/XD training, `tutorial_completed` in
`events.csv` marks the first completed viewing. `tutorial_replay_requested` and
`tutorial_replay_completed` record additional viewings. Gesture recording starts
with reinforcement, which provides the participant's demonstrated baseline for coding recall. For UD,
use the participant's own created gesture as the baseline.
If a UD gesture changes during training, record a note identifying the replacement
baseline in the video. Confirm the original rubric for strict and partial coding.
Scoring and coder agreement remain an external video-analysis step.

An I/O failure stops further session actions and shows an error. Events already
written are retained. CSVs are event records, not a resumable application checkpoint.
All six blocks use the same OBS capture. An `animation_command` event means the researcher issued that command,
not that rendering or a participant's correctness was independently verified.

## Verification

Run these Unity batch entry points, with separate log files:

- `MotionMind.Editor.MemorabilityStudyChecks.Run` with `-batchmode -nographics -quit`:
  full schedules for all groups, phase/timing guards, saved orders, CSV/coding exports,
  material validation, and scene/Animator wiring.
- `MotionMind.Editor.MemorabilityStudySmokeTest.Run` with `-batchmode -nographics`
  and **without** `-quit`: the scene/controller runs a six-block pilot with
  88 tutorial placeholders and 308 gesture response opportunities,
  checks create-object visibility, recall feedback, and on-disk event counts, then exits. It disables
  headset startup for that test and restores the XR setting afterward.

Automated test records are isolated under ignored `Library/MemorabilityChecks` and
`Library/MemorabilityPlayChecks`. The smoke test uses pilot tutorial placeholders and
a zero-second pilot distraction interval; it does not validate original video decoding,
headset presentation, physical gesture recording, or the five-minute experience in a
participant session. The non-pilot model timing is covered separately by clock tests.

## Legacy Instant assistance

The legacy three-block assisted workflow is documented in `instant_backend/README.md`
for backend startup, camera prerequisites, capture/replay controls, data records,
and the explicit offline evaluation workflow. Meta XR Core and MRUK are pinned to
209.0.0 through Unity Package Manager. The study scene and Meta project config have
camera access enabled; **Tools > MotionMind > Configure Quest Camera Access** can
reapply this setup. Raw-camera preview over Quest Link still requires a hardware
test and the Link app's camera-access permission. A replay provider is labeled for
offline tests and must not be represented as live Quest capture.

For an immediate camera-only check, stop the current pilot and open **Tools >
MotionMind > Quest Camera Preview** (Ctrl+Shift+K). This diagnostic starts the
headset scene without creating participant records or calling the LLM. Verify
visible room details and moving hands; a frame counter or color-bar test pattern
does not establish physical camera capture. Stop the preview before starting a
participant session.

## Windows and Quest recording validation

Use the project's Unity version (`ProjectSettings/ProjectVersion.txt`) on the Windows research PC. Keep research storage outside the Git checkout. The researcher initiates every ChatGPT upload manually.

## Quest 3 physical-hand RGB proof of concept

Run this check before opening a participant session. Use the headset's forward-facing RGB camera as the OBS source. The Quest scene and its rendered Game view are separate from the camera-only window.

1. In the Windows Meta Horizon Link app, make Meta the active OpenXR runtime. Under **Settings > Developer** (**Beta** on some versions), enable **Developer Runtime Features**, **Passthrough over Link**, and **Passthrough Camera API permissions** (Link 2.1 or later). Restart Unity and reconnect the headset over USB. Enter the Link dashboard and wear the headset so the app has VR focus.
2. The repository pins Meta XR Core and MRUK 209.0.0. The study scene enables passthrough and requests `horizonos.permission.HEADSET_CAMERA` at startup, and the Meta project config enables camera access. If these settings were removed in a local scene or project configuration, reapply them with **Tools > MotionMind > Configure Quest Camera Access**.
3. Stop any participant run. Open **Tools > MotionMind > Quest Camera Preview**. The preview starts with the left camera at 1280 × 960. To try the right camera, stop the preview, select **Right**, and restart it. Check the actual dimensions and observed preview rate. Move a hand in view and verify the picture responds. Stop if you see a test pattern or a frozen view.
4. Select **Open camera-only desktop window**. In an OBS test scene, add **Window Capture** for **MotionMind Quest RGB - OBS Test**. Keep the window open and unminimized. Crop any window borders and confirm the OBS program image contains only the camera picture. If OBS cannot target the utility window directly, try the alternate Window Capture method. Treat capture as unverified until the clip plays back correctly.
5. In the study operator, connect to OBS and use **Start Test Recording** and **Stop Test Recording** before starting a session. Record one hand, then two hands, including gestures with both arms at their widest and lowest positions and with normal head motion. Preview the saved clip on Windows. Check full gesture coverage, motion quality, orientation, apparent frame rate, start/end timing, and the actual local filename. Check for frozen or black intervals, Unity objects, target cues, and desktop UI. The RGB camera image covers a smaller area than headset passthrough, so confirm placement and choose the better camera from actual clips.
6. **Run Memorability Study** opens the camera-only desktop window, and the feed stays available during the participant session. After the pilot passes, use the same verified OBS Window Capture source for study recordings. Keep the window open and focus the study operator for recording shortcuts. If Link cannot supply stable real frames, validate the same camera with Meta's CameraViewer sample installed on the Quest. A native fallback would encode the headset camera frames on-device and import the finalized clip into the existing Windows session using the locked trial and attempt identifiers.

### If virtual hands or the physical camera are missing

- On the headset, open **Settings > Movement tracking** and turn on **Hand and body tracking** and **Auto Switch Between Hands and Controllers**. Put both controllers down. While wearing the headset, return from the Link dashboard to the running study scene. In **Quest camera preview**, check each virtual hand for tracking confidence and mesh state. If tracking stays inactive, check hands in the Quest home environment before reconnecting Link.
- If the RGB preview reports that Meta Link rejected startup, check that **Passthrough Camera API permissions** and **Passthrough over Link** are enabled in the PC Link app. Reconnect Link, restart Unity, then retry with the headset on and the study in focus. Check that **Live frames received** rises and that the image shows your hands before recording.

Meta references: [Unity camera setup](https://developers.meta.com/vr/documentation/unity/unity-pca-documentation/), [CameraViewer sample](https://developers.meta.com/vr/documentation/unity/unity-sample-camera-viewer/), [Link for app development](https://developers.meta.com/vr/documentation/unity/unity-link/).

## OBS and FFmpeg setup on Windows 10/11

1. Open OBS Studio and set a local recording destination outside Git. Set up the program scene to capture the intended Meta Quest 3 hand footage.
2. In OBS, open **Tools > WebSocket Server Settings**. Enable the WebSocket server on port `4455` and keep authentication enabled. To check for a listener, run `Get-NetTCPConnection -LocalPort 4455 -State Listen` in PowerShell. If another program owns the port, choose a free port in OBS and use that port in Unity.
3. In Unity, open **Tools > MotionMind > Memorability Study Operator** and select **Run Memorability Study**. Use **Open OBS Studio** if needed. Unity automatically connects in Play mode at `ws://127.0.0.1:4455` by default. Under **Advanced Settings**, enter the matching password and select **Save OBS Settings**. Windows Credential Manager stores the password for that endpoint. **Clear Saved OBS Password** removes it.
4. Make a short nonparticipant sample with **Start Test Recording** and **Stop Test Recording**. Open **Preview Test Recording**. Confirm the actual hand footage in the clip, then choose **Confirm I saw the intended hand footage**. An OBS connection or detected source alone does not verify the footage.
5. If you use the legacy in-app MKV preparation, install a Windows FFmpeg build and select `ffmpeg.exe` in **Advanced Settings**, or add its folder to Windows `PATH` and restart Unity. Check PATH with `ffmpeg -version`.
6. Run `MemorabilityStudyChecks.Run` in Unity and look for `MOTIONMIND_MEMORABILITY_CHECKS_OK` before a measured session.

### OBS pilot checks

- With OBS closed, confirm **OBS Not Running**. Start OBS with its WebSocket server disabled and check the port/server guidance. Enable the server and verify automatic connection. Check that a wrong password gives **Authentication Failed** and pauses retries. Save the correct password, restart Unity, and check auto-connect. Clear the saved password and check that the next connection requires it.
- Start a recording directly from OBS. Verify Unity cannot stop it, then stop it in OBS. Advance a pilot session to reinforcement and confirm that Unity requests a new recording as soon as reinforcement begins. Wait at least five seconds without moving; the recording should remain active. Perform short, slow, finger-only and two-handed gestures, then select **Stop & Save**. Verify that playback includes the start and end, and that the filename and `recordings.csv` match the trial and attempt. If OBS was not ready when reinforcement began, use **Start Recording** before the gesture.
- Verify that a completed recording does not restart on the same trial, and **Record Another Attempt** allows another clip. To test manual capture, use **F11** to start and **F12** to stop and save with the operator window focused. Customized shortcuts are shown on the buttons. Motion-triggered start and quiet-time stop remain available for UD gesture creation during training.
- Interrupt the WebSocket mid-take and restore it. Confirm Unity reconnects, keeps the trial blocked, and preserves the attempt. If an active output cannot be attributed to the study, inspect it in OBS and stop it there if appropriate. Check the original OBS output, then flag the attempt or record another. An interrupted attempt with no verified copy must never appear saved.
- Verify that Unity remains interactive during retries and saves and that Quest tracking remains responsive. Switch the OBS program scene and check that Unity asks for a new footage review.

### Six-block storage check

Start a pilot with a new participant ID. Use **Open participant recordings** under **Session details and files** to check the six recording folders. During reinforcement, use **Open Gesture Folder** to verify that the folder name matches the cue. Save a clip and verify its phase and attempt in the filename and its path in the current block's `recordings.csv`. Repeat in an `-LLM` block and use its locally saved clips for manual upload.

## Legacy assisted-session validation

These steps apply to the earlier three-block workflow with an in-app assistance panel.

1. Start a pilot assisted session with approved external processing selected. Verify OBS is connected and the test footage has been reviewed. In Quest, confirm the requested cue is readable and the study objects are stable.
2. Start recording, perform a sample gesture, then **Stop & Save**. Confirm the current attempt is marked saved. Optionally record a second attempt and choose the intended saved attempt in the assistance panel.
3. Record the human recall evaluation. Click **Prepare Video for ChatGPT**. Confirm an MP4 appears in the session's `UploadReady` folder, the original is still present in `Recordings`, and the upload filename contains no target or participant information. For MKV, verify FFmpeg remux succeeds. For MP4, verify the copy succeeds without FFmpeg.
4. Open and watch the entire prepared video. Confirm it shows no target label, correct action, object animation, or identifying detail. Click **Confirm video reviewed and suitable for upload**; check `manual-llm-events.csv` for `video_review_confirmed` with a UTC time.
5. Copy the standardized prompt, open ChatGPT, manually upload the reviewed MP4, and submit the prompt. Click **Manual analysis started** when beginning the manual browser work, and **ChatGPT result available** when the result is visible.
6. Select the predicted ID or Uncertain, set confidence and model label, optionally paste the exact response, and record the prediction. Check that no headset feedback or object action occurs yet.
7. Click **Show Recognized Gesture**. Confirm the participant sees the *predicted* label inside Quest. Hide and show it again, then either apply the predicted action or record no object response. Confirm the executed animation matches the selected prediction, even when it differs from the requested cue. Advance only after the animation finishes.
8. Repeat with an Uncertain result, an unavailable/skip reason, a corrected entry after showing feedback, a missing recording, and a canceled preparation. Confirm the earlier trial's files and log rows do not change when the next trial begins.
9. Run a baseline pilot recall. Confirm no manual LLM panel or participant AI feedback appears.

`manual-llm-events.csv`, `recordings.csv`, and `woz-events.csv` should retain matching session, trial, and recording identifiers. Manual analysis timing includes upload, browser interaction, and researcher entry; it is not server inference time.

## Current readiness

The six-block protocol, recording controls, storage layout, manual assistance code,
and animation corrections are implemented. The Quest camera and visible hands have
been reported working by the researcher. A complete Windows/Quest/OBS run and Unity
checks have not been recorded in this repository. The 44 ED/XD tutorial videos
are bundled with the project. In a headset pilot, confirm playback for both sources
and verify that each demonstrated action carries into reinforcement. Confirm the
scoring rubric before coding measured sessions.
