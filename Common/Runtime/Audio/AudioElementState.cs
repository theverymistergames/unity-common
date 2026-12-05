using System;

namespace MisterGames.Common.Audio {
    
    [Flags]
    internal enum AudioElementState {
        None = 0,
        MixerGroupAffectedByVolumes = 1,
        IgnoreZeroTimescale = 2,
        IgnoreGlobalRelease = 4,
    }
    
}