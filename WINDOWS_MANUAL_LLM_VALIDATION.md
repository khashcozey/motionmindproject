# Windows 10/11 manual LLM study setup and validation

Use the project's Unity version (`ProjectSettings/ProjectVersion.txt`) on the Windows research PC. Keep research storage outside the Git checkout. The researcher initiates every ChatGPT upload manually.

## FFmpeg and OBS setup

1. Install a Windows build of FFmpeg from the official FFmpeg download page. Either add the folder containing `ffmpeg.exe` to the Windows user/system `PATH` and restart Unity, or choose the executable under **OBS connection and storage → Select ffmpeg.exe** in the researcher window. MKV recordings need FFmpeg for an MP4 stream copy. MP4 recordings are copied without FFmpeg.
2. In PowerShell, run `ffmpeg -version` if using PATH. If that command fails, use the executable picker. Paths containing spaces and recordings on another drive are supported.
3. Configure OBS WebSocket v5, a local recording destination, and the physical gesture camera. Set a recording format and codecs that were tested with ChatGPT. Do a short nonparticipant recording first; verify OBS can stop and finalize it.
4. Run **MemorabilityStudyChecks.Run** in Unity's Editor test/check workflow before a measured session. Check the Console for `MOTIONMIND_MEMORABILITY_CHECKS_OK`.

## Dry run with pilot data

1. Start a pilot assisted session with approved external processing selected. Connect OBS in the researcher window. In Quest, confirm the requested cue is readable and the study objects are stable.
2. Start recording, perform a sample gesture, then **Stop & Save**. Confirm the current attempt is marked saved. Optionally record a second attempt and choose the intended saved attempt in the assistance panel.
3. Record the human recall evaluation. Click **Prepare Video for ChatGPT**. Confirm an MP4 appears in the session's `UploadReady` folder, the original is still present in `Recordings`, and the upload filename contains no target or participant information. For MKV, verify FFmpeg remux succeeds. For MP4, verify the copy succeeds without FFmpeg.
4. Open and watch the entire prepared video. Confirm it shows no target label, correct action, object animation, or identifying detail. Click **Confirm video reviewed and suitable for upload**; check `manual-llm-events.csv` for `video_review_confirmed` with a UTC time.
5. Copy the standardized prompt, open ChatGPT, manually upload the reviewed MP4, and submit the prompt. Click **Manual analysis started** when beginning the manual browser work, and **ChatGPT result available** when the result is visible.
6. Select the predicted ID or Uncertain, set confidence and model label, optionally paste the exact response, and record the prediction. Check that no headset feedback or object action occurs yet.
7. Click **Show Recognized Gesture**. Confirm the participant sees the *predicted* label inside Quest. Hide and show it again, then either apply the predicted action or record no object response. Confirm the executed animation matches the selected prediction, even when it differs from the requested cue. Advance only after the animation finishes.
8. Repeat with an Uncertain result, an unavailable/skip reason, a corrected entry after showing feedback, a missing recording, and a canceled preparation. Confirm the earlier trial's files and log rows do not change when the next trial begins.
9. Run a baseline pilot recall. Confirm no manual LLM panel or participant AI feedback appears.

`manual-llm-events.csv`, `recordings.csv`, and `woz-events.csv` should retain matching session, trial, and recording identifiers. Manual analysis timing includes upload, browser interaction, and researcher entry; it is not server inference time.
