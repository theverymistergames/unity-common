using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

namespace MisterGames.Common.Editor.Screenshots {

    public sealed class ScreenshotTool : EditorWindow {

        private const string WindowTitle = "Screenshot Tool";
        private const string FolderName = "Screenshots";

        [SerializeField] private Camera _targetCamera;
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
            if (_instance == null) _instance = GetWindow<ScreenshotTool>(WindowTitle, false);
            _instance.TakeScreenshot(EditorApplication.isPlaying);
        }

        private void OnEnable() {
            _instance = this;
        }

        private void OnDisable() {
            if (_instance == this) _instance = null;
        }

        private void OnGUI() {
            _targetCamera = (Camera) EditorGUILayout.ObjectField(
                new GUIContent("Scene View Camera", "Copy rendering settings from this camera or Main Camera. Use the Scene View viewpoint."),
                _targetCamera, typeof(Camera), true
            );
            _baseWidth = Mathf.Max(1, EditorGUILayout.IntField("Base Width", _baseWidth));
            _baseHeight = Mathf.Max(1, EditorGUILayout.IntField("Base Height", _baseHeight));
            _resolutionMultiplier = EditorGUILayout.IntSlider("Resolution Mlt.", _resolutionMultiplier, 1, 5);

            EditorGUILayout.LabelField("Output", $"{_baseWidth * _resolutionMultiplier}x{_baseHeight * _resolutionMultiplier}");

            GUILayout.Space(10);

            if (GUILayout.Button("Scene View Screenshot", GUILayout.Height(35))) {
                TakeScreenshot(false);
            }

            if (GUILayout.Button("Game View Screenshot", GUILayout.Height(35))) {
                TakeScreenshot(true);
            }

            EditorGUILayout.LabelField(EditorApplication.isPlaying ? "Ctrl+F12: Game View" : "Ctrl+F12: Scene View");

            GUILayout.Space(5);

            if (GUILayout.Button("Open Screenshots Folder")) {
                OpenFolder();
            }

            var e = Event.current;
            if (e.type == EventType.KeyDown && e.control && e.keyCode == KeyCode.Print) {
                TakeScreenshot(EditorApplication.isPlaying);
                e.Use();
            }
        }

        private void TakeScreenshot(bool gameView) {
            if (!gameView) {
                CaptureSceneView();
                return;
            }

            var camera = Camera.main;
            if (camera == null) {
                Debug.LogWarning($"{nameof(ScreenshotTool)}: No active camera tagged MainCamera found.");
                return;
            }

            CaptureScreenshot(camera);
        }

        private void CaptureSceneView() {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView == null || sceneView.camera == null) {
                Debug.LogWarning($"{nameof(ScreenshotTool)}: Open a Scene View first.");
                return;
            }

            var view = sceneView.camera;
            var source = _targetCamera != null ? _targetCamera : Camera.main;
            var go = new GameObject("Screenshot Camera") { hideFlags = HideFlags.HideAndDontSave };
            try {
                var camera = go.AddComponent<Camera>();
                if (source != null) camera.CopyFrom(source);

                camera.enabled = false;
                camera.cameraType = CameraType.Game;
                go.transform.SetPositionAndRotation(view.transform.position, view.transform.rotation);
                camera.ResetWorldToCameraMatrix();
                camera.usePhysicalProperties = false;
                camera.orthographic = view.orthographic;
                camera.orthographicSize = view.orthographicSize;
                camera.fieldOfView = view.fieldOfView;
                camera.rect = new Rect(0, 0, 1, 1);
                camera.aspect = (float) _baseWidth / _baseHeight;
                camera.ResetProjectionMatrix();
                camera.ResetCullingMatrix();
                bool hdrp = ConfigureHdrpCamera(camera, source, view);
                CaptureScreenshot(camera, warmupFrames: hdrp ? 2 : 0);
            }
            finally {
                DestroyImmediate(go);
            }
        }

        private static bool ConfigureHdrpCamera(Camera camera, Camera source, Camera view) {
            // Common.Editor has no compile-time dependency on HDRP.
            var pipeline = RenderPipelineManager.currentPipeline;
            if (pipeline == null) return false;

            const string ns = "UnityEngine.Rendering.HighDefinition.";
            var assembly = pipeline.GetType().Assembly;
            var dataType = assembly.GetType(ns + "HDAdditionalCameraData");
            if (dataType == null) return false;

            var data = camera.gameObject.AddComponent(dataType);
            var settings = source != null ? source.GetComponent(dataType) : null;
            if (settings != null) {
                EditorUtility.CopySerialized(settings, data);
            }
            else {
                // Match the Scene View volume selection without copying editor rendering flags.
                var mask = dataType.GetField("volumeLayerMask");
                var viewData = view.GetComponent(dataType);
                if (viewData != null) {
                    mask?.SetValue(data, mask.GetValue(viewData));
                }
                else {
                    var fallback = assembly.GetType(ns + "HDCamera")?.GetMethod(
                        "GetSceneViewLayerMaskFallback", BindingFlags.Static | BindingFlags.NonPublic
                    );
                    if (fallback?.Invoke(null, null) is int layers) mask?.SetValue(data, (LayerMask) layers);
                    else Debug.LogWarning($"{nameof(ScreenshotTool)}: Using the default HDRP volume mask.");
                }
            }

            dataType.GetField("hasPersistentHistory")?.SetValue(data, true);
            return true;
        }

        private void CaptureScreenshot(Camera cam, int warmupFrames = 0) {
            int width = _baseWidth * _resolutionMultiplier;
            int height = _baseHeight * _resolutionMultiplier;

            var rt = new RenderTexture(width, height, 24);
            var prevTarget = cam.targetTexture;
            var prevActive = RenderTexture.active;

            Texture2D screenshot = null;
            try {
                cam.targetTexture = rt;
                // Auto exposure uses luminance measured during the preceding render.
                for (int i = 0; i < warmupFrames; i++) cam.Render();
                cam.Render();

                RenderTexture.active = rt;
                screenshot = new Texture2D(width, height, TextureFormat.RGB24, false);
                screenshot.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                screenshot.Apply();

                Directory.CreateDirectory(FolderPath);
                string filePath = Path.Combine(FolderPath, $"screenshot_{width}x{height}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
                File.WriteAllBytes(filePath, screenshot.EncodeToPNG());
                Debug.Log($"{nameof(ScreenshotTool)}: screenshot ({width}x{height}) saved to {filePath}");
            }
            finally {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                DestroyImmediate(rt);
                if (screenshot != null) DestroyImmediate(screenshot);
            }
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
