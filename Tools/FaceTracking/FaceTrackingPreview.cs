// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;

namespace Vinyl.FaceTracking
{
    internal sealed class FaceTrackingPreview : IDisposable
    {
        private sealed class Shape
        {
            internal SkinnedMeshRenderer Renderer;
            internal Mesh Mesh;
            internal int Index;
            internal string Name;
            internal float Original;
        }

        private sealed class Parameter
        {
            internal Animator Animator;
            internal RuntimeAnimatorController Controller;
            internal AnimatorControllerPlayable Playable;
            internal bool bUsesPlayable;
            internal int Hash;
            internal AnimatorControllerParameterType Type;
            internal float Original;
            internal bool bWasHigh;
            internal bool bIsActive;
            internal FaceTrackingAnimatorParameters.Binding Binding;
            internal bool IsValid => Binding.IsValid;

            internal float Read() => FaceTrackingAnimatorParameters.Read(Animator, Playable, bUsesPlayable, Hash, Type);

            internal void Write(float value, bool bRestore = false)
            {
                switch (Type)
                {
                    case AnimatorControllerParameterType.Float:
                        if (bUsesPlayable)
                        {
                            Playable.SetFloat(Hash, value);
                        }
                        else
                        {
                            Animator.SetFloat(Hash, value);
                        }

                        break;
                    case AnimatorControllerParameterType.Int:
                        if (bUsesPlayable)
                        {
                            Playable.SetInteger(Hash, (int)value);
                        }
                        else
                        {
                            Animator.SetInteger(Hash, (int)value);
                        }

                        break;
                    case AnimatorControllerParameterType.Bool:
                        if (bUsesPlayable)
                        {
                            Playable.SetBool(Hash, value > 0.5f);
                        }
                        else
                        {
                            Animator.SetBool(Hash, value > 0.5f);
                        }

                        break;
                    case AnimatorControllerParameterType.Trigger:
                        bool bIsHigh = value > 0.5f;
                        if (bIsHigh && (!bWasHigh || bRestore))
                        {
                            if (bUsesPlayable)
                            {
                                Playable.SetTrigger(Hash);
                            }
                            else
                            {
                                Animator.SetTrigger(Hash);
                            }
                        }
                        else if (!bIsHigh)
                        {
                            if (bUsesPlayable)
                            {
                                Playable.ResetTrigger(Hash);
                            }
                            else
                            {
                                Animator.ResetTrigger(Hash);
                            }
                        }
                        bWasHigh = bIsHigh;
                        break;
                }
            }
        }

        private readonly Descriptor descriptor;
        private readonly List<Shape> shapes = new List<Shape>();
        private readonly Dictionary<string, List<Parameter>> parameters = new Dictionary<string, List<Parameter>>(StringComparer.Ordinal);
        private readonly HashSet<string> forwarded = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> controlledParameters = new HashSet<string>(StringComparer.Ordinal);
        private readonly FaceTrackingAnimatorParameters animatorParameters;
        private int parameterVersion = -1;
        private AnimationModeDriver driver;
        private NativeFaceTrackingUpdater updater;
        private bool bIsDisposed;
        internal readonly List<string> Warnings = new List<string>();

        internal FaceTrackingPreview(
            Descriptor descriptor,
            FaceTrackingEvaluator evaluator,
            Action tick,
            FaceTrackingAnimatorParameters animatorParameters = null)
        {
            this.descriptor = descriptor;
            this.animatorParameters = animatorParameters ?? new FaceTrackingAnimatorParameters(descriptor);
            this.animatorParameters.Refresh(true);
            foreach (string name in evaluator.AnimatorValues.Keys)
            {
                controlledParameters.Add(name);
            }

            controlledParameters.Add("UserEyeTracking");
            controlledParameters.Add("UserFaceTracking");
            try
            {
                if (!Application.isPlaying)
                {
                    if (AnimationMode.InAnimationMode())
                    {
                        throw new InvalidOperationException("Stop the current Animation window or other animation preview first.");
                    }

                    driver = ScriptableObject.CreateInstance<AnimationModeDriver>();
                    driver.hideFlags = HideFlags.HideAndDontSave;
                    AnimationMode.StartAnimationMode(driver);
                }
                var renderers = new HashSet<SkinnedMeshRenderer>();
                var paths = new HashSet<string>(StringComparer.Ordinal);
                if (descriptor.faceTrackingMeshes != null)
                {
                    for (int i = 0; i < Math.Min(16, descriptor.faceTrackingMeshes.Count); i++)
                    {
                        SkinnedMeshRenderer renderer = descriptor.faceTrackingMeshes[i];
                        if (renderer == null || renderer.sharedMesh == null || !renderers.Add(renderer))
                        {
                            continue;
                        }

                        if (!renderer.transform.IsChildOf(descriptor.transform) && renderer.transform != descriptor.transform)
                        {
                            Warnings.Add("Face tracking mesh '" + renderer.name + "' is outside the avatar and was skipped.");
                            continue;
                        }
                        string path = AnimationUtility.CalculateTransformPath(renderer.transform, descriptor.transform);
                        if (!paths.Add(path))
                        {
                            Warnings.Add("Duplicate face tracking mesh path '" + path + "' was skipped.");
                            continue;
                        }
                        foreach (KeyValuePair<string, float> output in evaluator.BlendshapeValues)
                        {
                            int index = renderer.sharedMesh.GetBlendShapeIndex(output.Key);
                            if (index < 0)
                            {
                                continue;
                            }

                            shapes.Add(new Shape
                            {
                                Renderer = renderer,
                                Mesh = renderer.sharedMesh,
                                Index = index,
                                Name = output.Key,
                                Original = renderer.GetBlendShapeWeight(index)
                            });
                        }
                    }
                }

                foreach (KeyValuePair<string, float> output in evaluator.BlendshapeValues)
                {
                    if (!shapes.Exists(shape => shape.Name == output.Key))
                    {
                        Warnings.Add("Blendshape '" + output.Key + "' was not found on the configured meshes.");
                    }
                }

                if ((descriptor.faceTrackingMeshes?.Count ?? 0) > 16)
                {
                    Warnings.Add("Only the first 16 face tracking meshes are used.");
                }

                if (Application.isPlaying)
                {
                    updater = new NativeFaceTrackingUpdater(tick);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        internal void Apply(FaceTrackingEvaluator evaluator)
        {
            if (bIsDisposed || descriptor == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                DiscoverParameters();
                forwarded.Clear();
                foreach (KeyValuePair<string, float> output in evaluator.AnimatorValues)
                {
                    if (!parameters.TryGetValue(output.Key, out List<Parameter> targets))
                    {
                        continue;
                    }

                    foreach (Parameter target in targets)
                    {
                        if (target.bIsActive && target.IsValid)
                        {
                            target.Write(output.Value);
                            forwarded.Add(output.Key);
                        }
                    }
                }
                WriteTrackingFlag("UserEyeTracking");
                WriteTrackingFlag("UserFaceTracking");
            }
            if (driver != null)
            {
                AnimationMode.BeginSampling();
            }

            try
            {
                foreach (Shape shape in shapes)
                {
                    if (shape.Renderer == null || shape.Renderer.sharedMesh != shape.Mesh)
                    {
                        continue;
                    }

                    if (!evaluator.BlendshapeValues.TryGetValue(shape.Name, out float value))
                    {
                        continue;
                    }

                    if (driver != null)
                    {
                        string property = "blendShape." + shape.Name;
                        AnimationMode.AddPropertyModification(
                            EditorCurveBinding.FloatCurve(AnimationUtility.CalculateTransformPath(shape.Renderer.transform, descriptor.transform), typeof(SkinnedMeshRenderer), property),
                            new PropertyModification { target = shape.Renderer, propertyPath = property, value = shape.Original.ToString(CultureInfo.InvariantCulture) }, true);
                    }
                    shape.Renderer.SetBlendShapeWeight(shape.Index, value * 100f);
                }
            }
            finally
            {
                if (driver != null)
                {
                    AnimationMode.EndSampling();
                }
            }
        }

        internal bool IsForwarded(string name) => forwarded.Contains(name);

        private void WriteTrackingFlag(string name)
        {
            if (!parameters.TryGetValue(name, out List<Parameter> targets))
            {
                return;
            }

            foreach (Parameter target in targets)
            {
                if (target.bIsActive && target.IsValid)
                {
                    target.Write(1f);
                }
            }
        }

        private void DiscoverParameters()
        {
            animatorParameters.Refresh();
            if (parameterVersion == animatorParameters.Version)
            {
                return;
            }

            foreach (List<Parameter> targets in parameters.Values)
            {
                foreach (Parameter target in targets)
                {
                    target.bIsActive = false;
                }
            }

            foreach (FaceTrackingAnimatorParameters.Binding binding in animatorParameters.Bindings)
            {
                Register(binding);
            }

            parameterVersion = animatorParameters.Version;
        }

        private void Register(FaceTrackingAnimatorParameters.Binding binding)
        {
            Animator animator = binding.Animator;
            AnimatorControllerPlayable playable = binding.Playable;
            bool bUsesPlayable = binding.bUsesPlayable;
            AnimatorControllerParameter definition = binding.Definition;
            if (!controlledParameters.Contains(definition.name))
            {
                return;
            }

            if (!parameters.TryGetValue(definition.name, out List<Parameter> targets))
            {
                parameters.Add(definition.name, targets = new List<Parameter>());
            }

            targets.RemoveAll(target => !target.IsValid);
            foreach (Parameter target in targets)
            {
                if (target.bUsesPlayable == bUsesPlayable && (bUsesPlayable ? target.Playable.Equals(playable) : target.Animator == animator))
                {
                    target.bIsActive = true;
                    target.Binding = binding;
                    return;
                }
            }

            var parameter = new Parameter
            {
                Animator = animator,
                Controller = animator.runtimeAnimatorController,
                Playable = playable,
                bUsesPlayable = bUsesPlayable,
                Hash = definition.nameHash,
                Type = definition.type,
                bIsActive = true,
                Binding = binding
            };
            parameter.Original = parameter.Read();
            parameter.bWasHigh = parameter.Original > 0.5f;
            targets.Add(parameter);
        }

        public void Dispose()
        {
            if (bIsDisposed)
            {
                return;
            }

            bIsDisposed = true;
            updater?.Dispose();
            foreach (List<Parameter> targets in parameters.Values)
            {
                foreach (Parameter parameter in targets)
                {
                    if (parameter.Binding.CanRestore)
                    {
                        parameter.Write(parameter.Original, true);
                    }
                }
            }

            if (driver != null)
            {
                AnimationMode.StopAnimationMode(driver);
                UnityEngine.Object.DestroyImmediate(driver);
            }
            foreach (Shape shape in shapes)
            {
                if (shape.Renderer != null && shape.Renderer.sharedMesh == shape.Mesh)
                {
                    shape.Renderer.SetBlendShapeWeight(shape.Index, shape.Original);
                }
            }
        }
    }
}
#endif
