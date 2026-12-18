// Vinyl - vinyl.dev

#if VINYL_NATIVE_FACE_TRACKING
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;

namespace Vinyl.FaceTracking
{
    // Keep controller definitions out of the per-frame path.
    // Periodic discovery detects new graphs/controllers without allocating one parameter object per frame.
    internal sealed class FaceTrackingAnimatorParameters
    {
        internal sealed class Binding
        {
            internal Animator Animator;
            internal RuntimeAnimatorController Controller;
            internal AnimatorControllerPlayable Playable;
            internal AnimationPlayableOutput Output;
            internal bool bUsesPlayable;
            internal AnimatorControllerParameter Definition;
            internal int Hash;
            internal string Source;
            internal bool CanRestore => Animator != null
                && (bUsesPlayable ? Playable.IsValid() && Output.IsOutputValid() && Output.GetTarget() == Animator
                    : Animator.runtimeAnimatorController == Controller);
            internal bool IsValid => CanRestore && Animator.isActiveAndEnabled && (bUsesPlayable || Animator.isInitialized);
            internal float Read() => FaceTrackingAnimatorParameters.Read(Animator, Playable, bUsesPlayable, Hash, Definition.type);
        }

        private struct Source
        {
            internal Animator Animator;
            internal RuntimeAnimatorController Controller;
            internal AnimatorControllerPlayable Playable;
            internal AnimationPlayableOutput Output;
            internal bool bUsesPlayable;
            internal bool bIsLive;
            internal int Count;
            internal int DirtyCount;
            internal bool IsMatch(Source other) => Animator == other.Animator && Controller == other.Controller
                && Playable.Equals(other.Playable) && Output.Equals(other.Output) && bUsesPlayable == other.bUsesPlayable && bIsLive == other.bIsLive
                && Count == other.Count && DirtyCount == other.DirtyCount;
        }

        internal readonly Descriptor Avatar;
        internal readonly List<Binding> Bindings = new List<Binding>();
        internal readonly List<Animator> Animators = new List<Animator>();
        internal int Version { get; private set; }

        private readonly List<Animator> scannedAnimators = new List<Animator>();
        private readonly List<Source> sources = new List<Source>();
        private readonly List<Source> scannedSources = new List<Source>();
        private readonly HashSet<Playable> visited = new HashSet<Playable>();
        private double nextDiscovery;

        internal FaceTrackingAnimatorParameters(Descriptor avatar)
        {
            Avatar = avatar;
        }

        internal void Refresh(bool bForce = false)
        {
            double now = EditorApplication.timeSinceStartup;
            if (!bForce && now < nextDiscovery)
            {
                return;
            }

            nextDiscovery = now + 0.5;
            scannedAnimators.Clear();
            scannedSources.Clear();
            visited.Clear();
            if (Avatar != null)
            {
                Avatar.GetComponentsInChildren(true, scannedAnimators);
                foreach (Animator animator in scannedAnimators)
                {
                    RuntimeAnimatorController controller = animator.runtimeAnimatorController;
                    if (controller == null)
                    {
                        continue;
                    }

                    bool bIsLive = Application.isPlaying && animator.isActiveAndEnabled && animator.isInitialized;
                    scannedSources.Add(new Source
                    {
                        Animator = animator,
                        Controller = controller,
                        bIsLive = bIsLive,
                        Count = bIsLive ? animator.parameterCount : 0,
                        DirtyCount = EditorUtility.GetDirtyCount(controller)
                    });
                }
                if (Application.isPlaying)
                {
                    foreach (PlayableGraph graph in UnityEditor.Playables.Utility.GetAllGraphs())
                    {
                        if (!graph.IsValid())
                        {
                            continue;
                        }

                        for (int i = 0; i < graph.GetOutputCount(); i++)
                        {
                            PlayableOutput output = graph.GetOutput(i);
                            if (output.GetPlayableOutputType() != typeof(AnimationPlayableOutput))
                            {
                                continue;
                            }

                            Animator animator = ((AnimationPlayableOutput)output).GetTarget();
                            if (animator == null || !animator.isActiveAndEnabled || !animator.transform.IsChildOf(Avatar.transform))
                            {
                                continue;
                            }

                            VisitPlayable(animator, (AnimationPlayableOutput)output, output.GetSourcePlayable());
                        }
                    }
                }
            }

            bool bHasChanged = Version == 0 || sources.Count != scannedSources.Count || Animators.Count != scannedAnimators.Count;
            for (int i = 0; !bHasChanged && i < sources.Count; i++)
            {
                bHasChanged = !sources[i].IsMatch(scannedSources[i]);
            }

            for (int i = 0; !bHasChanged && i < Animators.Count; i++)
            {
                bHasChanged = Animators[i] != scannedAnimators[i];
            }

            if (!bHasChanged)
            {
                return;
            }

            sources.Clear();
            sources.AddRange(scannedSources);
            Animators.Clear();
            Animators.AddRange(scannedAnimators);
            Bindings.Clear();
            for (int index = 0; index < sources.Count; index++)
            {
                Source source = sources[index];
                if (!source.bIsLive)
                {
                    continue;
                }

                string path = AnimationUtility.CalculateTransformPath(source.Animator.transform, Avatar.transform);
                if (string.IsNullOrEmpty(path))
                {
                    path = Avatar.name;
                }

                string label = source.bUsesPlayable
                                    ? path + " / " + source.Playable.GetGraph().GetEditorName() + " / Playable " + (index + 1)
                                    : path + " / " + source.Controller.name + " / Animator";
                for (int i = 0; i < source.Count; i++)
                {
                    AnimatorControllerParameter definition = source.bUsesPlayable ? source.Playable.GetParameter(i) : source.Animator.GetParameter(i);
                    Bindings.Add(new Binding
                    {
                        Animator = source.Animator,
                        Controller = source.Controller,
                        Playable = source.Playable,
                        Output = source.Output,
                        bUsesPlayable = source.bUsesPlayable,
                        Source = label,
                        Definition = definition,
                        Hash = definition.nameHash
                    });
                }
            }
            Version++;
        }

        private void VisitPlayable(Animator animator, AnimationPlayableOutput output, Playable playable)
        {
            if (!playable.IsValid() || !visited.Add(playable))
            {
                return;
            }

            if (playable.GetPlayableType() == typeof(AnimatorControllerPlayable))
            {
                var controller = (AnimatorControllerPlayable)playable;
                scannedSources.Add(new Source
                {
                    Animator = animator,
                    Playable = controller,
                    Output = output,
                    bUsesPlayable = true,
                    bIsLive = true,
                    Count = controller.GetParameterCount()
                });
            }
            for (int i = 0; i < playable.GetInputCount(); i++)
            {
                VisitPlayable(animator, output, playable.GetInput(i));
            }
        }

        internal static float Read(
            Animator animator,
            AnimatorControllerPlayable playable,
            bool bUsesPlayable,
            int hash,
            AnimatorControllerParameterType type)
        {
            switch (type)
            {
                case AnimatorControllerParameterType.Float:
                    return bUsesPlayable ? playable.GetFloat(hash) : animator.GetFloat(hash);
                case AnimatorControllerParameterType.Int:
                    return bUsesPlayable ? playable.GetInteger(hash) : animator.GetInteger(hash);
                default:
                    return (bUsesPlayable ? playable.GetBool(hash) : animator.GetBool(hash)) ? 1f : 0f;
            }
        }
    }
}
#endif
