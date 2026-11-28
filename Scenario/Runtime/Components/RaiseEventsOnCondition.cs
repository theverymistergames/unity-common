using System;
using MisterGames.Actors;
using MisterGames.Actors.Actions;
using MisterGames.Common.Attributes;
using MisterGames.Common.Tick;
using MisterGames.Scenario.Events;
using UnityEngine;

namespace MisterGames.Scenario.Components {
    
    public sealed class RaiseEventsOnCondition : MonoBehaviour, IActorComponent, IUpdate {

        [SerializeField] [Min(0f)] private float _checkPeriod = 0.5f;
        [SerializeReference] [SubclassSelector] private IActorCondition _condition;
        [SerializeField] private EventOption _onTrue;
        [SerializeField] private EventOption _onFalse;
        
        [Serializable]
        private struct EventOption {
            public EventReference evt;
            public EventCountMode mode;
            public int value;
        }
        
        private IActor _actor;
        private bool _isActive;
        private float _checkTimer;

        void IActorComponent.OnAwake(IActor actor) {
            _actor = actor;
        }

        private void OnEnable() {
            _isActive = false;
            _checkTimer = 0f;

            PlayerLoopStage.Update.Subscribe(this);
            CheckCondition();
        }

        private void OnDisable() {
            PlayerLoopStage.Update.Unsubscribe(this);
            SetActive(active: false, allowNotify: false);
        }

        void IUpdate.OnUpdate(float dt) {
            _checkTimer += dt;
            if (_checkTimer < _checkPeriod) return;

            _checkTimer = 0f;
            CheckCondition();
        }

        private void CheckCondition() {
            SetActive(active: _condition == null || _condition.IsMatch(_actor), allowNotify: true);
        }

        private void SetActive(bool active, bool allowNotify) {
            if (_isActive == active) return;

            _isActive = active;

            if (!allowNotify) return;
            
            if (_isActive) _onTrue.evt.ChangeCount(_onTrue.mode, _onTrue.value);
            else _onFalse.evt.ChangeCount(_onFalse.mode, _onFalse.value);
        }
    }
    
}