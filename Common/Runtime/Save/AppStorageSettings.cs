using MisterGames.Common.Data;
using UnityEngine;

namespace MisterGames.Common.Save {

    public sealed class AppStorageSettings : ScriptableSingleton<AppStorageSettings> {

        [SerializeField] private string _scopeFileFolder;
        [SerializeField] private string _scopeFileName;

        public string ScopeFileFolder => _scopeFileFolder;
        public string ScopeFileName => _scopeFileName;
    }

}
