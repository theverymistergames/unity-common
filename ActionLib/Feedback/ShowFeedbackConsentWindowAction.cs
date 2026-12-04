using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using MisterGames.Actors;
using MisterGames.Actors.Actions;
using MisterGames.Common.Service;
using MisterGames.Feedback;
using MisterGames.UI.Navigation;
using MisterGames.UI.Windows;
using UnityEngine;

namespace MisterGames.ActionLib.Feedback {

    [Serializable]
    public sealed class ShowFeedbackConsentWindowAction : IActorAction {

        public UiWindow window;

        public async UniTask Apply(IActor context, CancellationToken cancellationToken = default) {
            var service = Services.Get<IFeedbackService>();
            if (!FeedbackConsentRequiredCondition.IsConsentRequired(service)) return;

            if (window == null) {
                Debug.LogWarning($"{nameof(ShowFeedbackConsentWindowAction)}: consent is required, but the consent window is not set.");
                return;
            }

            var windows = Services.Get<IUiWindowService>();
            windows?.SetWindowState(window, UiWindowState.Opened);

            await UniTask
                .WaitUntil(() => FeedbackConsentRequiredCondition.IsEveryConsentDecided(service), cancellationToken: cancellationToken)
                .SuppressCancellationThrow();

            if (window != null) windows?.SetWindowState(window, UiWindowState.Closed);
        }
    }

}
