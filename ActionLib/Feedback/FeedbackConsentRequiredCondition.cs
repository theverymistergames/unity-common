using System;
using MisterGames.Actors;
using MisterGames.Actors.Actions;
using MisterGames.Common.Service;
using MisterGames.Feedback;

namespace MisterGames.ActionLib.Feedback {

    [Serializable]
    public sealed class FeedbackConsentRequiredCondition : IActorCondition {

        public bool IsMatch(IActor context) {
            return IsConsentRequired(Services.Get<IFeedbackService>());
        }

        public static bool IsConsentRequired(IFeedbackService service) {
            return service is { Consents: not null, IsCollectionAvailable: true } &&
                   (!HasDecision(service, FeedbackPermission.Diagnostics) && !HasDecision(service, FeedbackPermission.Gamedata) ||
                    service.Consents.IsOutdated(FeedbackPermission.Diagnostics) ||
                    service.Consents.IsOutdated(FeedbackPermission.Gamedata));
        }

        public static bool IsEveryConsentDecided(IFeedbackService service) {
            return service?.Consents == null ||
                   HasDecision(service, FeedbackPermission.Diagnostics) && HasDecision(service, FeedbackPermission.Gamedata) &&
                   !service.Consents.IsOutdated(FeedbackPermission.Diagnostics) &&
                   !service.Consents.IsOutdated(FeedbackPermission.Gamedata);
        }

        private static bool HasDecision(IFeedbackService service, FeedbackPermission permission) {
            return service.GetPermissionState(permission) != FeedbackPermissionState.Unknown;
        }
    }

}
