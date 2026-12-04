using System;
using MisterGames.Actors;
using MisterGames.Actors.Actions;
using MisterGames.Common.GameObjects;
using Object = UnityEngine.Object;

namespace MisterGames.ActionLib.GameObjects {

    [Serializable]
    public sealed class ObjectEnabledCondition : IActorCondition {

        public Object target;
        public bool shouldBeEnabled = true;

        public bool IsMatch(IActor context) {
            return target.IsEnabled() == shouldBeEnabled;
        }
    }

}
