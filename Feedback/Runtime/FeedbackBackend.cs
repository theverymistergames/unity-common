using System;
using UnityEngine;

namespace MisterGames.Feedback {

    public abstract class FeedbackBackend : ScriptableObject {

        protected static bool IsDevelopment => Application.isEditor || UnityEngine.Debug.isDebugBuild;

        internal abstract string Id { get; }

        internal abstract IFeedbackSender CreateSender(Action<string> logInfo, Action<string> logWarning);
    }

}
