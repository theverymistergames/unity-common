using MisterGames.Common.Attributes;
using MisterGames.Common.Data;
using MisterGames.Common.Localization;
using MisterGames.Common.Service;
using TMPro;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace MisterGames.UI.Components {

    public sealed class TmpTextAssetLocalizator : MonoBehaviour {

        [SerializeField] private TMP_Text _textField;
        [SerializeField] private LocalizationKey<TextAsset> _key;
        [SerializeField] private bool _dontSetNull = true;

        private ILocalizationService _service;
        private Disposable<TextAsset> _textAssetRef;

        private void Awake() {
            _service = Services.Get<ILocalizationService>();
        }

        private void OnEnable() {
            _service.OnLocaleChanged += OnLocaleChanged;

            SetupValue();
        }

        private void OnDisable() {
            _service.OnLocaleChanged -= OnLocaleChanged;

            _textAssetRef.Dispose();
        }

        private void OnLocaleChanged(Locale locale) {
            SetupValue();
        }

        private void SetupValue() {
            _textAssetRef.Dispose();
            _textAssetRef = _key.GetValue();

            if (!_dontSetNull || _textAssetRef.value != null) _textField.SetText(GetText(_textAssetRef.value));
        }

        private static string GetText(TextAsset textAsset) {
            return textAsset == null ? string.Empty : textAsset.text;
        }

#if UNITY_EDITOR
        [Header("Debug")]
        [SerializeField] private Locale _defaultLocale = LocaleId.en.ToLocale();

        private void Reset() {
            _textField = GetComponentInChildren<TMP_Text>();
        }

        [Button]
        private void FetchValueForDefaultLocale() {
            if (_key.IsNull() || _textField == null) return;

            _textAssetRef.Dispose();
            _textAssetRef = _key.GetValue(_defaultLocale);

            string text = GetText(_textAssetRef.value);
            if (text == _textField.text) return;

            _textField.SetText(text);
            EditorUtility.SetDirty(_textField);
        }
#endif
    }

}
