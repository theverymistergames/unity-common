using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using MisterGames.Common.Data;
using MisterGames.Dbg.Screenshots;
using MisterGames.Input.Bindings;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using InputDevice = UnityEngine.InputSystem.InputDevice;
using ShortcutModifiers = MisterGames.Input.Bindings.ShortcutModifiers;

namespace MisterGames.Common.Editor.Screenshots {

    public sealed class ScreenshotTool : EditorWindow {
        
        [SerializeField] private Camera _targetCamera;
        
        private const string WindowTitle = "Screenshot Tool";
        private const string FolderName = "Screenshots";
        private const string TemplateKey = "FileNameTemplate";
        private static readonly ScreenshotHelper Defaults = new();
        
        private static readonly Vector2Int[] Resolutions = {
            new(1280, 720), new(1600, 900), new(1920, 1080), new(1920, 1200),
            new(2560, 1080), new(2560, 1440), new(2560, 1600), new(3440, 1440),
            new(3840, 2160), new(5120, 2880), new(7680, 4320)
        };
        private static readonly string[] ResolutionKeys = Array.ConvertAll(Resolutions, r => $"{r.x} × {r.y}");
        private static readonly string[] ResolutionNames = Array.ConvertAll(Resolutions, r => $"{r.x} × {r.y}  ({AspectRatio(r)})");
        private int _preset;
        private Optional<Vector2Int> _customResolution;
        private Vector2Int Resolution => _customResolution.GetOrDefault(Resolutions[_preset]);

        private static ScreenshotTool _instance;

        private static string PrefKey => $"MisterGames.ScreenshotTool.{Application.dataPath}.";
        private static string DefaultFolder => Path.GetFullPath(Path.Combine(Application.dataPath, "..", FolderName));
        private string _folderPath;
        private string _scenePrefix;
        private string _gamePrefix;
        private string _template;

        [MenuItem("MisterGames/Screenshots/Screenshot Tool")]
        private static void Open() {
            _instance = GetWindow<ScreenshotTool>(WindowTitle);
        }

        private static readonly ScreenshotHelper Hotkey = new();
        private static bool _pending;
        private static bool _capturing;

        [InitializeOnLoadMethod]
        private static void InitializeHotkey() {
            Hotkey.key = (KeyBinding) EditorPrefs.GetInt(PrefKey + "Key", (int) Defaults.key);
            Hotkey.modifiers = (ShortcutModifiers) EditorPrefs.GetInt(PrefKey + "Modifiers", (int) Defaults.modifiers);
            InputSystem.onEvent += OnInput;
            AssemblyReloadEvents.beforeAssemblyReload += () => InputSystem.onEvent -= OnInput;
        }

        private static void OnInput(InputEventPtr evt, InputDevice device) {
            if (_pending || !InternalEditorUtility.isApplicationActive || EditorGUIUtility.editingTextField ||
                !Hotkey.Matches(evt, device)) return;

            // Rendering inside an input update can re-enter the editor event loop.
            _pending = true;
            EditorApplication.delayCall += () => {
                _pending = false;
                TakeScreenshotHotkey();
            };
        }

        [MenuItem("MisterGames/Screenshots/Take Screenshot")]
        private static void TakeScreenshotHotkey() {
            if (_instance != null) _instance.TakeScreenshot(EditorApplication.isPlaying);
            else {
                var tool = CreateInstance<ScreenshotTool>();
                try { tool.TakeScreenshot(EditorApplication.isPlaying); }
                finally { DestroyImmediate(tool); }
            }
        }

        private ScreenshotHelper Settings => new() {
            key = Hotkey.key, modifiers = Hotkey.modifiers, resolution = Resolution,
            template = _template, prefix = _gamePrefix
        };

        private void OnEnable() {
            _instance = this;
            _folderPath = EditorPrefs.GetString(PrefKey + "Folder", DefaultFolder);
            _scenePrefix = EditorPrefs.GetString(PrefKey + "ScenePrefix", "scr_editor");
            _gamePrefix = EditorPrefs.GetString(PrefKey + "GamePrefix", Defaults.prefix);
            _template = EditorPrefs.GetString(PrefKey + TemplateKey, Defaults.template);
            _preset = Array.IndexOf(ResolutionKeys, EditorPrefs.GetString(PrefKey + "Resolution", ""));
            if (_preset < 0) _preset = Array.IndexOf(Resolutions, Defaults.resolution);
            _customResolution = new Optional<Vector2Int>(
                new Vector2Int(EditorPrefs.GetInt(PrefKey + "Width", Resolutions[_preset].x),
                    EditorPrefs.GetInt(PrefKey + "Height", Resolutions[_preset].y)),
                EditorPrefs.GetBool(PrefKey + "Custom")
            );
        }

        private void OnDisable() {
            if (_instance == this) _instance = null;
        }

        private void OnGUI() {
            _targetCamera = (Camera) EditorGUILayout.ObjectField(
                new GUIContent("Scene View Camera", "Copy rendering settings from this camera or Main Camera. Use the Scene View viewpoint."),
                _targetCamera, typeof(Camera), true
            );
            DrawResolution();

            GUILayout.Space(10);

            using (new EditorGUILayout.HorizontalScope()) {
                EditorGUILayout.SelectableLabel(_folderPath, EditorStyles.textField, GUILayout.Height(EditorGUIUtility.singleLineHeight));
                if (GUILayout.Button("Browse...", GUILayout.Width(75))) {
                    string folder = EditorUtility.OpenFolderPanel("Screenshots Folder", _folderPath, "");
                    if (!string.IsNullOrEmpty(folder)) SetFolder(folder);
                }
                if (GUILayout.Button("Open", GUILayout.Width(50))) OpenFolder();
            }

            _scenePrefix = DrawNameField("Scene View Prefix", "ScenePrefix", _scenePrefix);
            _gamePrefix = DrawNameField("Game View Prefix", "GamePrefix", _gamePrefix);
            _template = DrawNameField("File Name Template", TemplateKey, _template);
            using (new EditorGUILayout.HorizontalScope()) {
                DrawToken("Prefix", "{prefix}");
                DrawToken("Scene", "{scene}");
                DrawToken("Size", "{size}");
            }
            using (new EditorGUILayout.HorizontalScope()) {
                DrawToken("Date", "{date}");
                DrawToken("Time", "{time}");
                DrawToken("Milliseconds", "{ms}");
            }

            var now = DateTime.Now;
            EditorGUILayout.LabelField("Scene View", Settings.BuildFileName(_scenePrefix, now), EditorStyles.miniLabel);
            EditorGUILayout.LabelField("Game View", Settings.BuildFileName(_gamePrefix, now), EditorStyles.miniLabel);
            GUILayout.Space(10);

            using (new EditorGUILayout.HorizontalScope()) {
                if (GUILayout.Button("Scene View Screenshot", GUILayout.Height(35))) TakeScreenshot(false);
                if (GUILayout.Button("Game View Screenshot", GUILayout.Height(35))) TakeScreenshot(true);
            }

            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.HorizontalScope()) {
                GUILayout.Label("Hotkey", GUILayout.Width(70));
                Hotkey.modifiers = (ShortcutModifiers) EditorGUILayout.EnumFlagsField(Hotkey.modifiers);
                Hotkey.key = (KeyBinding) EditorGUILayout.EnumPopup(Hotkey.key);
            }
            if (EditorGUI.EndChangeCheck()) {
                EditorPrefs.SetInt(PrefKey + "Key", (int) Hotkey.key);
                EditorPrefs.SetInt(PrefKey + "Modifiers", (int) Hotkey.modifiers);
            }
            EditorGUILayout.LabelField("Hotkey target", EditorApplication.isPlaying ? "Game View" : "Scene View");
        }

        private static string AspectRatio(Vector2Int size) {
            int a = size.x, b = size.y;
            while (b != 0) (a, b) = (b, a % b);
            return $"{size.x / a}:{size.y / a}";
        }

        private void DrawResolution() {
            EditorGUI.BeginChangeCheck();
            using (new EditorGUILayout.HorizontalScope()) {
                GUILayout.Label("Resolution", GUILayout.Width(70));
                bool custom = GUILayout.Toggle(_customResolution.HasValue, "Custom", GUILayout.Width(70));
                var size = _customResolution.Value;
                if (custom) {
                    size = EditorGUILayout.Vector2IntField(GUIContent.none, size);
                    size = Vector2Int.Max(Vector2Int.one, size);
                    GUILayout.Label(AspectRatio(size), GUILayout.ExpandWidth(false));
                }
                else {
                    _preset = EditorGUILayout.Popup(_preset, ResolutionNames);
                }
                _customResolution = new Optional<Vector2Int>(size, custom);
            }
            if (!EditorGUI.EndChangeCheck()) return;

            EditorPrefs.SetString(PrefKey + "Resolution", ResolutionKeys[_preset]);
            EditorPrefs.SetBool(PrefKey + "Custom", _customResolution.HasValue);
            EditorPrefs.SetInt(PrefKey + "Width", _customResolution.Value.x);
            EditorPrefs.SetInt(PrefKey + "Height", _customResolution.Value.y);
        }

        private void SetFolder(string folder) {
            _folderPath = Path.GetFullPath(folder);
            EditorPrefs.SetString(PrefKey + "Folder", _folderPath);
        }

        private static string DrawNameField(string label, string key, string current) {
            string value = EditorGUILayout.TextField(label, current);
            if (value == current) return current;

            foreach (char c in Path.GetInvalidFileNameChars()) value = value.Replace(c, '_');
            EditorPrefs.SetString(PrefKey + key, value);
            return value;
        }

        private void DrawToken(string label, string token) {
            bool included = _template.Contains(token);
            if (GUILayout.Toggle(included, new GUIContent(label, token)) == included) return;

            if (included) {
                _template = _template.Replace(token, "");
            }
            else if (token == "{prefix}") {
                _template = token + _template;
            }
            else {
                _template += (_template.Length == 0 ? "" : "_") + token;
            }

            _template = ScreenshotHelper.CleanSeparators(_template);
            EditorPrefs.SetString(PrefKey + TemplateKey, _template);
            GUI.FocusControl(null);
        }

        private void TakeScreenshot(bool gameView) {
            if (!gameView) {
                CaptureSceneView();
                return;
            }

            if (_capturing) return;
            var settings = Settings;
            string folder = _folderPath;
            _capturing = true;
            EditorApplication.delayCall += () => CaptureGameView(settings, folder);
        }

        private static async void CaptureGameView(ScreenshotHelper settings, string folder) {
            Texture2D screenshot = null;
            try {
                var assembly = typeof(EditorWindow).Assembly;
                var viewType = assembly.GetType("UnityEditor.PlayModeView", true);
                var view = (EditorWindow) viewType.GetMethod("GetMainPlayModeView", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, null);
                if (view == null || view.GetType().Name != "GameView") {
                    Debug.LogWarning("ScreenshotTool: Open a Game View first.");
                    return;
                }

                var target = viewType.GetProperty("targetSize", BindingFlags.Instance | BindingFlags.NonPublic);
                var previous = (Vector2) target.GetValue(view);
                var size = settings.resolution;
                try {
                    target.SetValue(view, (Vector2) size);
                    if (EditorApplication.isPlaying && !EditorApplication.isPaused) {
                        screenshot = await CapturePlayingView(view, size);
                    }
                    else {
                        int display = (int) viewType.GetProperty("targetDisplay").GetValue(view);
                        screenshot = RenderGameView(size, display);
                    }
                }
                finally {
                    if (view != null) {
                        target.SetValue(view, previous);
                        view.Repaint();
                    }
                }

                if (screenshot.width != size.x || screenshot.height != size.y) {
                    Debug.LogError($"ScreenshotTool: expected {size}, received {screenshot.width}x{screenshot.height}.");
                    return;
                }
                settings.Save(screenshot, folder, settings.prefix);
            }
            catch (OperationCanceledException) {
                Debug.LogWarning("ScreenshotTool: Game View capture interrupted.");
            }
            finally {
                if (screenshot != null) DestroyImmediate(screenshot);
                _capturing = false;
            }
        }

        private static async Awaitable<Texture2D> CapturePlayingView(EditorWindow view, Vector2Int size) {
            var assembly = typeof(EditorWindow).Assembly;
            var sizesType = assembly.GetType("UnityEditor.GameViewSizes", true);
            var sizes = sizesType.BaseType.GetProperty("instance").GetValue(null);
            var group = sizesType.GetProperty("currentGroup").GetValue(sizes);
            var groupType = group.GetType();
            var selection = view.GetType().GetProperty("selectedSizeIndex");
            int original = (int) selection.GetValue(view);
            int index = (int) groupType.GetMethod("GetTotalCount").Invoke(group, null);
            var fixedSize = Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType", true), "FixedResolution");
            var preset = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize", true),
                fixedSize, size.x, size.y, WindowTitle);
            using var cancellation = new CancellationTokenSource();
            void OnPause(PauseState state) {
                if (state == PauseState.Paused) cancellation.Cancel();
            }
            void OnPlayMode(PlayModeStateChange state) {
                if (state == PlayModeStateChange.ExitingPlayMode) cancellation.Cancel();
            }

            groupType.GetMethod("AddCustomSize").Invoke(group, new[] { preset });
            try {
                selection.SetValue(view, index);
                EditorApplication.pauseStateChanged += OnPause;
                EditorApplication.playModeStateChanged += OnPlayMode;
                AssemblyReloadEvents.beforeAssemblyReload += cancellation.Cancel;
                view.Repaint();
                await Awaitable.EndOfFrameAsync(cancellation.Token);
                return ScreenCapture.CaptureScreenshotAsTexture();
            }
            finally {
                EditorApplication.pauseStateChanged -= OnPause;
                EditorApplication.playModeStateChanged -= OnPlayMode;
                AssemblyReloadEvents.beforeAssemblyReload -= cancellation.Cancel;
                if (view != null) selection.SetValue(view, original);
                groupType.GetMethod("RemoveCustomSize").Invoke(group, new object[] { index });
            }
        }

        private static Texture2D RenderGameView(Vector2Int size, int display) {
            var render = typeof(EditorGUIUtility).GetMethod("RenderPlayModeViewCamerasInternal",
                BindingFlags.Static | BindingFlags.NonPublic);
            var previous = RenderTexture.active;
            var rt = RenderTexture.GetTemporary(size.x, size.y, 24);
            try {
                Canvas.ForceUpdateCanvases();
                render.Invoke(null, new object[] { rt, display, Vector2.zero, false, true });
                RenderTexture.active = rt;
                var texture = new Texture2D(size.x, size.y, TextureFormat.RGB24, false);
                texture.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                texture.Apply();
                return texture;
            }
            finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);
            }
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
                camera.aspect = (float) Resolution.x / Resolution.y;
                camera.ResetProjectionMatrix();
                camera.ResetCullingMatrix();
                bool hdrp = ConfigureHdrpCamera(camera, source, view);
                Settings.Capture(camera, _folderPath, _scenePrefix, warmupFrames: hdrp ? 2 : 0);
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

        private void OpenFolder() {
            if (!Directory.Exists(_folderPath)) {
                Debug.LogWarning($"{nameof(ScreenshotTool)}: screenshots folder is not created yet.");
                return;
            }

#if UNITY_EDITOR_OSX
            EditorUtility.RevealInFinder(_folderPath);
#elif UNITY_EDITOR_WIN
            Process.Start("explorer.exe", _folderPath.Replace("/", "\\"));
#endif
        }
    }
}
