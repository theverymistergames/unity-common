using UnityEngine;

namespace MisterGames.Common.Localization {

    [CreateAssetMenu(fileName = nameof(LocalizationTableStorageTextAsset), menuName = "MisterGames/Localization/" + nameof(LocalizationTableStorageTextAsset))]
    public sealed class LocalizationTableStorageTextAsset : LocalizationTableStorageT<TextAsset> { }

}
