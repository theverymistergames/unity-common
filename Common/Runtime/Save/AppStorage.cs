using System;
using System.IO;
using UnityEngine;

namespace MisterGames.Common.Save {

    public static class AppStorage {

        private const string PathScopeSeparator = "_";
        private const string PrefsKeyScopeSeparator = "/";

        private static AppStorageSettings _settings;
        private static string _scope = string.Empty;
        private static string _persistentDataPath;
        private static bool _isInitialized;

        public static string Scope {
            get {
                EnsureInitialized();
                return _scope;
            }
        }

        public static string PersistentDataPath {
            get {
                EnsureInitialized();
                return _persistentDataPath;
            }
        }

        public static string GetPrefsKey(string key) {
            string scope = Scope;
            return string.IsNullOrEmpty(scope) ? key : $"{scope}{PrefsKeyScopeSeparator}{key}";
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Initialize() {
            EnsureInitialized();
        }

        internal static void SetScope(string scope) {
            ApplyScope(scope);
        }

        private static void EnsureInitialized() {
            if (_isInitialized) return;

#if UNITY_EDITOR
            ApplyScope(string.Empty);
#else
            ApplyScope(ReadBuildScope());
            if (!string.IsNullOrEmpty(_scope)) Debug.Log($"{nameof(AppStorage)}: scope [{_scope}], persistent data path [{_persistentDataPath}].");
#endif
        }

        private static void ApplyScope(string scope) {
            _scope = scope?.Trim() ?? string.Empty;
            _persistentDataPath = string.IsNullOrEmpty(_scope)
                ? Application.persistentDataPath
                : $"{Application.persistentDataPath}{PathScopeSeparator}{_scope}";
            _isInitialized = true;
        }

        private static string ReadBuildScope() {
            if (_settings == null) _settings = AppStorageSettings.Instance;
            string path = Path.Combine(Application.streamingAssetsPath, _settings.ScopeFileFolder, _settings.ScopeFileName);

            try {
                return File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            }
            catch (Exception e) {
                Debug.LogWarning($"{nameof(AppStorage)}: can not read scope file [{path}], default scope is used: {e.Message}");
                return string.Empty;
            }
        }
    }

}
