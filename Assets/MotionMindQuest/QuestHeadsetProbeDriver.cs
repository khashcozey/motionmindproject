using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.XR;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Reports availability only; never records poses, gaze, camera images, or hand data.
public class QuestHeadsetProbeDriver : MonoBehaviour
{
#if UNITY_EDITOR
    IEnumerator Start()
    {
        yield return new WaitForSecondsRealtime(10);
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        var result = new ProbeResult {
            displayRunning = displays.Exists(display => display.running),
            headsetDeviceAvailable = InputDevices.GetDeviceAtXRNode(XRNode.Head).isValid,
            passthroughSupported = OVRManager.IsInsightPassthroughSupported(),
            passthroughInitialized = OVRManager.IsInsightPassthroughInitialized(),
            visualInspectionPerformed = false
        };
        string path = Path.Combine(Directory.GetParent(Application.dataPath).Parent.FullName, "headset-probe.json");
        File.WriteAllText(path, JsonUtility.ToJson(result, true));
        SessionState.SetBool("MotionMind.Probe.Pending", false);
        Debug.Log("MOTIONMIND_HEADSET_PROBE: " + JsonUtility.ToJson(result));
        if (Application.isBatchMode) EditorApplication.Exit(0);
        else EditorApplication.isPlaying = false;
    }

    [Serializable]
    class ProbeResult {
        public bool displayRunning;
        public bool headsetDeviceAvailable;
        public bool passthroughSupported;
        public bool passthroughInitialized;
        public bool visualInspectionPerformed;
    }
#endif
}
