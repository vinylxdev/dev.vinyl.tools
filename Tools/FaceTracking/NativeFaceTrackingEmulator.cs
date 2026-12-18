// Vinyl - vinyl.dev

using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
#if VINYL_NATIVE_FACE_TRACKING
using UnityEditor.SceneManagement;
using Vinyl.FaceTracking;
using Descriptor = VRC.SDK3.Avatars.Components.VRCAvatarDescriptor;
#endif

namespace Vinyl
{
    public sealed class NativeFaceTrackingEmulator : EditorWindow
    {
        [MenuItem("Tools/Vinyl/VRChat Native Face Tracking Emulator", false, 0)]
        public static void OpenWindow()
        {
            NativeFaceTrackingEmulator window = GetWindow<NativeFaceTrackingEmulator>();
            window.titleContent = new GUIContent("Native Face Tracking");
            window.minSize = new Vector2(460f, 350f);
        }

#if VINYL_NATIVE_FACE_TRACKING
        [SerializeField] private Descriptor avatar;
        [SerializeField] private float[] inputs = new float[FaceTrackingEvaluator.InputNames.Length];
        [SerializeField] private string search = "";
        [SerializeField] private Vector2 scroll;
        [SerializeField] private Vector2 outputScroll;
        [SerializeField] private int selectedTab;
        [SerializeField] private string parameterSearch = "";
        [SerializeField] private Vector2 parameterScroll;
        private static readonly string[] Tabs = { "Inputs", "Parameters", "Outputs" };
        private readonly FaceTrackingParameterMonitor parameterMonitor = new FaceTrackingParameterMonitor();
        private FaceTrackingAnimatorParameters animatorParameters;
        private Descriptor monitoredAvatar;
        private FaceTrackingEvaluator evaluator;
        private FaceTrackingPreview preview;
        private string descriptorJson;
        private int descriptorDirtyCount;
        private string error;
        private double nextRefresh;
        private double nextRepaint;
        private readonly List<ParameterRow> parameterRows = new List<ParameterRow>();
        private int parameterLayoutVersion = -1;
        private string parameterFilter;

        private sealed class ParameterRow
        {
            internal GUIContent Label;
            internal GUIContent Name;
            internal GUIContent Type;
            internal GUIContent Source;
            internal FaceTrackingParameterMonitor.Value Value;
            internal AnimatorControllerParameterType ValueType;
            internal bool bHasColumns;
            internal bool bIsHeading;
        }

        private static readonly GUIContent[] ParameterColumns =
        {
            new GUIContent("Name"), new GUIContent("Type"), new GUIContent("Value"), new GUIContent("Source")
        };

        internal static bool CanEditInputs => Application.isPlaying && EditorApplication.isPlaying
            && EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling;

        private bool CanStartEmulation => CanEditInputs && avatar != null && avatar.enableFaceTracking
            && !EditorUtility.IsPersistent(avatar) && avatar.gameObject.scene.IsValid();

        private void OnEnable()
        {
            EditorApplication.update += UpdatePreview;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload += StopPreview;
            EditorSceneManager.sceneSaving += OnSceneSaving;
            EditorApplication.quitting += StopPreview;
            if (inputs == null || inputs.Length != FaceTrackingEvaluator.InputNames.Length)
            {
                inputs = new float[FaceTrackingEvaluator.InputNames.Length];
            }

            if (avatar == null)
            {
                UseSelection();
            }
        }

        private void OnDisable()
        {
            StopPreview();
            EditorApplication.update -= UpdatePreview;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            AssemblyReloadEvents.beforeAssemblyReload -= StopPreview;
            EditorSceneManager.sceneSaving -= OnSceneSaving;
            EditorApplication.quitting -= StopPreview;
        }

        private void OnPlayModeChanged(PlayModeStateChange state) => StopPreview();
        private void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path) => StopPreview();

        private void UseSelection()
        {
            GameObject selected = Selection.activeGameObject;
            if (selected == null)
            {
                return;
            }

            Descriptor descriptor = selected.GetComponentInParent<Descriptor>();
            if (descriptor == null)
            {
                descriptor = selected.GetComponentInChildren<Descriptor>(true);
            }

            if (descriptor == null)
            {
                return;
            }

            StopPreview();
            avatar = descriptor;
            evaluator = null;
        }

        private void StartPreview()
        {
            if (!CanStartEmulation)
            {
                return;
            }

            StopPreview();
            error = null;
            try
            {
                RefreshDescriptor();
                evaluator.Evaluate(inputs);
                preview = new FaceTrackingPreview(avatar, evaluator, ApplyPreview, GetAnimatorParameters());
                ApplyPreview();
            }
            catch (Exception exception)
            {
                StopPreview();
                error = exception.Message;
                Debug.LogException(exception);
            }
        }

        private void StopPreview()
        {
            preview?.Dispose();
            preview = null;
            Repaint();
            SceneView.RepaintAll();
        }

        private void ResetInputs()
        {
            if (!CanEditInputs)
            {
                return;
            }

            Array.Clear(inputs, 0, inputs.Length);
            ApplyPreview();
        }

        private void RefreshDescriptor()
        {
            evaluator = avatar == null ? null : new FaceTrackingEvaluator(avatar);
            descriptorJson = avatar == null ? null : EditorJsonUtility.ToJson(avatar);
            descriptorDirtyCount = avatar == null ? 0 : EditorUtility.GetDirtyCount(avatar);
        }

        private FaceTrackingAnimatorParameters GetAnimatorParameters()
        {
            if (avatar == null)
            {
                return null;
            }

            if (animatorParameters == null || animatorParameters.Avatar != avatar)
            {
                animatorParameters = new FaceTrackingAnimatorParameters(avatar);
            }

            return animatorParameters;
        }

        private void UpdatePreview()
        {
            if (preview != null && (!Application.isPlaying || avatar == null || !avatar.enableFaceTracking || !avatar.gameObject.scene.IsValid()))
            {
                StopPreview();
                evaluator = null;
            }
            double now = EditorApplication.timeSinceStartup;
            if (avatar != null && now >= nextRefresh)
            {
                nextRefresh = now + 0.5;
                int dirtyCount = EditorUtility.GetDirtyCount(avatar);
                if (evaluator == null || dirtyCount != descriptorDirtyCount)
                {
                    descriptorDirtyCount = dirtyCount;
                    if (evaluator == null || descriptorJson != EditorJsonUtility.ToJson(avatar))
                    {
                        if (preview != null)
                        {
                            StartPreview();
                        }
                        else
                        {
                            RefreshDescriptor();
                        }
                    }
                }
            }
            if ((preview != null || selectedTab == 1 && avatar != null) && now >= nextRepaint)
            {
                nextRepaint = now + 0.1;
                if (selectedTab == 1)
                {
                    CaptureParameters();
                }

                Repaint();
            }
        }

        private void ApplyPreview()
        {
            if (!CanEditInputs || avatar == null || preview == null)
            {
                return;
            }

            try
            {
                evaluator.Evaluate(inputs);
                preview.Apply(evaluator);
            }
            catch (Exception exception)
            {
                StopPreview();
                error = exception.Message;
                Debug.LogException(exception);
            }
        }

        private void OnGUI()
        {
            EditorGUI.BeginChangeCheck();
            var selected = (Descriptor)EditorGUILayout.ObjectField("Avatar Descriptor", avatar, typeof(Descriptor), true);
            if (EditorGUI.EndChangeCheck())
            {
                StopPreview();
                avatar = selected;
                evaluator = null;
                error = null;
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Use Selection"))
                {
                    UseSelection();
                }

                using (new EditorGUI.DisabledScope(!CanEditInputs || preview == null && !CanStartEmulation))
                {
                    if (GUILayout.Button(preview == null ? "Start Emulation" : "Stop Emulation"))
                    {
                        if (preview == null)
                        {
                            StartPreview();
                        }
                        else
                        {
                            StopPreview();
                        }
                    }
                }
                using (new EditorGUI.DisabledScope(!CanEditInputs))
                {
                    if (GUILayout.Button("Reset Inputs"))
                    {
                        ResetInputs();
                    }
                }
            }
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("Enter Play mode to enable emulation controls. Avatar selection and parameter inspection are available in Edit mode.", MessageType.Info);
            }

            if (avatar == null)
            {
                EditorGUILayout.HelpBox("Select a scene avatar with a VRC Avatar Descriptor.", MessageType.Info);
                return;
            }
            selectedTab = GUILayout.Toolbar(selectedTab, Tabs);
            if (selectedTab == 1)
            {
                DrawParameters();
                return;
            }
            if (!avatar.enableFaceTracking)
            {
                EditorGUILayout.HelpBox("Enable Face Tracking in this avatar's descriptor.", MessageType.Warning);
            }

            if (EditorUtility.IsPersistent(avatar))
            {
                EditorGUILayout.HelpBox("Use an avatar in a scene to preview face tracking.", MessageType.Warning);
            }

            if (avatar.visemeDampenMode != Descriptor.VisemeDampenMode.None)
            {
                EditorGUILayout.HelpBox("This preview applies slider strengths directly. The client's Viseme Dampen processing is not simulated.", MessageType.Warning);
            }

            if (!string.IsNullOrEmpty(error))
            {
                EditorGUILayout.HelpBox(error, MessageType.Error);
            }

            if (evaluator == null)
            {
                RefreshDescriptor();
            }

            if (selectedTab == 2)
            {
                DrawOutputs();
                return;
            }

            search = EditorGUILayout.TextField("Search Inputs", search);
            scroll = EditorGUILayout.BeginScrollView(scroll);
            if (evaluator != null)
            {
                foreach (string warning in evaluator.Warnings)
                {
                    EditorGUILayout.HelpBox(warning, MessageType.Warning);
                }

                if (preview != null)
                {
                    foreach (string warning in preview.Warnings)
                    {
                        EditorGUILayout.HelpBox(warning, MessageType.Warning);
                    }
                }
            }
            float previousLabelWidth = EditorGUIUtility.labelWidth;
            EditorGUIUtility.labelWidth = Mathf.Clamp(position.width * 0.5f, 210f, 300f);
            string category = null;
            for (int i = 0; i < inputs.Length; i++)
            {
                string name = FaceTrackingEvaluator.InputNames[i];
                if (!string.IsNullOrEmpty(search) && name.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0)
                {
                    continue;
                }

                string nextCategory = Category(i, name);
                if (nextCategory != category)
                {
                    EditorGUILayout.Space();
                    EditorGUILayout.LabelField(nextCategory, EditorStyles.boldLabel);
                    category = nextCategory;
                }
                bool bIsEnabled = FaceTrackingEvaluator.IsInputEnabled(i, avatar);
                using (new EditorGUI.DisabledScope(!CanEditInputs || !bIsEnabled))
                {
                    EditorGUI.BeginChangeCheck();
                    inputs[i] = EditorGUILayout.Slider(new GUIContent(name, bIsEnabled ? name : "Disabled by this avatar's Use All Tracking Keys or LipSync settings."), inputs[i], 0f, 1f);
                    if (EditorGUI.EndChangeCheck())
                    {
                        ApplyPreview();
                    }
                }
            }
            EditorGUIUtility.labelWidth = previousLabelWidth;
            EditorGUILayout.EndScrollView();
        }

        private void CaptureParameters()
        {
            parameterMonitor.Capture(avatar, GetAnimatorParameters());
            monitoredAvatar = avatar;
            if (!string.IsNullOrEmpty(parameterSearch))
            {
                parameterLayoutVersion = -1;
            }
        }

        private void DrawParameters()
        {
            if (monitoredAvatar != avatar)
            {
                CaptureParameters();
            }

            parameterSearch = EditorGUILayout.TextField("Search Parameters", parameterSearch);
            if (parameterFilter != parameterSearch)
            {
                parameterScroll = Vector2.zero;
            }

            if (parameterLayoutVersion != parameterMonitor.LayoutVersion || parameterFilter != parameterSearch)
            {
                BuildParameterRows();
            }

            // GUILayout still lays out every off-screen control in a scroll view.
            // Reserve the full content height, then draw only visible rows.
            Rect viewport = GUILayoutUtility.GetRect(0f, 100000f, 0f, 100000f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float rowHeight = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
            var content = new Rect(0f, 0f, Mathf.Max(0f, viewport.width - 16f), parameterRows.Count * rowHeight);
            parameterScroll = GUI.BeginScrollView(viewport, parameterScroll, content);
            int first = Mathf.Max(0, Mathf.FloorToInt(parameterScroll.y / rowHeight) - 1);
            int last = Mathf.Min(parameterRows.Count, Mathf.CeilToInt((parameterScroll.y + viewport.height) / rowHeight) + 1);
            for (int i = first; i < last; i++)
            {
                DrawParameterRow(new Rect(0f, i * rowHeight, content.width, EditorGUIUtility.singleLineHeight), parameterRows[i]);
            }

            GUI.EndScrollView();
        }

        private void BuildParameterRows()
        {
            parameterRows.Clear();
            parameterRows.Add(new ParameterRow { Label = new GUIContent("Avatar Parameters (" + parameterMonitor.AvatarValues.Count + ")"), bIsHeading = true });
            parameterRows.Add(new ParameterRow { bHasColumns = true });
            int count = 0;
            foreach (FaceTrackingParameterMonitor.Value parameter in parameterMonitor.AvatarValues)
            {
                if (!IsParameterMatch(parameter))
                {
                    continue;
                }

                AddParameterRow(parameter);
                count++;
            }
            if (count == 0)
            {
                parameterRows.Add(new ParameterRow { Label = new GUIContent("No matching avatar parameters.") });
            }

            parameterRows.Add(new ParameterRow { Label = GUIContent.none });
            parameterRows.Add(new ParameterRow { Label = new GUIContent("Animator Parameters (" + parameterMonitor.AnimatorValues.Count + ")"), bIsHeading = true });
            string source = null;
            count = 0;
            foreach (FaceTrackingParameterMonitor.Value parameter in parameterMonitor.AnimatorValues)
            {
                if (!IsParameterMatch(parameter))
                {
                    continue;
                }

                if (source != parameter.Source)
                {
                    parameterRows.Add(new ParameterRow { Label = GUIContent.none });
                    parameterRows.Add(new ParameterRow { Label = new GUIContent(parameter.Source, parameter.Source), bIsHeading = true });
                    parameterRows.Add(new ParameterRow { bHasColumns = true });
                    source = parameter.Source;
                }
                AddParameterRow(parameter);
                count++;
            }
            if (count == 0)
            {
                parameterRows.Add(new ParameterRow { Label = new GUIContent("No matching animator parameters. Start an avatar emulator or assign a controller.") });
            }

            parameterLayoutVersion = parameterMonitor.LayoutVersion;
            parameterFilter = parameterSearch;
        }

        private void AddParameterRow(FaceTrackingParameterMonitor.Value parameter)
        {
            parameterRows.Add(new ParameterRow
            {
                Value = parameter,
                Name = new GUIContent(parameter.Name, parameter.Name),
                Type = new GUIContent(parameter.Type.ToString()),
                ValueType = parameter.Type,
                Source = new GUIContent()
            });
        }

        private bool IsParameterMatch(FaceTrackingParameterMonitor.Value parameter)
        {
            return string.IsNullOrEmpty(parameterSearch)
                || parameter.Name.IndexOf(parameterSearch, StringComparison.OrdinalIgnoreCase) >= 0
                || parameter.Source.IndexOf(parameterSearch, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void DrawParameterRow(Rect rect, ParameterRow row)
        {
            if (row.Label != null)
            {
                EditorGUI.LabelField(rect, row.Label, row.bIsHeading ? EditorStyles.boldLabel : EditorStyles.label);
                return;
            }
            float nameWidth = Mathf.Max(0f, rect.width - 276f);
            var name = new Rect(rect.x, rect.y, nameWidth, rect.height);
            var type = new Rect(name.xMax, rect.y, 48f, rect.height);
            var value = new Rect(type.xMax, rect.y, 78f, rect.height);
            var source = new Rect(value.xMax, rect.y, 150f, rect.height);
            if (row.bHasColumns)
            {
                EditorGUI.LabelField(name, ParameterColumns[0], EditorStyles.miniBoldLabel);
                EditorGUI.LabelField(type, ParameterColumns[1], EditorStyles.miniBoldLabel);
                EditorGUI.LabelField(value, ParameterColumns[2], EditorStyles.miniBoldLabel);
                EditorGUI.LabelField(source, ParameterColumns[3], EditorStyles.miniBoldLabel);
                return;
            }
            FaceTrackingParameterMonitor.Value parameter = row.Value;
            if (row.ValueType != parameter.Type)
            {
                row.ValueType = parameter.Type;
                row.Type.text = parameter.Type.ToString();
            }
            row.Source.text = parameter.bIsDefault ? "Default (not live)" : parameter.Source;
            row.Source.tooltip = parameter.Source;
            EditorGUI.LabelField(name, row.Name);
            EditorGUI.LabelField(type, row.Type);
            EditorGUI.LabelField(value, parameter.Display);
            EditorGUI.LabelField(source, row.Source, EditorStyles.miniLabel);
        }

        private static string Category(int index, string name)
        {
            if (index >= FaceTrackingEvaluator.VisemeStart)
            {
                return "Visemes";
            }

            if (index == FaceTrackingEvaluator.VoiceIndex)
            {
                return "Voice";
            }

            if (name.StartsWith("Eye", StringComparison.Ordinal))
            {
                return "Eyes";
            }

            if (name.StartsWith("Brow", StringComparison.Ordinal))
            {
                return "Brows";
            }

            if (name.StartsWith("Nasal", StringComparison.Ordinal) || name.StartsWith("Nose", StringComparison.Ordinal))
            {
                return "Nose";
            }

            if (name.StartsWith("Cheek", StringComparison.Ordinal))
            {
                return "Cheeks";
            }

            if (name.StartsWith("Jaw", StringComparison.Ordinal))
            {
                return "Jaw";
            }

            if (name.StartsWith("Lip", StringComparison.Ordinal))
            {
                return "Lips";
            }

            if (name.StartsWith("Mouth", StringComparison.Ordinal))
            {
                return "Mouth";
            }

            if (name.StartsWith("Tongue", StringComparison.Ordinal))
            {
                return "Tongue";
            }

            return "Throat and Neck";
        }

        private void DrawOutputs()
        {
            if (evaluator == null)
            {
                return;
            }

            if (preview == null)
            {
                evaluator.Evaluate(inputs);
            }

            outputScroll = EditorGUILayout.BeginScrollView(outputScroll);
            EditorGUILayout.LabelField("Calculated Outputs", EditorStyles.boldLabel);
            foreach (KeyValuePair<string, float> output in evaluator.AnimatorValues)
            {
                EditorGUILayout.LabelField(output.Key, output.Value.ToString("0.000") + (preview != null && preview.IsForwarded(output.Key) ? "  (forwarded)" : "  (no running target)"));
            }

            foreach (KeyValuePair<string, float> output in evaluator.SetWeights)
            {
                EditorGUILayout.LabelField("Set: " + output.Key, output.Value.ToString("0.000"));
            }

            foreach (KeyValuePair<string, float> output in evaluator.BlendshapeValues)
            {
                EditorGUILayout.LabelField("Shape: " + output.Key, (output.Value * 100f).ToString("0.00"));
            }

            EditorGUILayout.EndScrollView();
        }
#else
        private void OnGUI()
        {
            EditorGUILayout.HelpBox("VRChat Native Face Tracking requires VRChat Avatars SDK 3.10.6 or newer. Update the SDK in VCC or ALCOM to use this emulator.", MessageType.Info);
        }
#endif
    }
}
