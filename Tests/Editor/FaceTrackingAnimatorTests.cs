// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using Vinyl.FaceTracking;
using VRC.SDK3.Avatars.ScriptableObjects;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;

namespace Vinyl.Tests
{
    public class FaceTrackingAnimatorTests
    {
        [UnityTest]
        public IEnumerator ForwardsToLiveAnimatorAndPlayableAndRestoresControlledValues()
        {
            yield return new EnterPlayMode();
            string path = "Assets/VinylFaceTrackingTest-" + System.Guid.NewGuid().ToString("N") + ".controller";
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            AnimatorStateMachine stateMachine = controller.layers[0].stateMachine;
            stateMachine.defaultState = stateMachine.AddState("Idle");
            controller.AddParameter("Result", AnimatorControllerParameterType.Float);
            controller.AddParameter("Boolean", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Integer", AnimatorControllerParameterType.Int);
            controller.AddParameter("Trigger", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("Unrelated", AnimatorControllerParameterType.Float);
            controller.AddParameter("UserFaceTracking", AnimatorControllerParameterType.Bool);
            var root = new GameObject("Animator forwarding test");
            var child = new GameObject("Playable target");
            child.transform.SetParent(root.transform);
            var graph = PlayableGraph.Create("Face tracking test");
            VRCExpressionParameters expressions = ScriptableObject.CreateInstance<VRCExpressionParameters>();
            FaceTrackingPreview preview = null;
            NativeFaceTrackingEmulator window = null;
            try
            {
                Animator animator = root.AddComponent<Animator>();
                animator.runtimeAnimatorController = controller;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Update(0f);
                animator.SetFloat("Result", 0.2f);
                Animator playableAnimator = child.AddComponent<Animator>();
                playableAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                var playable = AnimatorControllerPlayable.Create(graph, controller);
                AnimationPlayableOutput.Create(graph, "Controller", playableAnimator).SetSourcePlayable(playable);
                graph.Play();
                graph.Evaluate(0f);
                playable.SetFloat("Result", 0.3f);
                Descriptor avatar = root.AddComponent<Descriptor>();
                expressions.parameters = new[]
                {
                    new VRCExpressionParameters.Parameter { name = "Result", valueType = VRCExpressionParameters.ValueType.Float },
                    new VRCExpressionParameters.Parameter { name = "Boolean", valueType = VRCExpressionParameters.ValueType.Bool },
                    new VRCExpressionParameters.Parameter { name = "Missing", valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.4f }
                };
                avatar.expressionParameters = expressions;
                avatar.enableFaceTracking = true;
                avatar.useAllTrackingKeys = true;
                var leftEye = new GameObject("Left eye").transform;
                var rightEye = new GameObject("Right eye").transform;
                leftEye.SetParent(root.transform);
                rightEye.SetParent(root.transform);
                Quaternion originalEyeRotation = Quaternion.Euler(2f, 3f, 4f);
                leftEye.localRotation = originalEyeRotation;
                rightEye.localRotation = originalEyeRotation;
                avatar.enableEyeLook = true;
                avatar.customEyeLookSettings = new Descriptor.CustomEyeLookSettings
                {
                    leftEye = leftEye,
                    rightEye = rightEye,
                    eyesLookingStraight = new Descriptor.CustomEyeLookSettings.EyeRotations { left = Quaternion.identity, right = Quaternion.identity },
                    eyesLookingRight = new Descriptor.CustomEyeLookSettings.EyeRotations { left = Quaternion.Euler(0f, 30f, 0f), right = Quaternion.Euler(0f, 30f, 0f) },
                    eyesLookingUp = new Descriptor.CustomEyeLookSettings.EyeRotations { left = Quaternion.Euler(-20f, 0f, 0f), right = Quaternion.Euler(-20f, 0f, 0f) }
                };
                avatar.faceTrackingParameterBehaviors = new List<Descriptor.FaceTrackingParameterBehavior>
                {
                    new Descriptor.FaceTrackingParameterBehavior
                    {
                        targetMode = Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator,
                        outputParameterName = "Result",
                        combineMode = Descriptor.ParameterBehaviorCombineMode.Custom,
                        customExpression = "-0.7"
                    }
                };
                foreach (string name in new[] { "Boolean", "Integer", "Trigger" })
                {
                    avatar.faceTrackingParameterBehaviors.Add(new Descriptor.FaceTrackingParameterBehavior
                    {
                        targetMode = Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator,
                        outputParameterName = name,
                        combineMode = Descriptor.ParameterBehaviorCombineMode.Custom,
                        customExpression = "1"
                    });
                }

                var monitor = new FaceTrackingParameterMonitor();
                monitor.Capture(avatar);
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Result").bIsMixed, Is.True);
                Assert.That(monitor.AnimatorValues.Any(value => value.Name == "Result" && value.Current == 0.2f && value.bIsLive), Is.True);
                Assert.That(monitor.AnimatorValues.Any(value => value.Name == "Result" && value.Current == 0.3f && value.bIsLive), Is.True);
                Assert.That(monitor.AnimatorValues.Any(value => value.Name == "Unrelated"), Is.True, "Include parameters that are not face tracking outputs.");
                FaceTrackingParameterMonitor.Value originalMonitorRow = monitor.AvatarValues.Single(value => value.Name == "Result");
                int originalLayout = monitor.LayoutVersion;
                var evaluator = new FaceTrackingEvaluator(avatar);
                evaluator.Evaluate(new float[FaceTrackingEvaluator.InputNames.Length]);
                int ticks = 0;
                preview = new FaceTrackingPreview(avatar, evaluator, () => ticks++);
                preview.Apply(evaluator);
                Assert.That(animator.GetFloat("Result"), Is.EqualTo(-0.7f));
                Assert.That(playable.GetFloat("Result"), Is.EqualTo(-0.7f));
                Assert.That(animator.GetBool("UserFaceTracking"), Is.True);
                Assert.That(animator.GetBool("Boolean"), Is.True);
                Assert.That(animator.GetInteger("Integer"), Is.EqualTo(1));
                Assert.That(playable.GetBool("Boolean"), Is.True);
                Assert.That(playable.GetInteger("Integer"), Is.EqualTo(1));
                monitor.Capture(avatar);
                FaceTrackingParameterMonitor.Value result = monitor.AvatarValues.Single(value => value.Name == "Result");
                Assert.That(result, Is.SameAs(originalMonitorRow), "Value changes must reuse the existing monitor rows.");
                Assert.That(monitor.LayoutVersion, Is.EqualTo(originalLayout));
                Assert.That(result.bIsMixed, Is.False);
                Assert.That(result.Current, Is.EqualTo(-0.7f));
                Assert.That(result.bIsLive, Is.True);
                FaceTrackingParameterMonitor.Value missing = monitor.AvatarValues.Single(value => value.Name == "Missing");
                Assert.That(missing.bIsDefault, Is.True);
                Assert.That(missing.Current, Is.EqualTo(0.4f));
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Boolean").Display, Is.EqualTo("true"));
                FaceTrackingParameterMonitor.Value integer = monitor.AvatarValues.Single(value => value.Name == "Integer");
                Assert.That(integer.bIsMixed, Is.False);
                Assert.That(integer.Type, Is.EqualTo(AnimatorControllerParameterType.Int));
                Assert.That(integer.Display, Is.EqualTo("1"));
                Assert.That(monitor.AnimatorValues.Any(value => value.Name == "Integer" && value.Display == "1"), Is.True);
                Assert.That(animator.GetBool("Trigger"), Is.True, "Monitoring must not consume triggers.");
                Assert.That(preview.IsForwarded("Result"), Is.True);
                animator.SetFloat("Unrelated", 0.9f);
                yield return null;
                Assert.That(ticks, Is.GreaterThan(0), "The Play mode LateUpdate callback must run.");
                preview.Dispose();
                Assert.That(animator.GetFloat("Result"), Is.EqualTo(0.2f));
                Assert.That(playable.GetFloat("Result"), Is.EqualTo(0.3f));
                Assert.That(animator.GetFloat("Unrelated"), Is.EqualTo(0.9f));
                Assert.That(animator.GetBool("UserFaceTracking"), Is.False);
                monitor.Capture(avatar);
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "UserFaceTracking").Current, Is.Zero);
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Result").bIsMixed, Is.True);
                int stoppedAt = ticks;
                yield return null;
                Assert.That(ticks, Is.EqualTo(stoppedAt), "Stopping must remove the player loop callback.");

                // Exercise the window actions too: Play mode enables Start, Reset, and Stop.
                window = ScriptableObject.CreateInstance<NativeFaceTrackingEmulator>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                System.Type type = typeof(NativeFaceTrackingEmulator);
                float[] inputs = new float[FaceTrackingEvaluator.InputNames.Length];
                inputs[(int)Descriptor.FaceTrackingKey.JawOpen] = 0.6f;
                inputs[(int)Descriptor.FaceTrackingKey.EyeLookInLeft] = 0.6f;
                inputs[(int)Descriptor.FaceTrackingKey.EyeLookUpRight] = 0.4f;
                avatar.faceTrackingParameterBehaviors[0].customExpression = "JawOpen";
                type.GetField("avatar", flags).SetValue(window, avatar);
                type.GetField("inputs", flags).SetValue(window, inputs);
                Assert.That(NativeFaceTrackingEmulator.CanEditInputs, Is.True);
                type.GetMethod("StartPreview", flags).Invoke(window, null);
                Assert.That(type.GetField("preview", flags).GetValue(window), Is.Not.Null);
                Assert.That(animator.GetFloat("Result"), Is.EqualTo(0.6f));
                Assert.That(Quaternion.Angle(leftEye.localRotation, Quaternion.Euler(0f, 18f, 0f)), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(rightEye.localRotation, Quaternion.Euler(-8f, 0f, 0f)), Is.LessThan(0.05f));
                leftEye.localRotation = Quaternion.identity;
                rightEye.localRotation = Quaternion.identity;
                yield return null;
                yield return null;
                Assert.That(Quaternion.Angle(leftEye.localRotation, Quaternion.Euler(0f, 18f, 0f)), Is.LessThan(0.05f), "Gaze must be reapplied by the Play mode updater.");
                Assert.That(Quaternion.Angle(rightEye.localRotation, Quaternion.Euler(-8f, 0f, 0f)), Is.LessThan(0.05f));
                type.GetMethod("ResetInputs", flags).Invoke(window, null);
                Assert.That(inputs, Is.All.EqualTo(0f));
                Assert.That(animator.GetFloat("Result"), Is.Zero);
                Assert.That(Quaternion.Angle(leftEye.localRotation, Quaternion.identity), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(rightEye.localRotation, Quaternion.identity), Is.LessThan(0.05f));
                type.GetMethod("StopPreview", flags).Invoke(window, null);
                Assert.That(animator.GetFloat("Result"), Is.EqualTo(0.2f));
                Assert.That(Quaternion.Angle(leftEye.localRotation, originalEyeRotation), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(rightEye.localRotation, originalEyeRotation), Is.LessThan(0.05f));
            }
            finally
            {
                if (window != null)
                {
                    Object.DestroyImmediate(window);
                }

                preview?.Dispose();
                if (graph.IsValid())
                {
                    graph.Destroy();
                }

                Object.DestroyImmediate(root);
                Object.DestroyImmediate(expressions);
                AssetDatabase.DeleteAsset(path);
            }
            yield return new ExitPlayMode();
        }

        [UnityTest]
        public IEnumerator CachedBindingsFollowControllerAndGraphChanges()
        {
            yield return new EnterPlayMode();
            yield return CheckCachedBindings();
            yield return new ExitPlayMode();
        }

        private static IEnumerator CheckCachedBindings()
        {
            string path = "Assets/VinylBindingCache-" + System.Guid.NewGuid().ToString("N") + ".controller";
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            AnimatorStateMachine states = controller.layers[0].stateMachine;
            states.defaultState = states.AddState("Idle");
            controller.AddParameter("Value", AnimatorControllerParameterType.Float);
            var root = new GameObject("Binding cache avatar");
            var outside = new GameObject("Different avatar");
            var graph = PlayableGraph.Create("Binding cache graph");
            try
            {
                Descriptor avatar = root.AddComponent<Descriptor>();
                Animator target = root.AddComponent<Animator>();
                target.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Animator other = outside.AddComponent<Animator>();
                var playable = AnimatorControllerPlayable.Create(graph, controller);
                var output = AnimationPlayableOutput.Create(graph, "Avatar", target);
                output.SetSourcePlayable(playable);
                graph.Play();
                graph.Evaluate(0f);
                var cache = new FaceTrackingAnimatorParameters(avatar);
                cache.Refresh(true);
                FaceTrackingAnimatorParameters.Binding first = cache.Bindings.Single(binding => binding.Definition.name == "Value");
                int version = cache.Version;
                playable.SetFloat("Value", 0.6f);
                cache.Refresh(true);
                Assert.That(cache.Version, Is.EqualTo(version));
                Assert.That(cache.Bindings[0], Is.SameAs(first));
                Assert.That(first.Read(), Is.EqualTo(0.6f));

                output.SetTarget(other);
                Assert.That(first.IsValid, Is.False, "A cached binding must stop writing immediately when its output is retargeted.");
                cache.Refresh(true);
                Assert.That(cache.Version, Is.GreaterThan(version));
                Assert.That(cache.Bindings, Is.Empty, "A graph retargeted outside the avatar must no longer be bound.");
                output.SetTarget(target);
                cache.Refresh(true);
                Assert.That(cache.Bindings, Has.Count.EqualTo(1));
                graph.Destroy();
                // Unity releases the graph's playable handles at the end of the frame.
                yield return null;
                cache.Refresh(true);
                Assert.That(cache.Bindings.Any(binding => binding.bUsesPlayable && binding.Playable.Equals(playable)), Is.False,
                    "Destroyed graph handles must be removed.");
                Assert.That(first.IsValid, Is.False);

                target.runtimeAnimatorController = controller;
                target.Update(0f);
                cache.Refresh(true);
                Assert.That(cache.Bindings.Any(binding => !binding.bUsesPlayable && binding.Definition.name == "Value"), Is.True);
            }
            finally
            {
                if (graph.IsValid())
                {
                    graph.Destroy();
                }

                Object.DestroyImmediate(root);
                Object.DestroyImmediate(outside);
                AssetDatabase.DeleteAsset(path);
            }
        }
    }
}
#endif
