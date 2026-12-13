using MisterGames.Common.Save;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace MisterGames.Common.Editor.Save {

    [CustomEditor(typeof(AppStorageProfiles))]
    public sealed class AppStorageProfilesEditor : UnityEditor.Editor {

        public override void OnInspectorGUI() {
            DrawDefaultInspector();

            var profiles = (AppStorageProfiles) target;
            var activeProfile = BuildProfile.GetActiveBuildProfile();
            string rawScope = profiles.GetRawScope(activeProfile);
            string scope = profiles.GetScope(activeProfile);
            string appliedScope = AppStorage.Scope;

            if (!AppStorageProfiles.IsValidScope(rawScope)) {
                EditorGUILayout.HelpBox($"Scope [{rawScope}] of the active build profile contains invalid characters, default scope is used.", MessageType.Error);
            }

            if (scope == appliedScope) return;

            EditorGUILayout.HelpBox($"Scope of the active build profile is changed: [{appliedScope}] -> [{scope}]. Press Apply to save the asset and use the new scope.", MessageType.Warning);

            if (GUILayout.Button("Apply")) {
                AssetDatabase.SaveAssetIfDirty(profiles);
                AppStorageEditor.Refresh();
            }
        }
    }

}
