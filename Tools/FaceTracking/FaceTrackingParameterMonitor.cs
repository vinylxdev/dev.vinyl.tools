// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using VRC.SDK3.Avatars.ScriptableObjects;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;

namespace Vinyl.FaceTracking
{
    internal sealed class FaceTrackingParameterMonitor
    {
        internal sealed class Value
        {
            internal string Name;
            internal string Source;
            internal AnimatorControllerParameterType Type;
            internal float Current;
            internal bool bIsLive;
            internal bool bIsDefault;
            internal bool bIsMixed;
            private string display;
            private float displayedValue;
            private int displayedFlags = -1;
            internal string Display
            {
                get
                {
                    int flags = (int)Type * 8 + (bIsMixed ? 4 : 0) + (bIsLive ? 2 : 0) + (bIsDefault ? 1 : 0);
                    if (flags != displayedFlags || !Current.Equals(displayedValue))
                    {
                        display = bIsMixed ? "Mixed" : !bIsLive && !bIsDefault ? "—"
                            : Type == AnimatorControllerParameterType.Bool || Type == AnimatorControllerParameterType.Trigger
                                ? (Current != 0f ? "true" : "false") : Current.ToString("0.######");
                        displayedFlags = flags;
                        displayedValue = Current;
                    }
                    return display;
                }
            }
        }

        private sealed class AvatarLink
        {
            internal Value Value;
            internal List<Value> Matches;
            internal AnimatorControllerParameterType DeclaredType;
            internal float Default;
            internal bool bHasDefault;
            internal bool bInferType;
        }

        internal readonly List<Value> AvatarValues = new List<Value>();
        internal readonly List<Value> AnimatorValues = new List<Value>();
        internal int LayoutVersion { get; private set; }

        private readonly List<(FaceTrackingAnimatorParameters.Binding binding, Value value)> readers = new List<(FaceTrackingAnimatorParameters.Binding, Value)>();
        private readonly Dictionary<string, List<Value>> byName = new Dictionary<string, List<Value>>(StringComparer.Ordinal);
        private readonly List<AvatarLink> avatarLinks = new List<AvatarLink>();
        private readonly List<(RuntimeAnimatorController controller, int dirty)> defaultControllers = new List<(RuntimeAnimatorController, int)>();
        private FaceTrackingAnimatorParameters parameters;
        private VRCExpressionParameters expressions;
        private int sourceVersion = -1;
        private int avatarDirty;
        private int expressionDirty;
        private bool bWasPlaying;

        internal void Capture(Descriptor avatar, FaceTrackingAnimatorParameters sharedParameters = null)
        {
            if (avatar == null)
            {
                if (AvatarValues.Count != 0 || AnimatorValues.Count != 0)
                {
                    LayoutVersion++;
                }

                AvatarValues.Clear();
                AnimatorValues.Clear();
                readers.Clear();
                avatarLinks.Clear();
                parameters = null;
                return;
            }
            if (parameters == null || parameters.Avatar != avatar || sharedParameters != null && parameters != sharedParameters)
            {
                parameters = sharedParameters ?? new FaceTrackingAnimatorParameters(avatar);
                sourceVersion = -1;
            }
            parameters.Refresh();
            int dirty = EditorUtility.GetDirtyCount(avatar);
            int exprDirty = avatar.expressionParameters != null ? EditorUtility.GetDirtyCount(avatar.expressionParameters) : 0;
            bool bRebuild = sourceVersion != parameters.Version || avatarDirty != dirty || expressions != avatar.expressionParameters
                || expressionDirty != exprDirty || bWasPlaying != Application.isPlaying;
            foreach ((RuntimeAnimatorController controller, int dirty) tracked in defaultControllers)
            {
                if (tracked.controller == null || EditorUtility.GetDirtyCount(tracked.controller) != tracked.dirty)
                {
                    bRebuild = true;
                }
            }

            if (bRebuild)
            {
                Rebuild(avatar);
                sourceVersion = parameters.Version;
                avatarDirty = dirty;
                expressions = avatar.expressionParameters;
                expressionDirty = exprDirty;
                bWasPlaying = Application.isPlaying;
                LayoutVersion++;
            }

            // Values change independently of the controller layout.
            // Read them into the same rows, then combine matching avatar parameters through a name index.
            string lastSource = null;
            bool bIsSourceLive = false;
            foreach ((FaceTrackingAnimatorParameters.Binding binding, Value value) reader in readers)
            {
                if (!ReferenceEquals(lastSource, reader.binding.Source))
                {
                    lastSource = reader.binding.Source;
                    bIsSourceLive = reader.binding.IsValid;
                }
                reader.value.bIsLive = bIsSourceLive;
                if (reader.value.bIsLive)
                {
                    reader.value.Current = reader.binding.Read();
                }
            }
            foreach (AvatarLink link in avatarLinks)
            {
                UpdateAvatarValue(link);
            }
        }

        private void Rebuild(Descriptor avatar)
        {
            AvatarValues.Clear();
            AnimatorValues.Clear();
            readers.Clear();
            byName.Clear();
            avatarLinks.Clear();
            defaultControllers.Clear();
            var liveAnimators = new HashSet<Animator>();
            foreach (FaceTrackingAnimatorParameters.Binding binding in parameters.Bindings)
            {
                AnimatorControllerParameter definition = binding.Definition;
                var value = new Value { Name = definition.name, Type = definition.type, Source = binding.Source, bIsLive = true };
                AnimatorValues.Add(value);
                readers.Add((binding, value));
                if (!byName.TryGetValue(value.Name, out List<Value> matches))
                {
                    byName.Add(value.Name, matches = new List<Value>());
                }

                matches.Add(value);
                liveAnimators.Add(binding.Animator);
            }
            foreach (Animator animator in parameters.Animators)
            {
                if (liveAnimators.Contains(animator))
                {
                    continue;
                }

                string path = AnimationUtility.CalculateTransformPath(animator.transform, avatar.transform);
                AddDefaults(animator.runtimeAnimatorController, (string.IsNullOrEmpty(path) ? avatar.name : path) + " / Animator");
            }
            if (!Application.isPlaying || liveAnimators.Count == 0)
            {
                AddLayerDefaults(avatar.baseAnimationLayers);
                AddLayerDefaults(avatar.specialAnimationLayers);
            }
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (avatar.expressionParameters != null && avatar.expressionParameters.parameters != null)
            {
                foreach (VRCExpressionParameters.Parameter parameter in avatar.expressionParameters.parameters)
                {
                    if (parameter == null || string.IsNullOrEmpty(parameter.name) || !names.Add(parameter.name))
                    {
                        continue;
                    }

                    AnimatorControllerParameterType type = parameter.valueType == VRCExpressionParameters.ValueType.Float ? AnimatorControllerParameterType.Float
                                            : parameter.valueType == VRCExpressionParameters.ValueType.Int ? AnimatorControllerParameterType.Int : AnimatorControllerParameterType.Bool;
                    AddAvatarValue(parameter.name, type, parameter.defaultValue, true);
                }
            }

            if (avatar.faceTrackingParameterBehaviors != null)
            {
                foreach (Descriptor.FaceTrackingParameterBehavior behavior in avatar.faceTrackingParameterBehaviors)
                {
                    if (behavior != null && behavior.targetMode == Descriptor.ParameterBehaviorTargetMode.ForwardToAnimator
                                        && !string.IsNullOrEmpty(behavior.outputParameterName) && names.Add(behavior.outputParameterName))
                    {
                        AddAvatarValue(behavior.outputParameterName, AnimatorControllerParameterType.Float, 0f, false, true);
                    }
                }
            }

            foreach (string name in new[] { "UserEyeTracking", "UserFaceTracking" })
            {
                if (names.Add(name))
                {
                    AddAvatarValue(name, AnimatorControllerParameterType.Bool, 0f, false);
                }
            }

            AvatarValues.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            AnimatorValues.Sort((a, b) =>
            {
                int source = StringComparer.Ordinal.Compare(a.Source, b.Source);
                return source != 0 ? source : StringComparer.Ordinal.Compare(a.Name, b.Name);
            });
        }

        private void AddAvatarValue(
            string name,
            AnimatorControllerParameterType type,
            float fallback,
            bool bHasDefault,
            bool bInferType = false)
        {
            var value = new Value { Name = name, Type = type };
            byName.TryGetValue(name, out List<Value> matches);
            avatarLinks.Add(new AvatarLink
            {
                Value = value,
                Matches = matches,
                DeclaredType = type,
                Default = fallback,
                bHasDefault = bHasDefault,
                bInferType = bInferType
            });
            AvatarValues.Add(value);
        }

        private static void UpdateAvatarValue(AvatarLink link)
        {
            Value result = link.Value;
            result.Type = link.DeclaredType;
            result.Current = link.Default;
            result.bIsDefault = link.bHasDefault;
            result.bIsLive = result.bIsMixed = false;
            result.Source = link.bHasDefault ? "Expression default" : "No running target";
            if (link.Matches == null)
            {
                return;
            }

            foreach (Value parameter in link.Matches)
            {
                if (!parameter.bIsLive)
                {
                    continue;
                }

                if (!result.bIsLive && link.bInferType)
                {
                    result.Type = parameter.Type;
                }

                if (result.bIsLive && result.Current != parameter.Current || parameter.Type != result.Type)
                {
                    result.bIsMixed = true;
                }

                if (result.bIsLive)
                {
                    continue;
                }

                result.Current = parameter.Current;
                result.Source = parameter.Source;
                result.bIsLive = true;
                result.bIsDefault = false;
            }
            if (result.bIsMixed)
            {
                result.Source = "Values or types differ; see animators below";
            }
        }

        private void AddLayerDefaults(Descriptor.CustomAnimLayer[] layers)
        {
            if (layers == null)
            {
                return;
            }

            foreach (Descriptor.CustomAnimLayer layer in layers)
            {
                if (!layer.isDefault)
                {
                    AddDefaults(layer.animatorController, "Descriptor / " + layer.type);
                }
            }
        }

        private void AddDefaults(RuntimeAnimatorController runtimeController, string source)
        {
            var visited = new HashSet<RuntimeAnimatorController>();
            while (runtimeController != null && visited.Add(runtimeController))
            {
                defaultControllers.Add((runtimeController, EditorUtility.GetDirtyCount(runtimeController)));
                if (runtimeController is AnimatorOverrideController overrides)
                {
                    runtimeController = overrides.runtimeAnimatorController;
                }
                else
                {
                    break;
                }
            }
            if (!(runtimeController is AnimatorController controller))
            {
                return;
            }

            string label = source + " / " + controller.name;
            foreach (AnimatorControllerParameter parameter in controller.parameters)
            {
                AnimatorValues.Add(new Value
                {
                    Name = parameter.name,
                    Type = parameter.type,
                    Source = label,
                    bIsDefault = true,
                    Current = parameter.type == AnimatorControllerParameterType.Float ? parameter.defaultFloat
                                    : parameter.type == AnimatorControllerParameterType.Int ? parameter.defaultInt : parameter.defaultBool ? 1f : 0f
                });
            }
        }
    }
}
#endif
