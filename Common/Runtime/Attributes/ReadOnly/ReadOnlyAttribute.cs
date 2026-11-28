using UnityEngine;

namespace MisterGames.Common.Attributes {
    
    public sealed class ReadOnlyAttribute : PropertyAttribute {

        public readonly ReadOnlyMode mode;

        public ReadOnlyAttribute(ReadOnlyMode mode, bool isCollection = false) : base(isCollection) {
            this.mode = mode;
        }

        public ReadOnlyAttribute(bool isCollection = false) : base(isCollection) {
            mode = ReadOnlyMode.Always;
        }
    }

}
