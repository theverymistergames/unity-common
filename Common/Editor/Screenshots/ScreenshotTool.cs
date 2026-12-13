using System;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace MisterGames.Common.Editor.Screenshots {

    public sealed class ScreenshotTool : EditorWindow {

        private const string WindowTitle = "Screenshot Tool";
        private const string FolderName = "Screenshots";

        [SerializeField] private Camera _targetCamera;
        [SerializeField] private bool _playModeScreenshot;
        [SerializeField] [Range(1, 5)] private int _resolutionMultiplier = 1;
        [SerializeField] private int _baseWidth = 2560;
        [SerializeField] private int _baseHeight = 1440;

        private static ScreenshotTool _instance;

        private static string FolderPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", FolderName));

        [MenuItem("MisterGames/Screenshots/Screenshot Tool")]
        private static void Open() {
            _instance = GetWindow<ScreenshotTool>(WindowTitle);
        }

        [MenuItem("MisterGames/Screenshots/Take Screenshot %F12")]
        private static void TakeScreenshotHotkey() {
            if (_instance == null) {
                _instance = GetWindow<ScreenshotTool>(WindowTitle);
                Debug.LogWarning($"{nameof(ScreenshotTool)}: window was not opened. Window is opened now, press Ctrl+F12 again to take a screenshot.");
                return;
            }

            _instance.TakeScreenshot();
        }

        private void OnEnable() {
            _instance = this;
        }

        private void OnDisable() {
            if (_instance == this) _instance = null;
        }

        private void OnGUI() {
            _playModeScreenshot = EditorGUILayout.Toggle("Play Mode Screenshot", _playModeScreenshot);

            GUILayout.Space(10);

            if (_playModeScreenshot) {
                EditorGUILayout.HelpBox("Main Camera is used in Play Mode.", MessageType.Info);
            }
            else {
                _targetCamera = (Camera) EditorGUILayout.ObjectField("Camera", _targetCamera, typeof(Camera), true);
            }

            _baseWidth = Mathf.Max(1, EditorGUILayout.IntField("Base Width", _baseWidth));
            _baseHeight = Mathf.Max(1, EditorGUILayout.IntField("Base Height", _baseHeight));
            _resolutionMultiplier = EditorGUILayout.IntSlider("Resolution Mlt.", _resolutionMultiplier, 1, 5);

            EditorGUILayout.LabelField("Output", $"{_baseWidth * _resolutionMultiplier}x{_baseHeight * _resolutionMultiplier}");

            GUILayout.Space(10);

            if (GUILayout.Button("SCREENSHOT (Ctrl+F12)", GUILayout.Height(50))) {
                TakeScreenshot();
            }

            GUILayout.Space(5);

            if (GUILayout.Button("Open Screenshots Folder")) {
                OpenFolder();
            }

            var e = Event.current;
            if (e.type == EventType.KeyDown && e.control && e.keyCode == KeyCode.Print) {
                TakeScreenshot();
                e.Use();
            }
        }

        private void TakeScreenshot() {
            if (_playModeScreenshot) {
                if (!EditorApplication.isPlaying) {
                    Debug.LogError($"{nameof(ScreenshotTool)}: Play Mode Screenshot works only in Play Mode.");
                    return;
                }

                var mainCamera = Camera.main;
                if (mainCamera == null) {
                    Debug.LogError($"{nameof(ScreenshotTool)}: Main Camera is not found in Play Mode.");
                    return;
                }

                CaptureScreenshot(mainCamera);
                return;
            }

            if (_targetCamera == null) {
                Debug.LogError($"{nameof(ScreenshotTool)}: camera is not selected.");
                return;
            }

            CaptureScreenshot(_targetCamera);
        }

        private void CaptureScreenshot(Camera cam) {
            int width = _baseWidth * _resolutionMultiplier;
            int height = _baseHeight * _resolutionMultiplier;

            var rt = new RenderTexture(width, height, 24);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;

            cam.targetTexture = rt;
            cam.Render();

            RenderTexture.active = rt;
            var screenshot = new Texture2D(width, height, TextureFormat.RGB24, false);
            screenshot.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            screenshot.Apply();

            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            DestroyImmediate(rt);

            if (!Directory.Exists(FolderPath)) Directory.CreateDirectory(FolderPath);

            string filePath = Path.Combine(FolderPath, $"screenshot_{width}x{height}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            File.WriteAllBytes(filePath, screenshot.EncodeToPNG());
            DestroyImmediate(screenshot);

            Debug.Log($"{nameof(ScreenshotTool)}: screenshot ({width}x{height}) saved to {filePath}");
        }

        private static void OpenFolder() {
            if (!Directory.Exists(FolderPath)) {
                Debug.LogWarning($"{nameof(ScreenshotTool)}: screenshots folder is not created yet.");
                return;
            }

#if UNITY_EDITOR_OSX
            EditorUtility.RevealInFinder(FolderPath);
#elif UNITY_EDITOR_WIN
            Process.Start("explorer.exe", FolderPath.Replace("/", "\\"));
#endif
        }
    }

}
