using UnityEngine;

namespace MisterGames.Common.Save {

    public static class AppPrefs {

        public static int GetInt(string key, int defaultValue = 0) {
            return PlayerPrefs.GetInt(AppStorage.GetPrefsKey(key), defaultValue);
        }

        public static void SetInt(string key, int value) {
            PlayerPrefs.SetInt(AppStorage.GetPrefsKey(key), value);
        }

        public static float GetFloat(string key, float defaultValue = 0f) {
            return PlayerPrefs.GetFloat(AppStorage.GetPrefsKey(key), defaultValue);
        }

        public static void SetFloat(string key, float value) {
            PlayerPrefs.SetFloat(AppStorage.GetPrefsKey(key), value);
        }

        public static string GetString(string key, string defaultValue = "") {
            return PlayerPrefs.GetString(AppStorage.GetPrefsKey(key), defaultValue);
        }

        public static void SetString(string key, string value) {
            PlayerPrefs.SetString(AppStorage.GetPrefsKey(key), value);
        }

        public static bool HasKey(string key) {
            return PlayerPrefs.HasKey(AppStorage.GetPrefsKey(key));
        }

        public static void DeleteKey(string key) {
            PlayerPrefs.DeleteKey(AppStorage.GetPrefsKey(key));
        }

        public static void Save() {
            PlayerPrefs.Save();
        }
    }

}
