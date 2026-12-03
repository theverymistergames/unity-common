using MisterGames.UI.Components;
using UnityEngine;

namespace MisterGames.UI.UiServices {

    [CreateAssetMenu(fileName = nameof(UiModalDialogServiceConfig), menuName = "MisterGames/UI/" + nameof(UiModalDialogServiceConfig))]
    public sealed class UiModalDialogServiceConfig : ScriptableObject {

        [SerializeField] private UiModalDialog _defaultModalDialogPrefab;
        [Tooltip("Dialog for short notifications that are closed automatically. The default dialog is used while it is empty.")]
        [SerializeField] private UiModalDialog _toastModalDialogPrefab;

        public UiModalDialog DefaultModalDialogPrefab => _defaultModalDialogPrefab;
        public UiModalDialog ToastModalDialogPrefab => _toastModalDialogPrefab;
    }

}
