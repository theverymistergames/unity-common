using MisterGames.Common.Attributes;
using MisterGames.Common.Data;
using MisterGames.Common.GameObjects;
using MisterGames.Scenario.Events;
using UnityEngine;
using UnityEngine.Serialization;

namespace MisterGames.Scenario.Components {
    
    public sealed class EnableObjectsOnEvent : MonoBehaviour, IEventListener {

        [FormerlySerializedAs("_objects")]
        [FormerlySerializedAs("_gameObjects")] 
        [SerializeField] private Object[] _enableObjects;
        [SerializeField] private Object[] _disableObjects;
        
        [Header("Event")]
        [SerializeField] private EventReference _eventReference;
        [SerializeField] private bool _checkOnEnable = true;
        [SerializeField] private bool _unsubscribeAfterMatch;
        
        [Header("Comparison")]
        [SerializeField] private CompareMode _compareMode;
        [VisibleIf(nameof(_compareMode), 1, CompareMode.LessOrEqual, isCollection: true)]
        [SerializeField] private int[] _values;
        [VisibleIf(nameof(_compareMode), 1, CompareMode.Greater)]
        [SerializeField] private int _value = 1;

        private void Awake() {
            _eventReference.Subscribe(this);
        }

        private void OnDestroy() {
            _eventReference.Unsubscribe(this);
        }

        private void OnEnable() {
            if (_checkOnEnable) OnEventRaised(_eventReference);
        }

        public void OnEventRaised(EventReference e) {
            bool isMatch = IsMatch(e.GetCount());
            
            _enableObjects.SetEnabled(isMatch);
            _disableObjects.SetEnabled(!isMatch);
            
            if (isMatch && _unsubscribeAfterMatch) _eventReference.Unsubscribe(this);
        }

        private bool IsMatch(int raiseCount) {
            if (_compareMode is not (CompareMode.Equal or CompareMode.NotEqual)) {
                return _compareMode.IsMatch(raiseCount, _value);
            }
            
            for (int i = 0; i < _values.Length; i++) {
                if (_compareMode.IsMatch(raiseCount, _values[i])) return true;
            }
            
            return false;
        }

#if UNITY_EDITOR
        private void Reset() {
            _enableObjects = new[] { gameObject };
        }
#endif
    }
    
}