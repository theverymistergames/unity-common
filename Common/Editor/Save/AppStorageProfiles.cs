using System;
using System.IO;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace MisterGames.Common.Editor.Save {

    [CreateAssetMenu(fileName = nameof(AppStorageProfiles), menuName = "MisterGames/Save/" + nameof(AppStorageProfiles))]
    public sealed class AppStorageProfiles : ScriptableObject {

        [Serializable]
        private struct Entry {
            public BuildProfile profile;
            public string scope;
        }

        [SerializeField] private Entry[] _profiles = Array.Empty<Entry>();

        public string GetRawScope(BuildProfile profile) {
            if (profile == null || _profiles == null) return string.Empty;

            for (int i = 0; i < _profiles.Length; i++) {
                if (_profiles[i].profile == profile) return _profiles[i].scope?.Trim() ?? string.Empty;
            }

            return string.Empty;
        }

        public string GetScope(BuildProfile profile) {
            string scope = GetRawScope(profile);
            return IsValidScope(scope) ? scope : string.Empty;
        }

        public static bool IsValidScope(string scope) {
            return scope.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        }
    }

}
