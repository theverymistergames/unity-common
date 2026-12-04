using MisterGames.Common.GameObjects;
using MisterGames.Common.Maths;
using MisterGames.Common.Tick;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace MisterGames.Logic.Transforms {
    
    [ExecuteInEditMode]
    public sealed class TransformFollow : MonoBehaviour, IUpdate {

        [SerializeField] private PlayerLoopStage _loop = PlayerLoopStage.LateUpdate;
        [SerializeField] private Transform _target;
        [SerializeField] private Transform _follow;
        [SerializeField] private Vector3 _positonOffset;
        [SerializeField] private Vector3 _rotationOffset;
        [SerializeField] [Min(0f)] private float _positionSmoothing = 0f;
        [SerializeField] [Min(0f)] private float _rotationSmoothing = 0f;

        private const float ConvergedSqrDistance = 0.00000001f;
        private const float ConvergedDot = 0.9999999f;

        private Vector3 _lastFollowPosition;
        private Quaternion _lastFollowRotation;
        private Vector3 _lastTargetPosition;
        private Quaternion _lastTargetRotation;
        private bool _hasLastState;
        private bool _isConverged;

        private void OnEnable() {
#if UNITY_EDITOR
            if (!Application.isPlaying) return;
#endif
            
            _hasLastState = false;
            _loop.Subscribe(this);
        }

        private void OnDisable() {
#if UNITY_EDITOR
            if (!Application.isPlaying) return;
#endif

            _loop.Unsubscribe(this);
        }

        void IUpdate.OnUpdate(float dt) {
            Follow(dt);
        }

        private void Follow(float dt) {
#if UNITY_EDITOR
            if (_follow.IsChildOf(_target)) {
                Debug.Log($"TransformFollow [{gameObject.GetPathInScene()}]: follow transform {_follow} cannot be child of target transform {_target}");
                return;
            }
#endif
            
            _target.GetPositionAndRotation(out var pos, out var rot);
            _follow.GetPositionAndRotation(out var followPos, out var followRot);
            
            var targetPos = followPos + followRot * _positonOffset;
            var targetRot = followRot * Quaternion.Euler(_rotationOffset);
            
            var nextPos = pos.SmoothExpNonZero(targetPos, _positionSmoothing, dt);
            var nextRot = rot.SlerpNonZero(targetRot, _rotationSmoothing, dt);
            
            if (_hasLastState && _isConverged &&
                followPos.Equals(_lastFollowPosition) && followRot.Equals(_lastFollowRotation) &&
                pos.Equals(_lastTargetPosition) && rot.Equals(_lastTargetRotation))
            {
                return;
            }
            
            _isConverged = (nextPos - targetPos).sqrMagnitude <= ConvergedSqrDistance &&
                           Mathf.Abs(Quaternion.Dot(nextRot, targetRot)) >= ConvergedDot;

            if (_isConverged) {
                nextPos = targetPos;
                nextRot = targetRot;
            }

            _target.SetPositionAndRotation(nextPos, nextRot);

            _lastFollowPosition = followPos;
            _lastFollowRotation = followRot;
            _target.GetPositionAndRotation(out _lastTargetPosition, out _lastTargetRotation);
            _hasLastState = true;

#if UNITY_EDITOR
            if (pos != nextPos || rot != nextRot) EditorUtility.SetDirty(_target);
#endif
        }
        
#if UNITY_EDITOR
        [Header("Debug")]
        [SerializeField] private bool _updateInEditor;
        [SerializeField] private bool _showGizmo = true;

        private void LateUpdate() {
            if (!_updateInEditor || Application.isPlaying || _target == null || _follow == null) return;

            Follow(TimeSources.deltaTime);
        }

        private void Reset() {
            _target = transform;
        }

        private void OnValidate() {
            if (Application.isPlaying && enabled && gameObject is { activeSelf: true, activeInHierarchy: true }) _loop.Subscribe(this);   
        }
#endif
    }
    
}