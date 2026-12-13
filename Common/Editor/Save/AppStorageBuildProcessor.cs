using System.IO;
using MisterGames.Common.Save;
using UnityEditor.Build;
using UnityEngine;

namespace MisterGames.Common.Editor.Save {

    internal sealed class AppStorageBuildProcessor : BuildPlayerProcessor {

        private const string TempFolder = "Temp/MisterGames/AppStorage";

        public override int callbackOrder => 0;

        public override void PrepareForBuild(BuildPlayerContext buildPlayerContext) {
            string folder = Path.GetFullPath(TempFolder);
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);

            string scope = AppStorageEditor.GetActiveScope();

            if (string.IsNullOrEmpty(scope)) {
                Debug.Log($"{nameof(AppStorageBuildProcessor)}: build uses default scope.");
                return;
            }

            var settings = AppStorageSettings.Instance;

            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, settings.ScopeFileName), scope);
            buildPlayerContext.AddAdditionalPathToStreamingAssets(folder, settings.ScopeFileFolder);

            Debug.Log($"{nameof(AppStorageBuildProcessor)}: build uses scope [{scope}].");
        }
    }

}
