using MisterGames.Actors;
using MisterGames.Character.Core;
using MisterGames.Common.Attributes;
using UnityEngine;

namespace MisterGames.Character.Behaviours {
    
    public sealed class CharacterDataOverride : MonoBehaviour {
        
        [SerializeReference] [SubclassSelector] private IActorData[] _actorData;

        private IActor _hero;
        
        private void OnEnable() {
            _hero = CharacterSpawner.Instance.GetCharacter();
            _hero?.SetDataOverrides(this, _actorData);
        }

        private void OnDisable() {
            _hero?.RemoveDataOverrides(this, _actorData);
        }
    }
    
}