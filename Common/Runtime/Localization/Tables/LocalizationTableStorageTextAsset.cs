using System.Collections.Generic;
using UnityEngine;

namespace MisterGames.Common.Localization {

    [CreateAssetMenu(fileName = nameof(LocalizationTableStorageTextAsset), menuName = "MisterGames/Localization/" + nameof(LocalizationTableStorageTextAsset))]
    public sealed class LocalizationTableStorageTextAsset : LocalizationTableStorageT<TextAsset>, ILocalizationTableStorage<string> {

#if !UNITY_EDITOR
        private Dictionary<TextAsset, string> _textCache;
#endif

        public bool TryGetValue(int keyIndex, int localeIndex, out string value) {
            if (!TryGetValue(keyIndex, localeIndex, out TextAsset textAsset) || textAsset == null) {
                value = null;
                return false;
            }

#if UNITY_EDITOR
            value = textAsset.text;
#else
            _textCache ??= new Dictionary<TextAsset, string>();

            if (!_textCache.TryGetValue(textAsset, out value)) {
                value = textAsset.text;
                _textCache[textAsset] = value;
            }
#endif

            return true;
        }

        public void SetValue(string key, string value, Locale locale) {
            Debug.LogError($"{nameof(LocalizationTableStorageTextAsset)}: cannot set string value for key [{key}] and locale [{locale}] in {name}, table stores text assets.");
        }
    }

}
