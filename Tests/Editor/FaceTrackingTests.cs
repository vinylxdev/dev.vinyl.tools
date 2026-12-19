// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Vinyl.FaceTracking;
using VRC.SDK3.Avatars.ScriptableObjects;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;

namespace Vinyl.Tests
{
    public class FaceTrackingTests
    {
        private GameObject root;
        private Descriptor avatar;
        private float[] inputs;
        private const int Jaw = (int)Descriptor.FaceTrackingKey.JawOpen;
        private const int Closed = (int)Descriptor.FaceTrackingKey.MouthClosed;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("Face tracking test");
            avatar = root.AddComponent<Descriptor>();
            avatar.enableFaceTracking = true;
            avatar.useAllTrackingKeys = true;
            avatar.faceTrackingBlendshapesSetList = new List<Descriptor.FaceTrackingBlendshapesSet>();
            avatar.faceTrackingParameterBehaviors = new List<Descriptor.FaceTrackingParameterBehavior>();
            avatar.faceTrackingMeshes = new List<SkinnedMeshRenderer>();
            inputs = new float[FaceTrackingEvaluator.InputNames.Length];
            inputs[Jaw] = 0.25f;
            inputs[Closed] = 0.75f;
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(root);

        private Descriptor.FaceTrackingParameterBehavior Behavior(
            Descriptor.ParameterBehaviorTargetMode target,
            Descriptor.ParameterBehaviorCombineMode combine = Descriptor.ParameterBehaviorCombineMode.Custom,
            string expression = "JawOpen")
        {
            var behavior = new Descriptor.FaceTrackingParameterBehavior
            {
                targetMode = target,
                combineMode = combine,
                customExpression = expression,
                inputTrackingKeys = new[] { Jaw, Closed },
                outputParameterName = "Result",
                targetBlendshapeName = "Face"
            };
            avatar.faceTrackingParameterBehaviors.Add(behavior);
            return behavior;
        }

        private Descriptor.FaceTrackingBlendshapesSet Set(string name, float weight, float multiplier = 1f)
        {
            var set = new Descriptor.FaceTrackingBlendshapesSet
            {
                setName = name,
                setWeight = weight,
                faceTrackingBlendshapeNames = new string[FaceTrackingEvaluator.TrackingCount],
                faceTrackingBlendshapeMultipliers = Enumerable.Repeat(1f, FaceTrackingEvaluator.TrackingCount).ToArray()
            };
            set.faceTrackingBlendshapeNames[Jaw] = "Face";
            set.faceTrackingBlendshapeMultipliers[Jaw] = multiplier;
            avatar.faceTrackingBlendshapesSetList.Add(set);
            return set;
        }

        private FaceTrackingEvaluator Evaluate()
        {
            var evaluator = new FaceTrackingEvaluator(avatar);
            evaluator.Evaluate(inputs);
            return evaluator;
        }

        private void ConfigureEyes(Descriptor.CustomEyeLookSettings.EyeGazeMode mode = Descriptor.CustomEyeLookSettings.EyeGazeMode.Both)
        {
            var left = new GameObject("Left eye").transform;
            var right = new GameObject("Right eye").transform;
            left.SetParent(root.transform);
            right.SetParent(root.transform);
            left.localRotation = Quaternion.Euler(7f, 11f, 13f);
            right.localRotation = Quaternion.Euler(-3f, -5f, -9f);
            Quaternion neutralLeft = Quaternion.Euler(3f, 14f, -8f);
            Quaternion neutralRight = Quaternion.Euler(-5f, -11f, 6f);
            avatar.enableEyeLook = true;
            avatar.customEyeLookSettings = new Descriptor.CustomEyeLookSettings
            {
                eyeGazeMode = mode,
                leftEye = left,
                rightEye = right,
                eyesLookingStraight = EyePose(neutralLeft, neutralRight),
                eyesLookingUp = EyePose(neutralLeft * Quaternion.Euler(-20f, 0f, 0f), neutralRight * Quaternion.Euler(-25f, 0f, 0f)),
                eyesLookingDown = EyePose(neutralLeft * Quaternion.Euler(15f, 0f, 0f), neutralRight * Quaternion.Euler(18f, 0f, 0f)),
                eyesLookingLeft = EyePose(neutralLeft * Quaternion.Euler(0f, -30f, 0f), neutralRight * Quaternion.Euler(0f, -35f, 0f)),
                eyesLookingRight = EyePose(neutralLeft * Quaternion.Euler(0f, 32f, 0f), neutralRight * Quaternion.Euler(0f, 28f, 0f))
            };
        }

        private static Descriptor.CustomEyeLookSettings.EyeRotations EyePose(Quaternion left, Quaternion right)
            => new Descriptor.CustomEyeLookSettings.EyeRotations { left = left, right = right, linked = false };

        [Test]
        public void EyeDirectionsClampInputsCancelOppositesAndReset()
        {
            avatar.useAllTrackingKeys = false;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutLeft] = 2f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookInLeft] = 0.25f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookUpLeft] = float.NaN;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookDownLeft] = -1f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutRight] = 0.6f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookInRight] = 0.6f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookUpRight] = 0.8f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookDownRight] = 0.3f;
            FaceTrackingEvaluator evaluator = Evaluate();
            Assert.That(evaluator.LeftEyeLook, Is.EqualTo(new Vector2(-0.75f, 0f)));
            Assert.That(evaluator.RightEyeLook, Is.EqualTo(new Vector2(0f, 0.5f)));
            evaluator.Evaluate(Array.Empty<float>());
            Assert.That(evaluator.LeftEyeLook, Is.EqualTo(Vector2.zero));
            Assert.That(evaluator.RightEyeLook, Is.EqualTo(Vector2.zero));
            evaluator.Evaluate(inputs);
            avatar.enableFaceTracking = false;
            evaluator.Evaluate(inputs);
            Assert.That(evaluator.LeftEyeLook, Is.EqualTo(Vector2.zero));
            Assert.That(evaluator.RightEyeLook, Is.EqualTo(Vector2.zero));
        }

        [TestCase(Descriptor.FaceTrackingKey.EyeLookOutLeft, true, "eyesLookingLeft")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookInLeft, true, "eyesLookingRight")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookUpLeft, true, "eyesLookingUp")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookDownLeft, true, "eyesLookingDown")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookOutRight, false, "eyesLookingRight")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookInRight, false, "eyesLookingLeft")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookUpRight, false, "eyesLookingUp")]
        [TestCase(Descriptor.FaceTrackingKey.EyeLookDownRight, false, "eyesLookingDown")]
        public void PreviewDrivesEachEyeToItsConfiguredPoseAndRestoresRotations(Descriptor.FaceTrackingKey key, bool bIsLeft, string poseName)
        {
            ConfigureEyes();
            Descriptor.CustomEyeLookSettings settings = avatar.customEyeLookSettings;
            Quaternion originalLeft = settings.leftEye.localRotation;
            Quaternion originalRight = settings.rightEye.localRotation;
            var pose = (Descriptor.CustomEyeLookSettings.EyeRotations)typeof(Descriptor.CustomEyeLookSettings).GetField(poseName).GetValue(settings);
            inputs[(int)key] = 1f;
            FaceTrackingEvaluator evaluator = Evaluate();
            using (var preview = new FaceTrackingPreview(avatar, evaluator, () => { }))
            {
                preview.Apply(evaluator);
                Assert.That(Quaternion.Angle(settings.leftEye.localRotation, bIsLeft ? pose.left : settings.eyesLookingStraight.left), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(settings.rightEye.localRotation, bIsLeft ? settings.eyesLookingStraight.right : pose.right), Is.LessThan(0.05f));
            }

            Assert.That(Quaternion.Angle(settings.leftEye.localRotation, originalLeft), Is.LessThan(0.05f));
            Assert.That(Quaternion.Angle(settings.rightEye.localRotation, originalRight), Is.LessThan(0.05f));
            Assert.That(AnimationMode.InAnimationMode(), Is.False);
        }

        [Test]
        public void PreviewCombinesPartialHorizontalAndVerticalGazeAndResetsToNeutral()
        {
            ConfigureEyes();
            Descriptor.CustomEyeLookSettings settings = avatar.customEyeLookSettings;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutLeft] = 0.5f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookUpLeft] = 0.5f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutRight] = 1f;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookDownRight] = 1f;
            FaceTrackingEvaluator evaluator = Evaluate();
            using (var preview = new FaceTrackingPreview(avatar, evaluator, () => { }))
            {
                preview.Apply(evaluator);
                Quaternion expectedLeft = settings.eyesLookingStraight.left * Quaternion.Euler(0f, -15f, 0f) * Quaternion.Euler(-10f, 0f, 0f);
                Quaternion expectedRight = settings.eyesLookingStraight.right * Quaternion.Euler(0f, 28f, 0f) * Quaternion.Euler(18f, 0f, 0f);
                Assert.That(Quaternion.Angle(settings.leftEye.localRotation, expectedLeft), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(settings.rightEye.localRotation, expectedRight), Is.LessThan(0.05f));
                Array.Clear(inputs, 0, inputs.Length);
                evaluator.Evaluate(inputs);
                preview.Apply(evaluator);
                Assert.That(Quaternion.Angle(settings.leftEye.localRotation, settings.eyesLookingStraight.left), Is.LessThan(0.05f));
                Assert.That(Quaternion.Angle(settings.rightEye.localRotation, settings.eyesLookingStraight.right), Is.LessThan(0.05f));
            }
        }

        [TestCase(true, Descriptor.CustomEyeLookSettings.EyeGazeMode.BoneRotation, true, 0f)]
        [TestCase(true, Descriptor.CustomEyeLookSettings.EyeGazeMode.FaceTracking, false, 1f)]
        [TestCase(true, Descriptor.CustomEyeLookSettings.EyeGazeMode.Both, true, 1f)]
        [TestCase(false, Descriptor.CustomEyeLookSettings.EyeGazeMode.BoneRotation, false, 1f)]
        public void PreviewRespectsEyeLookAndGazeMode(bool bEnableEyeLook, Descriptor.CustomEyeLookSettings.EyeGazeMode mode, bool bRotateBones, float shapeWeight)
        {
            ConfigureEyes(mode);
            avatar.enableEyeLook = bEnableEyeLook;
            Descriptor.CustomEyeLookSettings settings = avatar.customEyeLookSettings;
            Quaternion originalLeft = settings.leftEye.localRotation;
            Descriptor.FaceTrackingBlendshapesSet set = Set("Gaze", 1f);
            set.faceTrackingBlendshapeNames[Jaw] = null;
            set.faceTrackingBlendshapeNames[(int)Descriptor.FaceTrackingKey.EyeLookOutLeft] = "Face";
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutLeft] = 1f;
            FaceTrackingEvaluator evaluator = Evaluate();
            Assert.That(evaluator.BlendshapeValues["Face"], Is.EqualTo(shapeWeight));
            using (var preview = new FaceTrackingPreview(avatar, evaluator, () => { }))
            {
                preview.Apply(evaluator);
                Assert.That(Quaternion.Angle(settings.leftEye.localRotation, bRotateBones ? settings.eyesLookingLeft.left : originalLeft), Is.LessThan(0.05f));
            }
        }

        [Test]
        public void PreviewHandlesMissingPosesAndSkipsEyeBonesOutsideAvatar()
        {
            ConfigureEyes();
            Descriptor.CustomEyeLookSettings settings = avatar.customEyeLookSettings;
            Quaternion originalLeft = settings.leftEye.localRotation;
            settings.eyesLookingStraight = null;
            settings.eyesLookingLeft = EyePose(default, default);
            settings.rightEye = root.transform;
            avatar.customEyeLookSettings = settings;
            inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutLeft] = 1f;
            Quaternion originalRoot = root.transform.localRotation;
            FaceTrackingEvaluator evaluator = Evaluate();
            using (var preview = new FaceTrackingPreview(avatar, evaluator, () => { }))
            {
                preview.Apply(evaluator);
                Assert.That(Quaternion.Angle(settings.leftEye.localRotation, originalLeft), Is.LessThan(0.05f));
                Assert.That(root.transform.localRotation, Is.EqualTo(originalRoot));
                Assert.That(preview.Warnings.Single(), Does.Contain("Right eye bone"));
            }
        }

        [TestCase(Descriptor.ParameterBehaviorCombineMode.Max, 0.75f)]
        [TestCase(Descriptor.ParameterBehaviorCombineMode.Min, 0.25f)]
        [TestCase(Descriptor.ParameterBehaviorCombineMode.Add, 1f)]
        [TestCase(Descriptor.ParameterBehaviorCombineMode.Multiply, 0.1875f)]
        public void CombinesInputs(Descriptor.ParameterBehaviorCombineMode mode, float expected)
        {
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, mode);
            Assert.That(Evaluate().AnimatorValues["Result"], Is.EqualTo(expected).Within(0.00001f));
        }

        [Test]
        public void InvertsInputsAndResolvesNamesBeforeIndices()
        {
            Descriptor.FaceTrackingParameterBehavior behavior = Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, Descriptor.ParameterBehaviorCombineMode.Multiply);
            behavior.inputTrackingKeyNames = new[] { "MouthClosed", "JawOpen" };
            behavior.inputInverted = new[] { true, false };
            Assert.That(Evaluate().AnimatorValues["Result"], Is.EqualTo(0.0625f));
        }

        [Test]
        public void CombinesOnlyFirst32InputsAndClamps()
        {
            Descriptor.FaceTrackingParameterBehavior behavior = Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, Descriptor.ParameterBehaviorCombineMode.Add);
            behavior.inputTrackingKeys = Enumerable.Repeat(Jaw, 33).ToArray();
            inputs[Jaw] = 0.01f;
            FaceTrackingEvaluator result = Evaluate();
            Assert.That(result.AnimatorValues["Result"], Is.EqualTo(0.32f).Within(0.00001f));
            Assert.That(result.Warnings, Has.Count.EqualTo(1));
        }

        [TestCase("1 + JawOpen * 2 - MouthClosed", 0.75f)]
        [TestCase("-(JawOpen - MouthClosed)", 0.5f)]
        [TestCase("clamp(abs(JawOpen - MouthClosed) * 2, 0, 0.8)", 0.8f)]
        [TestCase("max(JawOpen, min(MouthClosed, .5)) / 2", 0.25f)]
        [TestCase("JawOpen - MouthClosed", -0.5f)]
        [TestCase("-10", -1f)]
        [TestCase("1e-1 + 0.15", 0.25f)]
        [TestCase("JawOpen / 0", 0f)]
        public void CustomExpressions(string expression, float expected)
        {
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, expression: expression);
            Assert.That(Evaluate().AnimatorValues["Result"], Is.EqualTo(expected).Within(0.00001f));
        }

        [TestCase("jawopen")]
        [TestCase("sin(JawOpen)")]
        [TestCase("JawOpen +")]
        [TestCase("max(JawOpen)")]
        [TestCase("JawOpen; 1")]
        [TestCase("10001")]
        [TestCase("")]
        public void InvalidExpressionsAreSkippedWithDiagnostics(string expression)
        {
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, expression: expression);
            FaceTrackingEvaluator result = Evaluate();
            Assert.That(result.AnimatorValues, Is.Empty);
            Assert.That(result.Warnings, Has.Count.EqualTo(1));
        }

        [Test]
        public void BoundsExpressionLengthAndNesting()
        {
            Assert.Throws<FormatException>(() => FaceTrackingExpression.Compile(new string(' ', 1025), _ => Jaw));
            Assert.Throws<FormatException>(() => FaceTrackingExpression.Compile(new string('(', 40) + "JawOpen" + new string(')', 40), _ => Jaw));
        }

        [Test]
        public void FoldsConstantsBeforeSharedInstructionBudget()
        {
            var expression = FaceTrackingExpression.Compile("JawOpen * (2 + 3)", _ => Jaw);
            Assert.That(expression.InstructionCount, Is.EqualTo(3));
            string large = string.Join("+", Enumerable.Repeat("JawOpen", 60));
            for (int i = 0; i < 18; i++)
            {
                Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, expression: large).outputParameterName = "Output" + i;
            }

            FaceTrackingEvaluator result = Evaluate();
            Assert.That(result.AnimatorValues.Count, Is.EqualTo(17));
            Assert.That(result.Warnings.Single(), Does.Contain("2048"));
        }

        [Test]
        public void BlendshapeSetsUseStrongestContributionAndMultipliers()
        {
            Set("First", 0.5f, 2f);
            Set("Second", 1f, 3f);
            Assert.That(Evaluate().BlendshapeValues["Face"], Is.EqualTo(0.75f));
        }

        [Test]
        public void SetWeightTargetsAffectEarlierGatedBehaviorsInSameFrame()
        {
            Set("Gate", 0f);
            Behavior(Descriptor.ParameterBehaviorTargetMode.ApplyToBlendshape, expression: "1").weightBlendSetName = "Gate";
            Behavior(Descriptor.ParameterBehaviorTargetMode.ApplyBlendSetWeight, expression: "0.6").targetBlendSetName = "Gate";
            FaceTrackingEvaluator result = Evaluate();
            Assert.That(result.SetWeights["Gate"], Is.EqualTo(0.6f));
            Assert.That(result.BlendshapeValues["Face"], Is.EqualTo(0.6f));
            Assert.That(avatar.faceTrackingBlendshapesSetList[0].setWeight, Is.Zero);
        }

        [Test]
        public void AppliesBothLimitsAfterMappingsAndGatesUpperLimitTowardOne()
        {
            Set("Gate", 0.5f);
            Behavior(Descriptor.ParameterBehaviorTargetMode.LimitBlendshapeMax, expression: "0.2").weightBlendSetName = "Gate";
            Behavior(Descriptor.ParameterBehaviorTargetMode.ApplyToBlendshape, expression: "1");
            Behavior(Descriptor.ParameterBehaviorTargetMode.LimitBlendshapeMin, expression: "0.4");
            Assert.That(Evaluate().BlendshapeValues["Face"], Is.EqualTo(0.6f).Within(0.00001f));
        }

        [Test]
        public void DisabledGatesDoNotLimitShapesAndNonAnimatorTargetsAreUnsigned()
        {
            Set("Gate", 0f);
            Behavior(Descriptor.ParameterBehaviorTargetMode.LimitBlendshapeMax, expression: "0").weightBlendSetName = "Gate";
            Behavior(Descriptor.ParameterBehaviorTargetMode.ApplyToBlendshape, expression: "-0.5");
            Assert.That(Evaluate().BlendshapeValues["Face"], Is.Zero);
            avatar.faceTrackingParameterBehaviors[1].customExpression = "1";
            Assert.That(Evaluate().BlendshapeValues["Face"], Is.EqualTo(1f));
        }

        [Test]
        public void ResettingInputsClearsShapesAndOutputs()
        {
            Set("Base", 1f);
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator);
            FaceTrackingEvaluator result = Evaluate();
            Array.Clear(inputs, 0, inputs.Length);
            result.Evaluate(inputs);
            Assert.That(result.BlendshapeValues["Face"], Is.Zero);
            Assert.That(result.AnimatorValues["Result"], Is.Zero);
        }

        [Test]
        public void VoiceAndVisemesRespectDescriptorAvailability()
        {
            avatar.useAllTrackingKeys = false;
            avatar.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShapeFaceTracking;
            inputs[FaceTrackingEvaluator.VoiceIndex] = 0.5f;
            inputs[FaceTrackingEvaluator.FindInput("Viseme_aa", avatar)] = 0.8f;
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, expression: "max(Voice, Viseme_aa)");
            Assert.That(Evaluate().AnimatorValues["Result"], Is.EqualTo(0.8f));
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator, expression: "JawOpen");
            Assert.That(Evaluate().Warnings, Has.Count.EqualTo(1));
            Assert.That(FaceTrackingEvaluator.FindInput("EyeClosedLeft", avatar), Is.GreaterThanOrEqualTo(0));
            avatar.lipSync = VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.Default;
            Assert.That(FaceTrackingEvaluator.FindInput("Viseme_aa", avatar), Is.EqualTo(-1));
        }

        [Test]
        public void DisabledFaceTrackingProducesNoOutputs()
        {
            Set("Base", 1f);
            Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator);
            avatar.enableFaceTracking = false;
            FaceTrackingEvaluator result = Evaluate();
            Assert.That(result.BlendshapeValues, Is.Empty);
            Assert.That(result.AnimatorValues, Is.Empty);
        }

        [Test]
        public void WindowRejectsEmulationAndResetOutsidePlayMode()
        {
            NativeFaceTrackingEmulator window = ScriptableObject.CreateInstance<NativeFaceTrackingEmulator>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            try
            {
                Type type = typeof(NativeFaceTrackingEmulator);
                type.GetField("avatar", flags).SetValue(window, avatar);
                type.GetField("inputs", flags).SetValue(window, inputs);
                Assert.That(NativeFaceTrackingEmulator.CanEditInputs, Is.False);
                type.GetMethod("StartPreview", flags).Invoke(window, null);
                Assert.That(type.GetField("preview", flags).GetValue(window), Is.Null);
                Assert.That(AnimationMode.InAnimationMode(), Is.False, "Edit mode must not start a blendshape preview.");
                type.GetMethod("ResetInputs", flags).Invoke(window, null);
                Assert.That(inputs[Jaw], Is.EqualTo(0.25f), "Disabled Reset Inputs must preserve slider values.");
            }
            finally { UnityEngine.Object.DestroyImmediate(window); }
        }

        [Test]
        public void ParameterMonitorShowsClearlyMarkedExpressionAndControllerDefaultsInEditMode()
        {
            string path = "Assets/VinylParameterMonitorTest-" + Guid.NewGuid().ToString("N") + ".controller";
            var controller = AnimatorController.CreateAnimatorControllerAtPath(path);
            var overrides = new AnimatorOverrideController(controller);
            VRCExpressionParameters expressions = ScriptableObject.CreateInstance<VRCExpressionParameters>();
            try
            {
                controller.parameters = new[]
                {
                    new AnimatorControllerParameter { name = "Number", type = AnimatorControllerParameterType.Float, defaultFloat = 0.8f },
                    new AnimatorControllerParameter { name = "Integer", type = AnimatorControllerParameterType.Int, defaultInt = 7 },
                    new AnimatorControllerParameter { name = "Flag", type = AnimatorControllerParameterType.Bool, defaultBool = true }
                };
                avatar.baseAnimationLayers = new[]
                {
                    new Descriptor.CustomAnimLayer { type = Descriptor.AnimLayerType.FX, animatorController = overrides }
                };
                expressions.parameters = new[]
                {
                    new VRCExpressionParameters.Parameter { name = "Number", valueType = VRCExpressionParameters.ValueType.Float, defaultValue = 0.25f },
                    new VRCExpressionParameters.Parameter { name = "Flag", valueType = VRCExpressionParameters.ValueType.Bool, defaultValue = 1f }
                };
                avatar.expressionParameters = expressions;
                Behavior(Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator).outputParameterName = "Unmapped";
                var monitor = new FaceTrackingParameterMonitor();
                monitor.Capture(avatar);
                FaceTrackingParameterMonitor.Value number = monitor.AvatarValues.Single(value => value.Name == "Number");
                Assert.That(number.bIsLive, Is.False);
                Assert.That(number.bIsDefault, Is.True);
                Assert.That(number.Current, Is.EqualTo(0.25f), "Controller defaults must not masquerade as current avatar values.");
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Flag").Display, Is.EqualTo("true"));
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Unmapped").Display, Is.EqualTo("—"));
                Assert.That(monitor.AnimatorValues, Has.Count.EqualTo(3));
                Assert.That(monitor.AnimatorValues.All(value => value.bIsDefault && !value.bIsLive && value.Source.Contains("FX")), Is.True);
                Assert.That(monitor.AnimatorValues.Single(value => value.Name == "Number").Current, Is.EqualTo(0.8f));
                Assert.That(monitor.AnimatorValues.Single(value => value.Name == "Integer").Display, Is.EqualTo("7"));
                Assert.That(controller.parameters.Single(parameter => parameter.name == "Number").defaultFloat, Is.EqualTo(0.8f));
                int version = monitor.LayoutVersion;
                monitor.Capture(avatar);
                Assert.That(monitor.LayoutVersion, Is.EqualTo(version));
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Number"), Is.SameAs(number));
                expressions.parameters[0].defaultValue = 0.5f;
                EditorUtility.SetDirty(expressions);
                monitor.Capture(avatar);
                Assert.That(monitor.LayoutVersion, Is.GreaterThan(version));
                Assert.That(monitor.AvatarValues.Single(value => value.Name == "Number").Current, Is.EqualTo(0.5f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(expressions);
                UnityEngine.Object.DestroyImmediate(overrides);
                AssetDatabase.DeleteAsset(path);
            }
        }

        [Test]
        public void PreviewDrivesEveryMatchingMeshAndRestoresOriginalWeights()
        {
            Set("Base", 1f, 2f);
            var mesh = new Mesh { vertices = new[] { Vector3.zero } };
            mesh.AddBlendShapeFrame("Face", 100f, new[] { Vector3.one }, new[] { Vector3.zero }, new[] { Vector3.zero });
            var renderers = new List<SkinnedMeshRenderer>();
            for (int i = 0; i < 2; i++)
            {
                var child = new GameObject("Mesh" + i);
                child.transform.SetParent(root.transform);
                SkinnedMeshRenderer renderer = child.AddComponent<SkinnedMeshRenderer>();
                renderer.sharedMesh = mesh;
                renderer.SetBlendShapeWeight(0, 13f + i);
                avatar.faceTrackingMeshes.Add(renderer);
                renderers.Add(renderer);
            }
            try
            {
                FaceTrackingEvaluator evaluator = Evaluate();
                using (var preview = new FaceTrackingPreview(avatar, evaluator, () => { }))
                {
                    preview.Apply(evaluator);
                    foreach (SkinnedMeshRenderer renderer in renderers)
                    {
                        Assert.That(renderer.GetBlendShapeWeight(0), Is.EqualTo(50f));
                    }
                }
                Assert.That(renderers[0].GetBlendShapeWeight(0), Is.EqualTo(13f));
                Assert.That(renderers[1].GetBlendShapeWeight(0), Is.EqualTo(14f));
                Assert.That(AnimationMode.InAnimationMode(), Is.False);
            }
            finally { UnityEngine.Object.DestroyImmediate(mesh); }
        }
    }
}
#endif
