using MisterGames.Common.Maths;
using MisterGames.Scenario.Events;
using MisterGames.Tweens;
using UnityEngine;

namespace MisterGames.TweenLib.Events {
    
    public sealed class TweenProgressStreamWriter : MonoBehaviour, IEventStreamWriter<float> {

        [SerializeField] private TweenRunner _tweenRunner;
        [SerializeField] private EventReference _eventReference;
        [SerializeField] [Range(0f, 1f)] private float _notifyThreshold = 0.1f;

        private float _progress;
        
        private void OnEnable() {
            _tweenRunner.TweenPlayer.OnProgressUpdate += OnProgressUpdate;
            _tweenRunner.TweenPlayer.OnProgressSet += OnProgressUpdate;

            _progress = _tweenRunner.TweenPlayer.Progress;
            EventBus.Main?.AddStream(_eventReference, this);
            
            NotifyProgress(_progress, force: true);
        }

        private void OnDisable() {
            _tweenRunner.TweenPlayer.OnProgressUpdate -= OnProgressUpdate;
            _tweenRunner.TweenPlayer.OnProgressSet -= OnProgressUpdate;
            
            EventBus.Main?.RemoveStream(_eventReference, this);
        }

        private void OnProgressUpdate(float progress, float oldProgress) {
            NotifyProgress(progress, force: false);
        }

        private void NotifyProgress(float progress, bool force) {
            if (!force &&
                (progress <= 0f && _progress <= 0f ||
                 progress >= 1f && _progress >= 1f ||
                 progress is > 0f and < 1f && progress.IsNearlyEqual(_progress, _notifyThreshold)))
            {
                return;
            }

            _progress = progress;
            
            EventBus.Main?.Publish(_eventReference, progress);
        }
        
        void IEventStreamWriter<float>.OnWriteStream(ref float data) {
            data = _progress;
        }
    }
    
}