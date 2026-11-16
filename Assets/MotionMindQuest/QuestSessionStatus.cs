using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

public class QuestSessionStatus : MonoBehaviour
{
    public bool requiresHeadset;
    public bool requiresPassthrough;

    void Awake()
    {
        if (!requiresHeadset || Camera.main == null) return;
        // Derived scenes retain canvases referencing the disabled HoloLens camera.
        // Bind them to the actual stereo camera, including previously generated scenes.
        foreach (var canvas in FindObjectsOfType<Canvas>(true))
            if (canvas.renderMode != RenderMode.ScreenSpaceOverlay)
                canvas.worldCamera = Camera.main;
    }

    IEnumerator Start()
    {
        if (!requiresHeadset) {
            Debug.Log("MotionMind desktop preview. Click Game view; choose order with 1/2/3, then use arrow keys.");
            yield break;
        }
        yield return new WaitForSecondsRealtime(0.5f);
        AnchorStudyStimuli(Camera.main);
        yield return new WaitForSecondsRealtime(2.5f);
        var displays = new List<XRDisplaySubsystem>();
        SubsystemManager.GetSubsystems(displays);
        if (!displays.Exists(display => display.running))
            Debug.LogError("MotionMind: no active headset display. Connect Quest Link and restart Play mode.");
        if (requiresPassthrough && !OVRManager.IsInsightPassthroughSupported())
            Debug.LogError("MotionMind: passthrough unavailable. Enable developer runtime features and passthrough over Link in the Meta PC app before participant use.");
        else if (requiresPassthrough && !OVRManager.IsInsightPassthroughInitialized())
            Debug.LogError("MotionMind: passthrough has not initialized. Check the Meta Link developer toggles and the Console before participant use.");
        Debug.Log("MotionMind uses host keyboard WoZ controls. HoloLens eye-gaze recording is disabled in this scene.");
    }

    public static void AnchorStudyStimuli(Camera camera)
    {
        if (camera == null) return;
        var cylinder = GameObject.Find("Cylinder");
        var cube = GameObject.Find("Cube");
        var sphere = GameObject.Find("Sphere");
        if (cylinder == null || cube == null || sphere == null) return;
        var group = cylinder.transform.parent;
        // Detach the shared container, not animated children: local animation
        // coordinates, relative spacing, and inherited scale stay intact.
        // The manipulation sandbox already has a world-space container.
        if (group == null || !group.IsChildOf(camera.transform)
            || !cube.transform.IsChildOf(group) || !sphere.transform.IsChildOf(group)) return;
        group.SetParent(null, true);
        Debug.Log("MotionMind: study stimuli anchored in world space; task cues remain view-relative.");
    }
}
