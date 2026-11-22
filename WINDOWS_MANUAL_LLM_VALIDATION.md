# Windows 10/11 manual LLM study setup and validation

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
- Start a recording directly from OBS. Verify Unity cannot stop it. Stop it in OBS, then start a pilot trial from Unity. Leave **Record automatically when hands move** enabled. Set down the controllers and wait for **Armed. Waiting for hand movement.** Perform one gesture and hold still. Unity requests the OBS start when it detects tracked hand motion and stops and saves after about 1.25 seconds without detected motion. Verify that playback includes the start and end, and that the filename and `recordings.csv` match the trial and attempt. Check short, slow, finger-only and two-handed gestures. OBS startup takes time, so use manual start before a gesture if timing checks show its first frames are missing.
- Verify that still hands leave OBS idle, a completed recording does not restart on the same trial, and a new trial or **Record Another Attempt** re-arms capture. To test manual capture, turn automatic recording off and use **F11** to start and **F12** to stop and save with the operator window focused. Customized shortcuts are shown on the buttons.
- Interrupt the WebSocket mid-take and restore it. Confirm Unity reconnects, keeps the trial blocked, and preserves the attempt. If an active output cannot be attributed to the study, inspect it in OBS and stop it there if appropriate. Check the original OBS output, then flag the attempt or record another. An interrupted attempt with no verified copy must never appear saved.
- Verify that Unity remains interactive during retries and saves and that Quest tracking remains responsive. Switch the OBS program scene and check that Unity asks for a new footage review.

### Six-block storage check

Start a pilot with a new participant ID. Use **Open participant recordings** under **Session details and files** to check the six block folders. In any trial, use **Open Gesture Folder** to verify that the folder name matches the cue. Save a clip and verify its phase and attempt in the filename and its path in the session's `recordings.csv`. Repeat in an `-LLM` block and use its locally saved clips for manual upload.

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
