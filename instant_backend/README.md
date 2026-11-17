# MotionMind Instant bridge

This PC-only service listens on loopback. It makes **no paid call** on startup or during tests. A researcher click in assisted recall sends sampled JPEGs to `chat-latest` through the Responses API. No audio is captured or sent.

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

The checked-in project contains Meta XR Core 74.0.2 but **no MRUK** or `PassthroughCameraAccess` API. Passthrough displayed in the headset is distinct from raw RGB frames; a desktop screenshot or headset composited view cannot supply the latter. This bridge's Unity adapter looks for MRUK's `PassthroughCameraAccess`, adds the component to the study controller at runtime when present, checks `IsPlaying`, and reads `GetTexture()` and `Timestamp`. It fails visibly when absent. No camera hardware was available to validate frame readback or throughput here.

For the preferred PC/Link route, first verify Quest 3 Horizon OS at least v74, Meta Horizon Link at least v2.1, Unity 6000.3.21f1, and the compatible current Meta SDK/MRUK combination on the study PC. Meta documents MRUK v81 or later and its `PassthroughCameraAccess` component. Install MRUK and its compatible Meta dependencies through the Meta package workflow, then enable **OVR Manager → Enabled Passthrough Camera Access** in the study camera rig. Grant `horizonos.permission.HEADSET_CAMERA` in the headset's app permission flow. Enable Developer Runtime Features and Passthrough over Link in the Link PC app. Verify the raw preview in the operator window before a session. The installed SDK 74.0.2 does not itself expose this component. Do not treat ordinary passthrough visibility as a camera-access check. If the current compatible combination requires a headset build, test a dedicated capture installation and connection route before measured use; this repository does not supply or claim a validated sidecar.

The default capture is eight seconds at 8 samples/s, resized to 640×480 JPEG. The rolling buffer starts fresh at every state transition. Freeze immediately after the gesture; old movement beyond eight seconds is lost and warned about. Sampled request defaults to up to 20 frames including start and end, with a 450 KB/image and 5 MB raw-image cap (8 MB HTTP body cap). These settings need pilot validation for finger detail, full hand motion, orientation, and frame gaps on the actual headset. A recorded JPG folder can be selected in the operator as an **OFFLINE TEST** provider; its provenance is labeled as replay. Use no participant footage for API smoke testing without the approved procedure.

## Researcher operation

1. Enter the pseudonym, pair ID, run ID, ordinal, assigned condition order, source block group and seed. Make separate linked runs for baseline and assisted. Confirm approved recording and external processing for assisted runs. Existing ED/UD/XD block procedure and baseline response button remain.
2. In assisted recall, observe the unaided attempt and choose **incomplete**, **unsuccessful**, or **no attempt** before assistance. No correct response is animated by this observation.
3. Watch the **raw camera preview** and frame count. Click **Freeze and save preceding gesture attempt** after the movement. Play or scrub the replay; discard and re-record if incomplete.
4. Click **Ask AI: identify intent**. Wait or cancel. The result can predict one of 22 intents or abstain. Review evidence and limitations. **Apply predicted response** triggers only that predicted ID. Dismiss if inappropriate. This action does not advance or score the trial.
5. Record attempted or no-attempt trial outcome, then advance. Baseline recall uses its original response controls. Stopping Play, changing trials, aborting or losing tracking invalidates pending results.

Session folders under `Application.persistentDataPath/MemorabilitySessions` remain outside Assets. `attempts/<opaque-id>/` holds numbered JPEGs and `clip.json` with host and available camera timestamps, hashes, dimensions, gaps, orientation marker and provenance. `ai-events-v1.jsonl` holds evaluator-only target alongside request and response audit data; it is **never** sent to the backend. The backend receives only opaque IDs, ordered JPEG data, relative times and the fixed 22-intent catalog. The backend response audit includes exact prompt/catalog, hash, usage, API model/response identifiers when returned, and retry count. `chat-latest` is a rolling alias; an exact underlying snapshot may not be exposed.

The default is semantic recognition with **no participant reference bank**. Camera images omit virtual study objects and task UI. The original scene does have target-dependent cube/sphere visibility for certain referents; it is not supplied as metadata or composited over the camera feed. This may still affect participant behavior and should be evaluated. The API provider's retention and processing terms govern uploaded images; no zero-retention claim is made here. Keep recordings and consent/approval procedures aligned with your study protocol.

## Opt-in repeatable evaluation

Make a private copy of `eval_set.example.json` with approved saved clip paths and evaluator-only targets. Run `python -m instant_backend.eval_replay private-eval-set.json private-eval-results.jsonl` only when you intend to make paid calls. The script generates fresh opaque request IDs and never sends evaluator targets or clip paths to OpenAI. Keep the set and results outside Git. Compare results across dates because `chat-latest` can change behind the alias.
