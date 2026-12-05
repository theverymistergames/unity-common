using System;
using MisterGames.Common.Attributes;
using MisterGames.Common.Colors;
using UnityEngine;

namespace MisterGames.Common.Localization {
    
    [Serializable]
    public sealed class ColorWrapArgResolver : IArgumentResolver {

        public Color color;
        
        public void Resolve(LocalizationKey key, Locale locale, ref string value) {
            value = $"<color=#{color.ColorToHexRGBA()}>{value}</color>";
        }
    }
}