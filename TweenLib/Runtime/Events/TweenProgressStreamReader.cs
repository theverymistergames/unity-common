using MisterGames.Common.Attributes;
using MisterGames.Common.Easing;
using MisterGames.Common.Maths;
using MisterGames.Common.Tick;
using MisterGames.Scenario.Events;
using MisterGames.Tweens;
using UnityEngine;

namespace MisterGames.TweenLib.Events {

    public sealed class TweenProgressStreamReader : MonoBehaviour, IEventListener<float>, IUpdate {

        [SerializeField] private EventReference _eventReference;
        [SerializeField] private AnimationCurve _progressCurve = EasingType.Linear.ToAnimationCurve();
        [SerializeField] [Range(0f, 1f)] private float _progressThreshold = 0.001f;
        [SerializeField] [Min(0f)] private float _progressSmoothing = 5f;
        [SerializeReference] [SubclassSelector] private ITweenProgressAction _action;

        private float _targetProgress;
        private float _progress;
        private bool _isInitialized;

        private void OnEnable() {
            _eventReference.Subscribe(this, forceNotify: true);

            if (!_isInitialized) {
                _isInitialized = true;
                _progress = _targetProgress;
            }

            PlayerLoopStage.Update.Subscribe(this);
        }

        private void OnDisable() {
            _eventReference.Unsubscribe(this);
            PlayerLoopStage.Update.Unsubscribe(this);
        }

        void IEventListener<float>.OnEventRaised(EventReference e, float data) {
            _targetProgress = data;

            if (_targetProgress <= 0f && _progress <= 0f ||
                _targetProgress >= 1f && _progress >= 1f ||
                _targetProgress is > 0f and < 1f && _targetProgress.IsNearlyEqual(_progress, _progressThreshold))
            {
                return;
            }

            PlayerLoopStage.Update.Subscribe(this);
        }

        void IUpdate.OnUpdate(float dt) {
            _progress = _progress.SmoothExpNonZero(_targetProgress, _progressSmoothing, dt);

            if (_targetProgress.IsNearlyEqual(_progress, _progressThreshold)) {
                _progress = _targetProgress;
                ApplyProgress(_progress);
                PlayerLoopStage.Update.Unsubscribe(this);
                return;
            }

            ApplyProgress(_progress);
        }

        private void ApplyProgress(float progress) {
            _action?.OnProgressUpdate(_progressCurve.Evaluate(progress));
        }
    }

}
