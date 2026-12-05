using System;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace MisterGames.Common.Audio {
    
    public readonly struct AudioHandle : IEquatable<AudioHandle> {

        public static readonly AudioHandle Invalid = default;
        
        public float Volume {
            get => IsValid(out var e) ? e.Source.volume : 0f;
            set => _pool?.SetAudioHandleVolume(_id, value);
        }
        
        internal bool Loop {
            get => IsValid(out var e) && (e.AudioOptions & AudioOptions.Loop) != 0;
            set {
                if (!IsValid(out var e)) return;
                e.AudioOptions = value ? e.AudioOptions | AudioOptions.Loop : e.AudioOptions & ~AudioOptions.Loop;
                e.Source.loop = value;
            }
        }

        internal bool IgnoreGlobalRelease {
            get => IsValid(out var e) && (e.State & AudioElementState.IgnoreGlobalRelease) != 0;
            set {
                if (!IsValid(out var e)) return;
                e.State = value ? e.State | AudioElementState.IgnoreGlobalRelease : e.State & ~AudioElementState.IgnoreGlobalRelease;
            }
        }

        public float FadeOut {
            get => IsValid(out var e) ? e.FadeOut : 0f;
            set { if (IsValid(out var e)) e.FadeOut = value; }
        }

        public float PitchMul {
            get => IsValid(out var e) ? e.PitchMul : 0f;
            set { if (IsValid(out var e)) e.PitchMul = value; }
        }
        
        public float StereoPan {
            get => IsValid(out var e) ? e.Source.panStereo : 0f;
            set { if (IsValid(out var e)) e.Source.panStereo = value; }
        }
        
        public float SpatialBlend {
            get => IsValid(out var e) ? e.SpatialBlend : 0f;
            set {
                if (!IsValid(out var e)) return;

                e.Source.spatialBlend = value;
                e.SpatialBlend = value;
            }
        }
        
        public float AttenuationMul {
            get => IsValid(out var e) ? e.AttenuationMul : 0f;
            set { if (IsValid(out var e)) e.AttenuationMul = value; }
        }

        public float LpCutoffLerp {
            get => IsValid(out var e) ? e.LpCutoffLerp : 0f;
            set { if (IsValid(out var e)) e.LpCutoffLerp = value; }
        }

        public float HpCutoffLerp {
            get => IsValid(out var e) ? e.HpCutoffLerp : 0f;
            set { if (IsValid(out var e)) e.HpCutoffLerp = value; }
        }

        public Vector3 Position {
            get => IsValid(out var e) ? e.Transform.position : default;
            set => _pool?.SetAudioHandlePosition(_id, value);
        }

        public Vector3 LocalPosition {
            get => _pool?.GetAudioHandleLocalPosition(_id) ?? default;
            set => _pool?.SetAudioHandleLocalPosition(_id, value);
        }

        private readonly IAudioPool _pool;
        private readonly int _id;

        public AudioHandle(IAudioPool pool, int id) {
            _pool = pool;
            _id = id;
        }

        /// <summary>
        /// True while the sound is paused by <see cref="Pause"/>, and not by the pool itself.
        /// </summary>
        public bool IsPaused => IsValid(out var e) && (e.PauseState & PauseState.Explicitly) != 0;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Play() {
            if (!IsValid(out var e)) return;
            
            e.PauseState &= ~PauseState.Explicitly;
            if ((e.PauseState & PauseState.ByParent) != 0) return;

            e.Source.UnPause();
            
            // The source was stopped instead of being paused, or has not been started yet.
            if (!e.Source.isPlaying) e.Source.Play();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Pause() {
            if (!IsValid(out var e)) return;
            
            // Pool checks the flag to keep the sound paused and to tell its silence from the end of a clip.
            e.PauseState |= PauseState.Explicitly;
            e.Source.Pause();
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Stop() {
            if (IsValid(out var e)) e.Source.Stop();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Release(bool immediate = false) {
            _pool?.ReleaseAudioHandle(_id, immediate);
        }
        
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsValid() {
            return _pool?.TryGetAudioElement(_id, out _) ?? false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsValid(out IAudioElement audioElement) {
            audioElement = null;
            return _pool?.TryGetAudioElement(_id, out audioElement) ?? false;
        }
        
        public bool Equals(AudioHandle other) => _id == other._id;
        public override bool Equals(object obj) => obj is AudioHandle other && Equals(other);
        public override int GetHashCode() => _id;

        public static bool operator ==(AudioHandle left, AudioHandle right) => left.Equals(right);
        public static bool operator !=(AudioHandle left, AudioHandle right) => !left.Equals(right);

        public override string ToString() {
            return $"AudioHandle({(IsValid(out var audioElement) ? audioElement.ToString() : "invalid")})";
        }
    }
    
}