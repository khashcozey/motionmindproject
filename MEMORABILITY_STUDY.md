# Gesture memorability study on Quest 3

This implementation adds a separate researcher-controlled study scene on the
`optimization` branch. The working direct-interaction practice scene remains available.

The paper is **Recall This Gesture? Investigating Gesture Memorability in Extended
Reality**, DOI [10.1109/TVCG.2026.3678203](https://doi.org/10.1109/TVCG.2026.3678203).
Section IV describes Wizard of Oz control: the participant performs a gesture and
the researcher triggers the object's response. Pinch/grip recognition in the practice
scene is not used to judge or execute measured gestures.

## What is implemented

- Three gesture sources: ED (elicitation-defined), UD (user-defined), XD (expert-defined).
- Groups 1–3 start with the regular blocks. Groups 4–6 start with the LLM blocks.
  Each group uses the same source order for both sets of blocks.
- For every referent, training/creation immediately followed by reinforcement of
  that same referent. Repeat for all 22 referents in the block.
- A 300-second drawing interval, a PC alarm when it expires, instructions to be read
  aloud, and 22 recall trials per block. The six blocks total 396 opportunities.
- Assigned tutorial playback during ED/XD training. UD training asks the participant
  to create a gesture. Tutorials cannot be shown through the operator controls in recall.
- Separate researcher commands for response animation, no gesture attempt, and next cue.
- Session-specific participant records, saved random orders, event timing, external
  recording references, notes/synchronization markers, and blank recall coding sheets.
- Pause/resume and abort. Losing head tracking during a trial pauses the session.
  Drawing time is real elapsed time and continues during operator pauses.

## What is still needed before claiming a reproduction

The original tutorial videos and gesture definitions are not in either supplied repo.
Use the [publisher page](https://ieeexplore.ieee.org/document/11457803/) to look for
supplementary/multimedia attachments. The paper identifies Appendix D as containing
gesture-set information. If the videos are not included, request the 22 ED and
22 XD tutorials, gesture definitions, original instructions, and coding rubric from
Prof. Ortega or corresponding author Zahra Borhani. The author's paper copy is at
[NUILab](https://nuilab.org/pubs/10.1109_TVCG.2026.3678203.pdf).

Two implementation choices remain to be checked against those original materials:

1. This app uses independent seeded Fisher–Yates orders for learning and recall.
   The paper specifies block counterbalancing but does not fully specify within-block
   orders. Every actual order is saved in the session metadata.
2. Tutorials are presented on a video panel inside the headset, including their audio.
   Confirm the original tutorial presentation location and instructions. The participant
   instructions in this version are a paraphrased implementation, not the original script.

Hardware is also an adaptation: Quest 3 video passthrough replaces HoloLens 2 optical
see-through. The measured scene retains the supplied source scene's camera-relative
stimulus hierarchy, original object layout, clips, and controllers; it does not apply
the practice scene's near-grab layout or its world-space reparenting. Confirm stimulus
distance, angular size, visibility, and comfort in a headset pilot. This scene has no
eye-gaze recording or automatic correctness scoring. Optional semantic AI assistance is
researcher-triggered during assisted recall; see `instant_backend/README.md`.
An unnamed, time-zero callback was removed from `cubeSelect.anim` because Unity raised
an animation error when selecting the cube. Its animation curves and timing are unchanged.

All these choices are recorded in `session.json`. The code's material checks do not
establish that supplied clips match the published gestures, or replace a researcher
checking the complete procedure against the authors' materials.

## Prepare the gesture materials

Copy `StudyMaterials.example.json` outside the repository, alongside folders `ED`
and `XD`. Fill in its provenance and all 44 original gesture descriptions. Put the
correct clip at each listed path, or update the paths. IDs map to the supplied
project's prompts and are defined in `StudyReferents` in `MemorabilityProtocol.cs`.
Do not substitute generic pinch/grab gestures for original ED/XD definitions.

Measured-session setup rejects missing, duplicate, undescribed, or nonexistent video
entries. It also requires an external participant recording reference and the
300-second interval. Playback must finish before a training response can be recorded.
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
6. Start the external video/audio recording. Enter its recording identifier. Verify
   that the participant's full gestures, including both hands, can be coded later.
7. With the participant wearing the headset and tracking active, begin the session.
8. During ED/XD training, play the assigned tutorial. If no materials exist, only a
   pilot may use **PILOT ONLY: use tutorial placeholder** to test the flow. This is
   not gesture training and those sessions must not be treated as reproduction data.
9. After a gesture, use **Gesture performed → trigger object response** (Right arrow).
   During recall, use **No gesture attempt** when appropriate. Training and reinforcement
   require a performed gesture. After the response, choose **Next**
   (Up arrow). Always wait for the intended response animation before advancing.
10. After all training/reinforcement pairs, the participant removes the headset and
    draws their favourite animal. The operator sees the timer. The app prevents early
    entry into recall; it does not automatically begin trials when the alarm sounds.
11. Restore the headset, show/read recall instructions, resolve questions, and begin
    recall. Tutorials are unavailable in recall. Continue to the next block when done.
12. Preserve the session folder and its matching external recording. Stop and restart
    Play for a new participant. Use a new session rather than attempting to resume a
    crashed run; interruption/abort events distinguish incomplete records.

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
same researcher controls and save footage for manual LLM review.

The selected **Research Data Directory** contains a participant folder with `UD`, `XD`,
`ED`, `UD-LLM`, `XD-LLM` and `ED-LLM` subfolders. Each block contains a folder per
gesture named using the cue shown in Unity. For example,
`p002/UD-LLM/Roll yellow cube clockwise/` holds clips from each phase and any retries.
Use **Open Gesture Folder** for the current cue or **Open participant recordings**
under **Session details and files**. Unity saves the clips locally for manual upload.

Session records go to `Study Sessions/<participant>/Session_<unique-session-id>/`
under the same research directory. The default research directory is
`Application.persistentDataPath/MemorabilitySessions`.

- `session.json`: participant label, pilot flag, group, seed, actual learning/recall
  orders, recording reference, materials provenance/hash, versions, and adaptations.
- `events.csv`: fixed 13-column UTF-8 CSV with UTC timestamps and unscaled elapsed time,
  phase, source, block, referent, trial index, event, and notes. Quoted commas/newlines
  and computer locales do not change its column structure.
- `materials-manifest.json`: an exact copy of the supplied manifest when one is used;
  its raw file SHA-256 matches the hash in session metadata. Retain the media separately.
- `recordings.csv`: recording attempts and paths relative to the session directory.
- `recall-coding.csv`: 132 rows, one per block and referent, with blank scores and coder
  fields. The block label identifies the regular or LLM block.

Match event markers to the external video using the session/recording reference and
recorded synchronization notes. ED/XD recall must be compared with the participant's
learned interpretation in reinforcement; UD recall with their own created gesture.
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
  and **without** `-quit`: the actual scene/controller runs a 396-opportunity pilot,
  checks create-object visibility and on-disk event counts, then exits. It disables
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
