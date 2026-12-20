#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Globalization;
using System.IO;
using MisterGames.Input.Bindings;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;

namespace MisterGames.Dbg.Screenshots {

    [Serializable]
    public sealed class ScreenshotHelper {

        public const string FileName = "MisterGamesScreenshot.json";
        public KeyBinding key = KeyBinding.F12;
        public ShortcutModifiers modifiers = ShortcutModifiers.None;
        public Vector2Int resolution = new(2560, 1440);
        public string template = "{prefix}_{size}";
        public string prefix = "scr";

        public bool Matches(InputEventPtr evt, InputDevice device) {
            if (key == KeyBinding.None || (!evt.IsA<StateEvent>() && !evt.IsA<DeltaStateEvent>())) return false;
            var (layout, path) = key.GetBindingPath();
            if (layout == null || !InputSystem.IsFirstLayoutBasedOnSecond(device.layout, layout)) return false;
            if (device.TryGetChildControl(path) is not ButtonControl button || button.isPressed ||
                !button.ReadValueFromEvent(evt, out float value) || value < button.pressPointOrDefault) return false;

            var keyboard = device as Keyboard ?? Keyboard.current;
            if (keyboard == null) return modifiers == ShortcutModifiers.None;
            // onEvent runs before the incoming keyboard state is applied.
            bool Down(ButtonControl modifier) {
                if (modifier == button) return false;
                return modifier.device == device && modifier.ReadValueFromEvent(evt, out float state)
                    ? state >= modifier.pressPointOrDefault
                    : modifier.isPressed;
            }

            var control = ShortcutModifiers.Control;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
            if ((Down(keyboard.leftCommandKey) || Down(keyboard.rightCommandKey)) != modifiers.HasFlag(ShortcutModifiers.Action)) return false;
#else
            control |= ShortcutModifiers.Action;
#endif
            return (Down(keyboard.leftCtrlKey) || Down(keyboard.rightCtrlKey)) == ((modifiers & control) != 0) &&
                   (Down(keyboard.leftShiftKey) || Down(keyboard.rightShiftKey)) == modifiers.HasFlag(ShortcutModifiers.Shift) &&
                   (Down(keyboard.leftAltKey) || Down(keyboard.rightAltKey)) == modifiers.HasFlag(ShortcutModifiers.Alt);
        }

        public static string CleanSeparators(string value) {
            while (value.Contains("__")) value = value.Replace("__", "_");
            return value.Trim(' ', '_', '-', '.');
        }

        public string BuildFileName(string prefix, DateTime now) {
            string name = template
                .Replace("{size}", $"{resolution.x}x{resolution.y}")
                .Replace("{date}", now.ToString("yyyyMMdd", CultureInfo.InvariantCulture))
                .Replace("{time}", now.ToString("HHmmss", CultureInfo.InvariantCulture))
                .Replace("{ms}", now.ToString("fff", CultureInfo.InvariantCulture))
                .Replace("{scene}", SceneManager.GetActiveScene().name ?? "")
                .Replace("{prefix}", prefix);
            if (name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            name = CleanSeparators(name);
            return (name.Length == 0 ? "screenshot" : name) + ".png";
        }

        public void CaptureGame(string folder) {
            var camera = GetGameViewCamera();
            if (camera == null) {
                Debug.LogWarning("Screenshot: No active game camera found.");
                return;
            }
            Capture(camera, folder, prefix);
        }

        private static Camera GetGameViewCamera() {
            var camera = Camera.main;
            if (camera != null) return camera;

            foreach (var candidate in Camera.allCameras) {
                if (candidate.cameraType != CameraType.Game || !candidate.isActiveAndEnabled) continue;
                if (camera == null || candidate.depth > camera.depth) camera = candidate;
            }

            return camera;
        }

        public void Capture(Camera cam, string folder, string prefix, int warmupFrames = 0) {
            int width = resolution.x;
            int height = resolution.y;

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

                Directory.CreateDirectory(folder);
                string fileName = BuildFileName(prefix, DateTime.Now);
                string filePath = Path.Combine(folder, fileName);
                for (int i = 1; File.Exists(filePath); i++) {
                    filePath = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(fileName)}_{i:D3}.png");
                }
                File.WriteAllBytes(filePath, screenshot.EncodeToPNG());
                Debug.Log($"ScreenshotTool: screenshot ({width}x{height}) saved to {filePath}");
            }
            finally {
                cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                Release(rt);
                if (screenshot != null) Release(screenshot);
            }
        }

        private static void Release(UnityEngine.Object obj) {
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }
    }

#if DEVELOPMENT_BUILD && !UNITY_EDITOR
    public sealed class DevelopmentScreenshot : MonoBehaviour {

        private ScreenshotSettings _settings;
        private bool _pending;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize() {
            var go = new GameObject("Development Screenshot");
            DontDestroyOnLoad(go);
            go.AddComponent<DevelopmentScreenshot>();
        }

        private void Awake() {
            string path = Path.Combine(Application.streamingAssetsPath, ScreenshotSettings.FileName);
            _settings = File.Exists(path)
                ? JsonUtility.FromJson<ScreenshotSettings>(File.ReadAllText(path))
                : new ScreenshotSettings();
        }

        private void OnEnable() => InputSystem.onEvent += OnInput;
        private void OnDisable() => InputSystem.onEvent -= OnInput;

        private void OnInput(InputEventPtr evt, InputDevice device) {
            if (!_pending && _settings.Matches(evt, device)) _pending = true;
        }

        private void LateUpdate() {
            if (!_pending) return;
            _pending = false;
            _settings.CaptureGame(Path.Combine(Application.persistentDataPath, "Screenshots"));
        }
    }
#endif
}
#endif
