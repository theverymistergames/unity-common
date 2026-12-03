using System;
using UnityEngine;

namespace MisterGames.Feedback {

    [CreateAssetMenu(fileName = nameof(NoCollectionFeedbackBackend), menuName = "MisterGames/Feedback/" + nameof(NoCollectionFeedbackBackend))]
    public sealed class NoCollectionFeedbackBackend : FeedbackBackend {

        internal override string Id => "none";

        internal override IFeedbackSender CreateSender(Action<string> logInfo, Action<string> logWarning) {
            return null;
        }
    }

}
