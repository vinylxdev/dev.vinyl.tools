// Vinyl - vinyl.dev

using UnityEditor;
using UnityEngine;

#if UNITY_EDITOR
namespace Vinyl
{
    public class SkinnedMeshUpdater : EditorWindow
    {
        private SkinnedMeshRenderer targetMesh;
        private Transform rootBone;
        private bool bIncludeInactive;

        private readonly GUIContent statusContent = new GUIContent("Waiting...");
        private string statusText = "Waiting...";
        private Vector2 scrollPosition = Vector2.zero;

        [MenuItem("Tools/Vinyl/Skinned Mesh Updater", false, 0)]
        public static void OpenWindow()
        {
            SkinnedMeshUpdater window = GetWindow<SkinnedMeshUpdater>();
            window.titleContent = new GUIContent("Skinned Mesh Updater");
        }

        private void OnGUI()
        {
            targetMesh = EditorGUILayout.ObjectField("Target", targetMesh, typeof(SkinnedMeshRenderer), true) as SkinnedMeshRenderer;
            rootBone = EditorGUILayout.ObjectField("RootBone", rootBone, typeof(Transform), true) as Transform;

            bIncludeInactive = EditorGUILayout.Toggle("Include Inactive", bIncludeInactive);

            GUI.enabled = (targetMesh != null && rootBone != null);
            if (!GUI.enabled)
            {
                statusText = "Add a target SkinnedMeshRenderer and a root bone.";
            }

            if (GUILayout.Button("Update Skinned Mesh Renderer"))
            {
                ProcessBones();
            }

            statusContent.text = statusText;
            EditorStyles.label.wordWrap = true;

            scrollPosition = GUILayout.BeginScrollView(scrollPosition, false, true);
            GUILayout.Label(statusContent);
            GUILayout.EndScrollView();
        }

        private void ProcessBones()
        {
            statusText = "Processing bones..." + System.Environment.NewLine;

            string rootName = targetMesh.rootBone != null ? targetMesh.rootBone.name : "";
            Transform newRoot = null;

            var newBones = new Transform[targetMesh.bones.Length];
            Transform[] existingBones = rootBone.GetComponentsInChildren<Transform>(bIncludeInactive);
            int missingBones = 0;

            for (int index = 0; index < targetMesh.bones.Length; index++)
            {
                if (targetMesh.bones[index] == null)
                {
                    statusText += System.Environment.NewLine;
                    statusText += "WARNING: Do not delete the old bones before the skinned mesh is processed!";
                    Debug.Log("WARNING: Do not delete the old bones before the skinned mesh is processed!");

                    missingBones++;

                    continue;
                }

                string boneName = targetMesh.bones[index].name;
                bool bFound = false;

                foreach (Transform newBone in existingBones)
                {
                    if (newBone.name == rootName)
                    {
                        newRoot = newBone;
                    }

                    if (newBone.name == boneName)
                    {
                        statusText += System.Environment.NewLine;
                        statusText += "Found bone: " + newBone.name;

                        newBones[index] = newBone;
                        bFound = true;
                    }
                }

                if (!bFound)
                {
                    statusText += System.Environment.NewLine;
                    statusText += "Missing bone: " + boneName;
                    Debug.Log("Missing bone: " + boneName);

                    missingBones++;
                }
            }

            targetMesh.bones = newBones;
            statusText += System.Environment.NewLine;
            statusText += System.Environment.NewLine;
            statusText += "Done! Missing bones: " + missingBones;

            if (newRoot != null)
            {
                statusText += System.Environment.NewLine;
                statusText += System.Environment.NewLine;
                statusText += "Setting " + rootName + " as root bone.";

                targetMesh.rootBone = newRoot;
            }
        }
    }
}
#endif // UNITY_EDITOR
