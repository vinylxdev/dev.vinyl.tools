// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System;
using System.Collections.Generic;
using UnityEngine;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;

namespace Vinyl.FaceTracking
{
    internal sealed class FaceTrackingEvaluator
    {
        internal static readonly int TrackingCount = (int)Descriptor.FaceTrackingKey.Max;
        internal static readonly int VoiceIndex = TrackingCount;
        internal static readonly int VisemeStart = Descriptor.FaceTrackingVisemeInputStart;
        internal static readonly string[] InputNames = CreateInputNames();
        private static readonly Dictionary<string, int> InputIndices = CreateInputIndices();

        internal readonly List<string> Warnings = new List<string>();
        internal readonly Dictionary<string, float> AnimatorValues = new Dictionary<string, float>(StringComparer.Ordinal);
        internal readonly Dictionary<string, float> BlendshapeValues = new Dictionary<string, float>(StringComparer.Ordinal);
        internal readonly Dictionary<string, float> SetWeights = new Dictionary<string, float>(StringComparer.Ordinal);
        internal readonly float[] BehaviorValues;
        internal Vector2 LeftEyeLook { get; private set; }
        internal Vector2 RightEyeLook { get; private set; }
        private readonly Dictionary<string, float> minimums = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Dictionary<string, float> maximums = new Dictionary<string, float>(StringComparer.Ordinal);
        private readonly Descriptor descriptor;
        private readonly Descriptor.FaceTrackingParameterBehavior[] behaviors;
        private readonly FaceTrackingExpression[] expressions;
        private readonly bool[] bIsValid;
        private readonly float[] inputs = new float[InputNames.Length];

        internal FaceTrackingEvaluator(Descriptor descriptor)
        {
            this.descriptor = descriptor;
            behaviors = descriptor.faceTrackingParameterBehaviors?.ToArray() ?? Array.Empty<Descriptor.FaceTrackingParameterBehavior>();
            int count = behaviors.Length;
            expressions = new FaceTrackingExpression[count];
            bIsValid = new bool[count];
            BehaviorValues = new float[count];
            int budget = 0;
            for (int i = 0; i < count; i++)
            {
                Descriptor.FaceTrackingParameterBehavior behavior = behaviors[i];
                if (behavior == null)
                {
                    continue;
                }

                if (behavior.combineMode == Descriptor.ParameterBehaviorCombineMode.Custom)
                {
                    try
                    {
                        var expression = FaceTrackingExpression.Compile(behavior.customExpression,
                            name => FindInput(name, descriptor));
                        if (budget + expression.InstructionCount > FaceTrackingExpression.AvatarInstructionBudget)
                        {
                            throw new FormatException("Avatar exceeds the shared 2048 instruction budget.");
                        }

                        budget += expression.InstructionCount;
                        expressions[i] = expression;
                    }
                    catch (FormatException error)
                    {
                        Warnings.Add("Behavior " + (i + 1) + " skipped: " + error.Message);
                        continue;
                    }
                }
                else if ((behavior.inputTrackingKeys?.Length ?? 0) == 0)
                {
                    Warnings.Add("Behavior " + (i + 1) + " skipped: no input tracking keys.");
                    continue;
                }
                else if (behavior.inputTrackingKeys.Length > 32)
                {
                    Warnings.Add("Behavior " + (i + 1) + ": only the first 32 inputs are used.");
                }

                bIsValid[i] = true;
            }
            var setNames = new HashSet<string>(StringComparer.Ordinal);
            if (descriptor.faceTrackingBlendshapesSetList != null)
            {
                foreach (Descriptor.FaceTrackingBlendshapesSet set in descriptor.faceTrackingBlendshapesSetList)
                {
                    if (set == null)
                    {
                        continue;
                    }

                    if (string.IsNullOrEmpty(set.setName))
                    {
                        Warnings.Add("A Blendshapes Set has no name and cannot be resolved.");
                    }
                    else if (!setNames.Add(set.setName))
                    {
                        Warnings.Add("Duplicate Blendshapes Set name '" + set.setName + "'; use unique names.");
                    }
                }
            }

            for (int i = 0; i < count; i++)
            {
                if (!bIsValid[i])
                {
                    continue;
                }

                Descriptor.FaceTrackingParameterBehavior behavior = behaviors[i];
                if (behavior.targetMode == Descriptor.ParameterBehaviorTargetMode.ApplyBlendSetWeight
                    && (string.IsNullOrEmpty(behavior.targetBlendSetName) || !setNames.Contains(behavior.targetBlendSetName)))
                {
                    Warnings.Add("Behavior " + (i + 1) + ": target Blendshapes Set was not found.");
                }

                if (behavior.targetMode != Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator
                                    && behavior.targetMode != Descriptor.ParameterBehaviorTargetMode.ApplyBlendSetWeight
                                    && !string.IsNullOrEmpty(behavior.weightBlendSetName) && !setNames.Contains(behavior.weightBlendSetName))
                {
                    Warnings.Add("Behavior " + (i + 1) + ": optional weight Blendshapes Set was not found; the behavior has zero weight.");
                }
            }
        }

        internal static bool IsInputEnabled(int index, Descriptor descriptor)
        {
            if (index < 0 || index >= InputNames.Length)
            {
                return false;
            }

            if (index < TrackingCount)
            {
                return descriptor.useAllTrackingKeys || Descriptor.IsBasicFaceTrackingKey(index);
            }

            return index == VoiceIndex || descriptor.lipSync == VRC.SDKBase.VRC_AvatarDescriptor.LipSyncStyle.VisemeBlendShapeFaceTracking;
        }

        internal static int FindInput(string name, Descriptor descriptor)
        {
            return name != null && InputIndices.TryGetValue(name, out int index) && IsInputEnabled(index, descriptor) ? index : -1;
        }

        internal void Evaluate(float[] rawInputs)
        {
            AnimatorValues.Clear();
            BlendshapeValues.Clear();
            SetWeights.Clear();
            minimums.Clear();
            maximums.Clear();
            Array.Clear(BehaviorValues, 0, BehaviorValues.Length);
            LeftEyeLook = Vector2.zero;
            RightEyeLook = Vector2.zero;
            if (!descriptor.enableFaceTracking)
            {
                return;
            }

            for (int i = 0; i < inputs.Length; i++)
            {
                inputs[i] = IsInputEnabled(i, descriptor) && i < rawInputs.Length ? Clamp(rawInputs[i], 0f, 1f) : 0f;
            }

            LeftEyeLook = new Vector2(
                inputs[(int)Descriptor.FaceTrackingKey.EyeLookInLeft] - inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutLeft],
                inputs[(int)Descriptor.FaceTrackingKey.EyeLookUpLeft] - inputs[(int)Descriptor.FaceTrackingKey.EyeLookDownLeft]);
            RightEyeLook = new Vector2(
                inputs[(int)Descriptor.FaceTrackingKey.EyeLookOutRight] - inputs[(int)Descriptor.FaceTrackingKey.EyeLookInRight],
                inputs[(int)Descriptor.FaceTrackingKey.EyeLookUpRight] - inputs[(int)Descriptor.FaceTrackingKey.EyeLookDownRight]);

            if (descriptor.faceTrackingBlendshapesSetList != null)
            {
                foreach (Descriptor.FaceTrackingBlendshapesSet set in descriptor.faceTrackingBlendshapesSetList)
                {
                    if (set != null && !string.IsNullOrEmpty(set.setName) && !SetWeights.ContainsKey(set.setName))
                    {
                        SetWeights.Add(set.setName, Clamp(set.setWeight, 0f, 1f));
                    }
                }
            }

            // Calculate all behaviors first.
            // Set weight targets affect every mapping and gated behavior this frame, including entries earlier in the descriptor's list.
            for (int i = 0; i < bIsValid.Length; i++)
            {
                if (!bIsValid[i])
                {
                    continue;
                }

                Descriptor.FaceTrackingParameterBehavior behavior = behaviors[i];
                float value = expressions[i] != null ? expressions[i].Evaluate(inputs) : Combine(behavior);
                bool bIsSigned = expressions[i] != null && behavior.targetMode == Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator;
                BehaviorValues[i] = Clamp(value, bIsSigned ? -1f : 0f, 1f);
                if (behavior.targetMode == Descriptor.ParameterBehaviorTargetMode.ApplyBlendSetWeight
                    && !string.IsNullOrEmpty(behavior.targetBlendSetName) && SetWeights.ContainsKey(behavior.targetBlendSetName))
                {
                    SetWeights[behavior.targetBlendSetName] = BehaviorValues[i];
                }
            }

            if (descriptor.faceTrackingBlendshapesSetList != null)
            {
                foreach (Descriptor.FaceTrackingBlendshapesSet set in descriptor.faceTrackingBlendshapesSetList)
                {
                    if (set == null)
                    {
                        continue;
                    }

                    float weight = Weight(set.setName);
                    Map(set.faceTrackingBlendshapeNames, set.faceTrackingBlendshapeMultipliers, 0, TrackingCount, weight);
                    Map(set.visemeBlendshapeNames, set.visemeBlendshapeMultipliers, VisemeStart, (int)Descriptor.Viseme.Count, weight);
                }
            }

            for (int i = 0; i < bIsValid.Length; i++)
            {
                if (!bIsValid[i])
                {
                    continue;
                }

                Descriptor.FaceTrackingParameterBehavior behavior = behaviors[i];
                float value = BehaviorValues[i];
                if (behavior.targetMode == Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator)
                {
                    if (!string.IsNullOrEmpty(behavior.outputParameterName))
                    {
                        AnimatorValues[behavior.outputParameterName] = value;
                    }

                    continue;
                }
                if (behavior.targetMode == Descriptor.ParameterBehaviorTargetMode.ApplyBlendSetWeight)
                {
                    continue;
                }

                string shape = behavior.targetBlendshapeName;
                if (string.IsNullOrEmpty(shape))
                {
                    continue;
                }

                float weight = string.IsNullOrEmpty(behavior.weightBlendSetName) ? 1f : Weight(behavior.weightBlendSetName);
                switch (behavior.targetMode)
                {
                    case Descriptor.ParameterBehaviorTargetMode.ApplyToBlendshape:
                        Max(BlendshapeValues, shape, value * weight);
                        break;
                    case Descriptor.ParameterBehaviorTargetMode.LimitBlendshapeMin:
                        Max(minimums, shape, value * weight);
                        break;
                    case Descriptor.ParameterBehaviorTargetMode.LimitBlendshapeMax:
                        float limit = Mathf.Lerp(1f, value, weight);
                        maximums[shape] = maximums.TryGetValue(shape, out float previous) ? Mathf.Min(previous, limit) : limit;
                        break;
                }
            }
            foreach (KeyValuePair<string, float> limit in minimums)
            {
                Max(BlendshapeValues, limit.Key, limit.Value);
            }

            foreach (KeyValuePair<string, float> limit in maximums)
            {
                BlendshapeValues.TryGetValue(limit.Key, out float value);
                BlendshapeValues[limit.Key] = Mathf.Min(value, limit.Value);
            }
        }

        private float Weight(string name) => name != null && SetWeights.TryGetValue(name, out float value) ? value : 0f;

        private void Map(string[] names, float[] multipliers, int start, int count, float weight)
        {
            if (names == null)
            {
                return;
            }

            for (int i = 0; i < Math.Min(names.Length, count); i++)
            {
                if (string.IsNullOrEmpty(names[i]))
                {
                    continue;
                }

                float multiplier = multipliers != null && i < multipliers.Length ? multipliers[i] : 1f;
                int index = start + i;
                bool bIsBoneGaze = descriptor.enableEyeLook
                    && descriptor.customEyeLookSettings.eyeGazeMode == Descriptor.CustomEyeLookSettings.EyeGazeMode.BoneRotation
                    && index >= (int)Descriptor.FaceTrackingKey.EyeLookOutRight
                    && index <= (int)Descriptor.FaceTrackingKey.EyeLookDownLeft;
                Max(BlendshapeValues, names[i], bIsBoneGaze ? 0f : Clamp(inputs[index] * multiplier * weight, 0f, 1f));
            }
        }

        private float Combine(Descriptor.FaceTrackingParameterBehavior behavior)
        {
            float result = 0f;
            for (int i = 0; i < Math.Min(32, behavior.inputTrackingKeys.Length); i++)
            {
                // Names survive SDK enum changes. Older descriptors may only have indices.
                int index = behavior.inputTrackingKeyNames != null && i < behavior.inputTrackingKeyNames.Length
                    && !string.IsNullOrEmpty(behavior.inputTrackingKeyNames[i])
                    ? FindInput(behavior.inputTrackingKeyNames[i], descriptor) : behavior.inputTrackingKeys[i];
                float value = IsInputEnabled(index, descriptor) ? inputs[index] : 0f;
                if (behavior.inputInverted != null && i < behavior.inputInverted.Length && behavior.inputInverted[i])
                {
                    value = 1f - value;
                }

                if (i == 0)
                {
                    result = value;
                    continue;
                }
                switch (behavior.combineMode)
                {
                    case Descriptor.ParameterBehaviorCombineMode.Max:
                        result = Mathf.Max(result, value);
                        break;
                    case Descriptor.ParameterBehaviorCombineMode.Min:
                        result = Mathf.Min(result, value);
                        break;
                    case Descriptor.ParameterBehaviorCombineMode.Add:
                        result += value;
                        break;
                    case Descriptor.ParameterBehaviorCombineMode.Multiply:
                        result *= value;
                        break;
                }
            }
            return result;
        }

        internal static float Clamp(float value, float min, float max) => float.IsNaN(value) ? 0f : Mathf.Clamp(value, min, max);

        private static void Max(Dictionary<string, float> values, string key, float value)
        {
            values[key] = values.TryGetValue(key, out float previous) ? Mathf.Max(previous, value) : value;
        }

        private static string[] CreateInputNames()
        {
            string[] names = new string[VisemeStart + (int)Descriptor.Viseme.Count];
            for (int i = 0; i < TrackingCount; i++)
            {
                names[i] = ((Descriptor.FaceTrackingKey)i).ToString();
            }

            names[VoiceIndex] = "Voice";
            for (int i = 0; i < (int)Descriptor.Viseme.Count; i++)
            {
                names[VisemeStart + i] = Descriptor.GetFaceTrackingVisemeInputName((Descriptor.Viseme)i);
            }

            return names;
        }

        private static Dictionary<string, int> CreateInputIndices()
        {
            var indices = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < InputNames.Length; i++)
            {
                indices.Add(InputNames[i], i);
            }

            return indices;
        }
    }
}
#endif
