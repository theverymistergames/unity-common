using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MisterGames.Actors;
using MisterGames.Actors.Actions;
using MisterGames.Common.Attributes;
using MisterGames.Common.Audio;
using MisterGames.Common.Maths;
using MisterGames.Common.Service;
using UnityEngine;
using UnityEngine.Audio;
using Random = UnityEngine.Random;

namespace MisterGames.ActionLib.Sounds {

    [Serializable]
    public sealed class PlayMusicAction : IActorAction {

        [Header("Settings")]
        [MinMaxSlider(0f, 1f)] public Vector2 startTime;
        [Range(0f, 3f)] public float volume = 1f;
        [Range(0f, 3f)] public float pitch = 1f;
        [Range(0f, 3f)] public float pitchRandomAdd;
        public bool loop;
        [VisibleIf(nameof(loop))] public float loopDelay;
        public bool affectedByTimescale;

        [Header("Fade")]
        [Min(-1f)] public float fadeIn = -1f;
        [Min(-1f)] public float fadeOut = -1f;
        public MusicStartOptions startOptions = MusicStartOptions.WaitPreviousFadeOut;
        
        public CancellationTokenMode cancellationTokenMode;
        
        [Tooltip("Leave null to use default group")]
        public AudioMixerGroup mixerGroup;

        [Space]
        public AudioClip[] audioClipVariants;

        public enum CancellationTokenMode {
            ActionToken,
            ActorToken,
            NoneToken,
        }

        public UniTask Apply(IActor context, CancellationToken cancellationToken = default) {
            PlayMusic(context, cancellationToken);
            return default;
        }

        public AudioHandle PlayMusic(IActor context, CancellationToken cancellationToken) {
            if (audioClipVariants is not { Length: > 0 } ||
                AudioPool.Main is not { } pool ||
                !Services.TryGet(out IMusicService musicService))
            {
                return default;
            }

            var clip = pool.ShuffleClips(audioClipVariants);
            if (clip == null) return default;

            cancellationToken = cancellationTokenMode switch {
                CancellationTokenMode.ActionToken => cancellationToken,
                CancellationTokenMode.ActorToken => context.DestroyToken,
                CancellationTokenMode.NoneToken => CancellationToken.None,
                _ => throw new ArgumentOutOfRangeException()
            };

            return musicService.StartMusic(
                clip,
                volume,
                pitch + Random.Range(-pitchRandomAdd, pitchRandomAdd),
                startTime.GetRandomInRange(),
                loop,
                loopDelay,
                affectedByTimescale,
                mixerGroup,
                fadeIn,
                fadeOut,
                startOptions,
                cancellationToken
            );
        }
    }

}
