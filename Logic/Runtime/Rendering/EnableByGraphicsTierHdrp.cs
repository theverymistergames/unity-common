using MisterGames.Common.GameObjects;
using MisterGames.Common.Lists;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MisterGames.Logic.Rendering {
    
    public sealed class EnableByGraphicsTierHdrp : MonoBehaviour {
        
        [SerializeField] [Min(0)] private int[] _enableInTiers;
        [SerializeField] private Object[] _enableObjects;
        [SerializeField] private Object[] _disableObjects;
        
        private void OnEnable() {
            QualitySettings.activeQualityLevelChanged += OnQualityLevelChanged;
            Apply(QualitySettings.GetQualityLevel());
        }

        private void OnDisable() {
            QualitySettings.activeQualityLevelChanged -= OnQualityLevelChanged;
        }

        private void OnQualityLevelChanged(int previousLevel, int currentLevel) {
            Apply(currentLevel);
        }

        private void Apply(int qualityLevel) {
            bool enable = _enableInTiers.Contains(qualityLevel);
            _enableObjects.SetEnabled(enable);
            _disableObjects.SetEnabled(!enable);
        }
    }
    
}
