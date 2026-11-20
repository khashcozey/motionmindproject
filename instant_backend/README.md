# MotionMind Instant bridge

This PC-only service listens on loopback. It makes **no paid call** on startup or during tests. In assisted recall, the researcher can finish an unaided attempt and send ordered JPEGs to `chat-latest` in one click. The bridge reads the OpenAI response stream and returns the validated final result to Unity. Audio stays out of the request.

## Windows startup

1. Install Python 3.10 or newer. In PowerShell from this repository:

   ```powershell
   py -3 -m venv .venv
   .\.venv\Scripts\python -m pip install -r instant_backend\requirements.txt
   $env:OPENAI_API_KEY = "<key from your secure store>"
   .\.venv\Scripts\python -m uvicorn instant_backend.app:app --host 127.0.0.1 --port 8765
   ```

2. In another shell, check `http://127.0.0.1:8765/health`. `ready` must be true. A ready backend does **not** prove camera access or model entitlement. In Unity, press **Check backend readiness**.
3. Run offline tests without a key or paid calls: `.\.venv\Scripts\python -m pytest instant_backend/tests -q`.

The key stays in the PC process environment. Never paste it into Unity or a session record. The bridge rejects unknown input fields, overlarge images and bodies, nonchronological frames, and concurrent analyses. It allows one bounded retry for rate limits or transient transport/server errors, with 45-second API timeout. It never switches models. Keep the listener on loopback; this implementation has no authenticated LAN endpoint.

## Camera prerequisite

The project pins **Meta XR Core 209.0.0 and MRUK 209.0.0** in `Packages/manifest.json`; Unity Package Manager downloads their dependencies. Passthrough displayed in the headset is distinct from raw RGB frames. This bridge's Unity adapter uses MRUK's `PassthroughCameraAccess`, adds the component only when an assisted session starts, checks `IsPlaying`, and reads `GetTexture()` and `Timestamp`. The package installation and project camera capability are configured; live frame readback and throughput still require a headset test.

For the preferred PC/Link route, use Unity 6000.3.21f1, a current Quest 3 Horizon OS, and Meta Horizon Link v2.1 or later. Enable **Developer Runtime Features**, **Passthrough over Link**, and **Passthrough Camera API permissions** in the Link PC app; launch Quest Link inside the headset. In Unity, **Tools → MotionMind → Configure Quest Camera Access** enables the Meta project camera capability and the study rig's camera permission request. This configuration is already applied in the study scene. A native Android build additionally needs `horizonos.permission.HEADSET_CAMERA` and runtime approval. Start an assisted pilot and verify the operator's raw preview before a measured session. Ordinary passthrough visibility does not validate frame acquisition. This repository does not supply a separate Android capture sidecar.

The default capture is eight seconds at 8 samples/s, resized to 640×480 JPEG. The rolling buffer starts fresh at every state transition. Finish the attempt immediately after the gesture to preserve the relevant movement. Requests default to up to 20 frames including start and end. Set **Submitted frame cap** to 64 to send the full default buffer when it fits the 450 KB per-image, 5 MB raw-image, and 8 MB HTTP body limits. Validate hand detail, orientation, and capture gaps on the headset. A recorded JPG folder can be selected as an **OFFLINE TEST** provider with replay provenance.

## Researcher operation

For a camera-only hardware check, stop the current pilot and choose **Tools → MotionMind → Quest Camera Preview** (Ctrl+Shift+K). This starts the headset scene and opens a PC preview without creating participant records, saving camera images, or contacting the backend. Wear the headset with Quest Link active. Confirm that the preview actually shows the room and moving hands; advancing frame counters or a color-bar test pattern alone do not validate physical camera capture. Use **Start / retry camera preview** after changing Link settings. Close or stop the diagnostic before beginning a participant session.

1. Enter the pseudonym, pair ID, run ID, ordinal, assigned condition order, source block group and seed. Make separate linked runs for baseline and assisted. Confirm approved recording and external processing for assisted runs. Existing ED/UD/XD block procedure and baseline response button remain.
2. In assisted recall, watch the **raw camera preview** and frame count. Once the participant finishes, choose **Incomplete / ambiguous — analyze gesture** or **Incorrect — analyze gesture** to record the original response, freeze the clip, and start inference. **Correct** and **No gesture** record the unaided outcome without an API call.
3. Wait for a prediction or abstention. For a prediction, ask the participant whether the proposed action matches their intent. Click **Participant confirmed — apply prediction** or **Participant rejected prediction**. Both decisions are logged and the unaided evaluation remains available for scoring.
4. Record the trial outcome, then advance. If capture or inference fails, the researcher can freeze again, retry analysis of the saved clip, or finish the trial using the study controls. Pausing, changing trials, aborting, or losing tracking invalidates a pending result.

Session folders under `Application.persistentDataPath/MemorabilitySessions` remain outside Assets. `attempts/<opaque-id>/` holds numbered JPEGs and `clip.json` with host and available camera timestamps, hashes, dimensions, gaps, orientation marker and provenance. `ai-events-v1.jsonl` holds evaluator-only target alongside request and response audit data; it is **never** sent to the backend. The backend receives only opaque IDs, ordered JPEG data, relative times and the fixed 22-intent catalog. The backend response audit includes exact prompt/catalog, hash, usage, API model/response identifiers when returned, and retry count. `chat-latest` is a rolling alias; an exact underlying snapshot may not be exposed.

The default is semantic recognition with **no participant reference bank**. Camera images omit virtual study objects and task UI. The original scene does have target-dependent cube/sphere visibility for certain referents; it is not supplied as metadata or composited over the camera feed. This may still affect participant behavior and should be evaluated. The API provider's retention and processing terms govern uploaded images; no zero-retention claim is made here. Keep recordings and consent/approval procedures aligned with your study protocol.

## Opt-in repeatable evaluation

Make a private copy of `eval_set.example.json` with approved saved clip paths and evaluator-only targets. Run `python -m instant_backend.eval_replay private-eval-set.json private-eval-results.jsonl` only when you intend to make paid calls. The script generates fresh opaque request IDs and never sends evaluator targets or clip paths to OpenAI. Keep the set and results outside Git. Compare results across dates because `chat-latest` can change behind the alias.
