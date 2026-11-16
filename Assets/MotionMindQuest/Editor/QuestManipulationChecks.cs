using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace MotionMind.Editor
{
    public static class QuestManipulationChecks
    {
        static int assertions;
        static void Check(bool condition, string message)
        {
            assertions++;
            if (!condition) throw new InvalidOperationException(message);
        }
        static QuestObjectManipulation.GripPose Pose(Vector3 position, bool gripping, bool hand = false)
        {
            return new QuestObjectManipulation.GripPose {
                valid = true, gripping = gripping, hand = hand, rayValid = true,
                position = position, rotation = Quaternion.identity,
                rayOrigin = position, rayDirection = Vector3.forward
            };
        }

        public static void Run()
        {
            assertions = 0;
            QuestProjectSetup.OpenManipulationScene();
            var sceneAdapter = UnityEngine.Object.FindObjectOfType<QuestObjectManipulation>();
            Check(sceneAdapter != null && sceneAdapter.targets.Length == 4, "Four manipulable stimuli required.");
            Check(sceneAdapter.leftHand != null && sceneAdapter.rightHand != null && sceneAdapter.rig != null,
                "Both hand sources and Quest rig must be wired.");
            Check(sceneAdapter.rig.GetComponentsInChildren<OVRControllerHelper>(true).Length == 2,
                "Both controller models must be present.");
            for (int side = 0; side < 2; side++) {
                var serialized = new SerializedObject(side == 0 ? sceneAdapter.leftHand : sceneAdapter.rightHand);
                Check(serialized.FindProperty("HandType").intValue == side, "Left/right hand types must be distinct.");
                Check(serialized.FindProperty("_pointerPoseRoot").objectReferenceValue == sceneAdapter.rig.trackingSpace,
                    "Hand pointer poses must use the rig's tracking-space transform.");
                var hand = side == 0 ? sceneAdapter.leftHand : sceneAdapter.rightHand;
                var skeleton = new SerializedObject(hand.GetComponent<OVRSkeleton>());
                bool xr = OVRRuntimeSettings.Instance.HandSkeletonVersion == OVRHandSkeletonVersion.OpenXR;
                int expected = (int)(xr ? (side == 0 ? OVRSkeleton.SkeletonType.XRHandLeft : OVRSkeleton.SkeletonType.XRHandRight)
                    : (side == 0 ? OVRSkeleton.SkeletonType.HandLeft : OVRSkeleton.SkeletonType.HandRight));
                Check(skeleton.FindProperty("_skeletonType").intValue == expected,
                    "Skeleton side and version must match the OVRHand data provider.");
                Check(new SerializedObject(hand.GetComponent<OVRMesh>()).FindProperty("_meshType").intValue == side,
                    "Mesh side must match the OVRHand data provider.");
            }
            foreach (var target in sceneAdapter.targets) {
                Check(target.parent == sceneAdapter.transform && target.GetComponent<Collider>() != null,
                    "Stimulus must have a collider and world-space parent.");
                Check(target.GetComponent<Animator>() == null || !target.GetComponent<Animator>().enabled,
                    "Animation must not overwrite direct manipulation.");
            }
            Check(UnityEngine.Object.FindObjectsOfType<changeReferent>(true).All(component => !component.enabled),
                "Free manipulation must not advance study trials.");
            QuestProjectSetup.OpenLinkScene();
            Check(UnityEngine.Object.FindObjectsOfType<OVRHand>().Length == 2,
                "The actual Quest study must provide both optical hand sources.");
            Check(UnityEngine.Object.FindObjectOfType<Initialization>() != null
                && UnityEngine.Object.FindObjectsOfType<changeReferent>().Length > 0,
                "Actual study trial logic must stay enabled.");
            Check(UnityEngine.Object.FindObjectOfType<QuestObjectManipulation>() == null,
                "Free manipulation must not override the participant study.");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject("Synthetic manipulation checks");
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.SetParent(root.transform, false);
            cube.transform.localScale = Vector3.one * 0.2f;
            var adapter = root.AddComponent<QuestObjectManipulation>();
            adapter.targets = new[] { cube.transform };
            adapter.InitializeObjects();
            Physics.SyncTransforms();
            var invalid = default(QuestObjectManipulation.GripPose);

            // Far pointer selection, translation, rotation, and release.
            var left = Pose(new Vector3(0, 0, -0.5f), false);
            adapter.ProcessInputs(left, invalid);
            left.gripping = true;
            adapter.ProcessInputs(left, invalid);
            left.position += Vector3.right * 0.25f;
            left.rayOrigin = left.position;
            adapter.ProcessInputs(left, invalid);
            Check(Vector3.Distance(cube.transform.position, Vector3.right * 0.25f) < 0.001f,
                "Far-grab translation must follow the controller.");
            left.rotation = Quaternion.Euler(0, 90, 0);
            adapter.ProcessInputs(left, invalid);
            Check(Quaternion.Angle(cube.transform.rotation, left.rotation) < 0.01f,
                "One-hand rotation must follow the grip.");
            var releasedPosition = cube.transform.position;
            left.gripping = false;
            adapter.ProcessInputs(left, invalid);
            left.position += Vector3.one;
            adapter.ProcessInputs(left, invalid);
            Check(Vector3.Distance(cube.transform.position, releasedPosition) < 0.001f,
                "Released objects must stay in place.");

            adapter.ResetObjects(); Physics.SyncTransforms();
            // Bare-hand near grabs and two-hand resizing.
            left = Pose(new Vector3(-0.12f, 0, 0), false, true);
            var right = Pose(new Vector3(0.12f, 0, 0), false, true);
            left.rayValid = right.rayValid = false;
            adapter.ProcessInputs(left, right);
            left.gripping = right.gripping = true;
            adapter.ProcessInputs(left, right);
            left.position *= 2; right.position *= 2;
            adapter.ProcessInputs(left, right);
            Check(Vector3.Distance(cube.transform.localScale, Vector3.one * 0.4f) < 0.001f,
                "Two-hand distance must resize the object.");
            left.position += Vector3.right; right.position += Vector3.right;
            adapter.ProcessInputs(left, right);
            Check(Vector3.Distance(cube.transform.position, Vector3.right) < 0.001f,
                "Two-hand midpoint must translate the object.");
            left.position = new Vector3(1, -0.24f, 0); right.position = new Vector3(1, 0.24f, 0);
            left.rotation = right.rotation = Quaternion.Euler(0, 0, 90);
            adapter.ProcessInputs(left, right);
            Check(Quaternion.Angle(cube.transform.rotation, Quaternion.Euler(0, 0, 90)) < 0.01f,
                "Two-hand frame rotation must rotate the object.");
            left.position = new Vector3(1, -5, 0); right.position = new Vector3(1, 5, 0);
            adapter.ProcessInputs(left, right);
            Check(Vector3.Distance(cube.transform.localScale, Vector3.one * 0.6f) < 0.001f,
                "Two-hand resizing must respect its upper bound.");
            left.position = right.position = Vector3.right;
            adapter.ProcessInputs(left, right);
            Check(Vector3.Distance(cube.transform.localScale, Vector3.one * 0.04f) < 0.001f,
                "Coincident grips must respect the lower size bound.");
            Check(!float.IsNaN(cube.transform.rotation.w) && !float.IsNaN(cube.transform.position.x),
                "Coincident grips must not produce invalid transforms.");
            var beforeLoss = cube.transform.position;
            adapter.ProcessInputs(invalid, right);
            Check(Vector3.Distance(cube.transform.position, beforeLoss) < 0.001f,
                "Losing one tracked hand must not snap the object.");
            right.position += Vector3.up * 0.2f;
            adapter.ProcessInputs(invalid, right);
            Check(Vector3.Distance(cube.transform.position, beforeLoss + Vector3.up * 0.2f) < 0.001f,
                "Remaining hand must continue one-hand manipulation.");
            adapter.ProcessInputs(invalid, invalid);
            var afterLoss = cube.transform.position;
            right.position += Vector3.one;
            adapter.ProcessInputs(invalid, right);
            Check(Vector3.Distance(cube.transform.position, afterLoss) < 0.001f,
                "Tracking recovery while pinching must await release before grabbing again.");
            adapter.ResetObjects(); Physics.SyncTransforms();
            Check(Vector3.Distance(cube.transform.localScale, Vector3.one * 0.2f) < 0.001f,
                "Reset must restore original scale.");
            cube.GetComponent<Renderer>().enabled = false;
            left = Pose(new Vector3(0, 0, -0.5f), false);
            adapter.ProcessInputs(left, invalid);
            left.gripping = true; adapter.ProcessInputs(left, invalid);
            left.position += Vector3.right; adapter.ProcessInputs(left, invalid);
            Check(cube.transform.position.sqrMagnitude < 0.001f, "Hidden stimuli must not be grabbable.");
            UnityEngine.Object.DestroyImmediate(root);
            File.WriteAllText("../manipulation-checks.json", "{\"passed\":true,\"assertions\":" + assertions
                + ",\"physicalHandControllerTested\":false}");
            Debug.Log("MOTIONMIND_MANIPULATION_CHECKS_OK: " + assertions + " assertions.");
        }
    }
}
