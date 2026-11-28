using System;
using MisterGames.Tweens;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

namespace MisterGames.TweenLib.Rendering {
    
    [Serializable]
    public sealed class SetReflectionProbeWeightProgressAction : ITweenProgressAction {
        
        public HDAdditionalReflectionData reflectionProbeData;
        [Min(0f)] public float startValue;
        [Min(0f)] public float endValue;
        
        public void OnProgressUpdate(float progress) {
            reflectionProbeData.weight = Mathf.Lerp(startValue, endValue, progress);
        }
    }
    
}