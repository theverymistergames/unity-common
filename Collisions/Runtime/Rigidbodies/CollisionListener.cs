using MisterGames.Common.Layers;
using UnityEngine;

namespace MisterGames.Collisions.Rigidbodies {
    
    public sealed class CollisionListener : CollisionEmitter {
        
        [SerializeField] private LayerMask _layerMask;
        [SerializeField] private bool _collideWithTriggers;
        [SerializeField] [Min(-1)] private int _maxCollisions = -1;
        
        public override event CollisionCallback CollisionEnter = delegate { };
        public override event CollisionCallback CollisionExit = delegate { };

        private bool _enabled;
        private int _collisionCount;

        private void OnEnable() {
            _enabled = true;
            _collisionCount = 0;
        }

        private void OnDisable() {
            _enabled = false;
        }
        
        private void OnCollisionEnter(Collision collision) {
            if (_collisionCount >= _maxCollisions && _maxCollisions >= 0 || !CanCollide(collision.collider)) return;

            _collisionCount++;
            CollisionEnter.Invoke(collision);
        }

        private void OnCollisionExit(Collision collision) {
            if (_collisionCount >= _maxCollisions && _maxCollisions >= 0 || !CanCollide(collision.collider)) return;
            
            CollisionExit.Invoke(collision);
        }

        private bool CanCollide(Collider collider) {
            return _enabled &&
                   (_collideWithTriggers || !collider.isTrigger) &&
                   _layerMask.Contains(collider.gameObject.layer);
        }
    }
    
}