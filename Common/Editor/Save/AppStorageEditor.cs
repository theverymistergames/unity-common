using MisterGames.Common.Save;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace MisterGames.Common.Editor.Save {

    [InitializeOnLoad]
    public static class AppStorageEditor {

        private const string LastScopeKey = "MisterGames.AppStorage.LastScope";

        static AppStorageEditor() {
            BuildProfile.activeProfileChanged -= OnActiveProfileChanged;
            BuildProfile.activeProfileChanged += OnActiveProfileChanged;

            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

            Refresh();

            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }

        public static string GetActiveScope() {
            var profiles = FindProfiles();
            if (profiles == null) return string.Empty;

            var activeProfile = BuildProfile.GetActiveBuildProfile();
            string rawScope = profiles.GetRawScope(activeProfile);

            if (!AppStorageProfiles.IsValidScope(rawScope)) {
                Debug.LogError($"{nameof(AppStorageEditor)}: scope [{rawScope}] of build profile [{activeProfile.name}] contains invalid characters, default scope is used.");
            }

            return profiles.GetScope(activeProfile);
        }

        public static void Refresh() {
            string scope = GetActiveScope();
            AppStorage.SetScope(scope);

            if (SessionState.GetString(LastScopeKey, string.Empty) == scope) return;

            SessionState.SetString(LastScopeKey, scope);
            Debug.Log($"{nameof(AppStorageEditor)}: scope [{scope}], persistent data path [{AppStorage.PersistentDataPath}].");
        }

        private static void OnActiveProfileChanged(BuildProfile previous, BuildProfile current) {
            Refresh();
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange change) {
            if (change == PlayModeStateChange.ExitingEditMode) Refresh();
        }

        private static AppStorageProfiles FindProfiles() {
            string[] guids = AssetDatabase.FindAssets($"t:{nameof(AppStorageProfiles)}");
            if (guids.Length == 0) return null;

            string path = AssetDatabase.GUIDToAssetPath(guids[0]);
            if (guids.Length > 1) Debug.LogWarning($"{nameof(AppStorageEditor)}: found {guids.Length} {nameof(AppStorageProfiles)} assets, [{path}] is used.");

            return AssetDatabase.LoadAssetAtPath<AppStorageProfiles>(path);
        }
    }

}
