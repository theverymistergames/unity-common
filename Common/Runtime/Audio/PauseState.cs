using System;

namespace MisterGames.Common.Audio {
    
    [Flags]
    internal enum PauseState {
        None = 0,
        ByTimescale = 1,
        ByFocus = 2,
        Explicitly = 4,
        ByParent = 8,
    }
    
}