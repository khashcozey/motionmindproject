using System;
using System.Collections;
using UnityEngine;
using UnityEngine.XR;

// Direct manipulation only. Does not advance trials or record tracking data.
public class QuestObjectManipulation : MonoBehaviour
{
    public OVRCameraRig rig;
    public OVRHand leftHand;
    public OVRHand rightHand;
    public Transform[] targets;
    public float nearGrabDistance = 0.12f;
    public float rayDistance = 4f;
    public int ResetCount { get; private set; }
    public bool WaitingForHeadTracking { get; private set; } = true;
    public string HeldObject(int side) { return held[side] == null ? "None" : held[side].name; }

    public struct GripPose
    {
        public bool valid, gripping, hand, rayValid;
        public Vector3 position, rayOrigin;
        public Quaternion rotation;
        public Vector3 rayDirection;
    }

    readonly Transform[] held = new Transform[2];
    readonly Vector3[] offsets = new Vector3[2];
    readonly Quaternion[] rotations = new Quaternion[2];
    readonly bool[] armed = new bool[2];
    readonly bool[] previousHand = new bool[2];
    readonly LineRenderer[] rays = new LineRenderer[2];
    GripPose[] poses = new GripPose[2];
    Vector3[] initialPositions, initialScales;
    Quaternion[] initialRotations;
    Transform twoHandTarget;
    Vector3 twoHandOffset, twoHandScale;
    Quaternion twoHandRotation, twoHandFrame;
    float twoHandDistance;
    Material rayMaterial;

    void Awake() { InitializeObjects(); }
    IEnumerator Start()
    {
        // Link can take several seconds to supply a head pose. Placing objects
        // after a fixed half-second anchors them at an untracked camera origin.
        while (rig != null && !TryGetTrackedHeadPose(out _, out _)) yield return null;
        // Let the camera rig apply the newly available pose before placement.
        yield return null;
        ResetObjects();
        WaitingForHeadTracking = false;
        Debug.Log("MotionMind: direct-interaction objects placed in front of the tracked headset.");
    }

    static bool TryGetTrackedHeadPose(out Vector3 position, out Quaternion rotation)
    {
        position = Vector3.zero;
        rotation = Quaternion.identity;
        var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        return head.isValid
            && head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked
            && head.TryGetFeatureValue(CommonUsages.devicePosition, out position)
            && head.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation);
    }

    public void InitializeObjects()
    {
        if (initialPositions != null) return;
        if (targets == null) targets = new Transform[0];
        initialPositions = new Vector3[targets.Length];
        initialRotations = new Quaternion[targets.Length];
        initialScales = new Vector3[targets.Length];
        for (int index = 0; index < targets.Length; index++) {
            initialPositions[index] = targets[index].localPosition;
            initialRotations[index] = targets[index].localRotation;
            initialScales[index] = targets[index].localScale;
        }
    }

    void LateUpdate()
    {
        if (rig == null || WaitingForHeadTracking) return;
        // Keep reset independent of Meta's virtual button/hand mappings.
        if (Input.GetKeyDown(KeyCode.R)) ResetObjects();
        Physics.SyncTransforms();
        ProcessInputs(ReadPose(0), ReadPose(1));
        UpdateRay(0); UpdateRay(1);
    }

    GripPose ReadPose(int side)
    {
        var hand = side == 0 ? leftHand : rightHand;
        var controller = side == 0 ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
        var anchor = side == 0 ? rig.leftControllerAnchor : rig.rightControllerAnchor;
        // Connected/last-active Touch devices can remain reported after being put down.
        // Prefer actual confident optical hand data rather than that cached device flag.
        if (hand != null && hand.IsDataValid && hand.IsTracked
            && hand.HandConfidence == OVRHand.TrackingConfidence.High && !hand.IsSystemGestureInProgress) {
            var pointer = hand.PointerPose;
            var position = hand.transform.position;
            var skeleton = hand.GetComponent<OVRSkeleton>();
            if (skeleton != null && skeleton.IsDataValid && skeleton.Bones != null)
                foreach (var bone in skeleton.Bones)
                    if (bone.Id == OVRSkeleton.BoneId.Hand_IndexTip || bone.Id == OVRSkeleton.BoneId.XRHand_IndexTip)
                        { position = bone.Transform.position; break; }
            return new GripPose {
                valid = true, hand = true,
                gripping = hand.GetFingerIsPinching(OVRHand.HandFinger.Index),
                position = position, rotation = hand.transform.rotation,
                rayValid = hand.IsPointerPoseValid && pointer != null,
                rayOrigin = pointer == null ? position : pointer.position,
                rayDirection = pointer == null ? hand.transform.forward : pointer.forward
            };
        }
        bool valid = anchor != null && OVRInput.IsControllerConnected(controller)
            && OVRInput.GetControllerPositionTracked(controller) && OVRInput.GetControllerOrientationTracked(controller);
        return new GripPose {
            valid = valid, hand = false, rayValid = valid,
            gripping = valid && OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, controller) > 0.55f,
            position = anchor == null ? Vector3.zero : anchor.position,
            rotation = anchor == null ? Quaternion.identity : anchor.rotation,
            rayOrigin = anchor == null ? Vector3.zero : anchor.position,
            rayDirection = anchor == null ? Vector3.forward : anchor.forward
        };
    }

    public void ProcessInputs(GripPose left, GripPose right)
    {
        InitializeObjects();
        poses[0] = left; poses[1] = right;
        for (int side = 0; side < 2; side++) {
            var pose = poses[side];
            if (!pose.valid || !pose.gripping || (held[side] != null && previousHand[side] != pose.hand)) {
                Release(side);
                armed[side] = pose.valid && !pose.gripping;
            }
            else if (held[side] == null && armed[side]) {
                armed[side] = false;
                var target = FindTarget(pose);
                if (target != null) { held[side] = target; Rebase(side); }
            }
            previousHand[side] = pose.hand;
        }
        if (held[0] != null && held[0] == held[1]) {
            var target = held[0];
            var center = (left.position + right.position) * 0.5f;
            var frame = GripFrame(left, right);
            var distance = Vector3.Distance(left.position, right.position);
            if (twoHandTarget != target) {
                twoHandTarget = target;
                twoHandFrame = frame;
                twoHandDistance = Mathf.Max(distance, 0.02f);
                twoHandOffset = target.position - center;
                twoHandRotation = target.rotation;
                twoHandScale = target.localScale;
            }
            float factor = Mathf.Clamp(distance / twoHandDistance, 0.2f, 3f);
            var delta = frame * Quaternion.Inverse(twoHandFrame);
            target.position = center + delta * twoHandOffset * factor;
            target.rotation = delta * twoHandRotation;
            target.localScale = twoHandScale * factor;
        }
        else {
            twoHandTarget = null;
            for (int side = 0; side < 2; side++)
                if (held[side] != null) {
                    held[side].position = poses[side].position + poses[side].rotation * offsets[side];
                    held[side].rotation = poses[side].rotation * rotations[side];
                }
        }
    }

    static Quaternion GripFrame(GripPose left, GripPose right)
    {
        var direction = right.position - left.position;
        if (direction.sqrMagnitude < 0.000001f) return left.rotation;
        direction.Normalize();
        var up = Vector3.ProjectOnPlane(left.rotation * Vector3.up + right.rotation * Vector3.up, direction);
        if (up.sqrMagnitude < 0.000001f)
            up = Vector3.ProjectOnPlane(Mathf.Abs(direction.y) < 0.9f ? Vector3.up : Vector3.forward, direction);
        return Quaternion.LookRotation(direction, up.normalized);
    }

    Transform FindTarget(GripPose pose)
    {
        Transform nearest = null;
        float best = nearGrabDistance;
        foreach (var target in targets) {
            if (!CanGrab(target)) continue;
            var collider = target.GetComponent<Collider>();
            float distance = Vector3.Distance(pose.position, collider.ClosestPoint(pose.position));
            if (distance <= best) { nearest = target; best = distance; }
        }
        if (nearest != null || !pose.rayValid) return nearest;
        best = rayDistance;
        var ray = new Ray(pose.rayOrigin, pose.rayDirection);
        foreach (var target in targets) {
            if (!CanGrab(target)) continue;
            RaycastHit hit;
            if (target.GetComponent<Collider>().Raycast(ray, out hit, best)) {
                nearest = target; best = hit.distance;
            }
        }
        return nearest;
    }

    static bool CanGrab(Transform target)
    {
        if (target == null || !target.gameObject.activeInHierarchy) return false;
        var collider = target.GetComponent<Collider>();
        var renderer = target.GetComponent<Renderer>();
        return collider != null && collider.enabled && renderer != null && renderer.enabled;
    }

    void Rebase(int side)
    {
        var inverse = Quaternion.Inverse(poses[side].rotation);
        offsets[side] = inverse * (held[side].position - poses[side].position);
        rotations[side] = inverse * held[side].rotation;
    }

    void Release(int side)
    {
        var target = held[side];
        held[side] = null;
        if (target != null && held[1 - side] == target) Rebase(1 - side);
        twoHandTarget = null;
    }

    public void ResetObjects()
    {
        ResetCount++;
        InitializeObjects();
        held[0] = held[1] = twoHandTarget = null;
        armed[0] = armed[1] = false;
        if (rig != null && TryGetTrackedHeadPose(out var headPosition, out var headRotation)) {
            // OpenXR can apply the head pose for rendering without updating the
            // camera transform yet. Use the tracked pose in the rig's space so
            // the floor-origin camera cannot place objects down at the feet.
            var trackingSpace = rig.trackingSpace != null ? rig.trackingSpace : rig.transform;
            transform.position = trackingSpace.TransformPoint(headPosition);
            transform.rotation = Quaternion.Euler(0, (trackingSpace.rotation * headRotation).eulerAngles.y, 0);
        }
        else if (Camera.main != null) {
            transform.position = Camera.main.transform.position;
            transform.rotation = Quaternion.Euler(0, Camera.main.transform.eulerAngles.y, 0);
        }
        for (int index = 0; index < targets.Length; index++) {
            targets[index].localPosition = initialPositions[index];
            targets[index].localRotation = initialRotations[index];
            targets[index].localScale = initialScales[index];
            targets[index].GetComponent<Renderer>().enabled = true;
        }
    }

    void UpdateRay(int side)
    {
        if (rays[side] == null) {
            if (rayMaterial == null) rayMaterial = new Material(Shader.Find("Sprites/Default"));
            var rayObject = new GameObject(side == 0 ? "Left grab ray" : "Right grab ray");
            rayObject.transform.SetParent(transform, false);
            rays[side] = rayObject.AddComponent<LineRenderer>();
            rays[side].sharedMaterial = rayMaterial;
            rays[side].positionCount = 2;
            rays[side].startWidth = rays[side].endWidth = 0.003f;
            rays[side].useWorldSpace = true;
        }
        var pose = poses[side];
        var line = rays[side];
        line.enabled = pose.valid && pose.rayValid;
        if (!line.enabled) return;
        var target = held[side] == null ? FindTarget(pose) : held[side];
        line.startColor = line.endColor = target == null ? Color.cyan : (held[side] == null ? Color.yellow : Color.green);
        line.SetPosition(0, pose.rayOrigin);
        line.SetPosition(1, target == null ? pose.rayOrigin + pose.rayDirection.normalized * rayDistance : target.position);
    }

    void OnDestroy() { if (rayMaterial != null) Destroy(rayMaterial); }
}
