using System;
using UnityEngine;

namespace MisterGames.Feedback {

    [CreateAssetMenu(fileName = nameof(RedRockFeedbackBackend), menuName = "MisterGames/Feedback/" + nameof(RedRockFeedbackBackend))]
    public sealed class RedRockFeedbackBackend : FeedbackBackend {

        [Header("RedRock Analytics")]
        [Tooltip("Ingest key of the game from the RedRock Analytics panel: pk_ and 24 more characters. " +
                 "Nothing is collected while it is empty.")]
        [SerializeField] private string _key;
        [Tooltip("Ingest key used in the editor and in development builds, for example of a separate dev game " +
                 "in the RedRock Analytics panel. The release key is used while it is empty.")]
        [SerializeField] private string _developmentKey;
        [Tooltip("RedRock Analytics server, the SDK appends /v1/batch itself.")]
        [SerializeField] private string _endpoint = "https://analytics.redrockstudio.ru";
        [Tooltip("Edition of the game: full, demo, playtest or beta. Empty means full.")]
        [SerializeField] private string _edition = "demo";
        [Tooltip("Mark desktop builds as Steam ones.")]
        [SerializeField] private bool _markAsSteam = true;
        [Tooltip("Write every event of the SDK into the console.")]
        [SerializeField] private bool _debug;

        public string Key => IsDevelopment && !string.IsNullOrWhiteSpace(_developmentKey) ? _developmentKey : _key;
        public string Endpoint => _endpoint;
        public string Edition => _edition;
        public bool MarkAsSteam => _markAsSteam;
        public bool Debug => _debug;

        internal override string Id => "redrock";

        internal override IFeedbackSender CreateSender(Action<string> logInfo, Action<string> logWarning) {
#if MISTERGAMES_REDROCK
            if (string.IsNullOrWhiteSpace(Key)) {
                logWarning?.Invoke($"RedRock Analytics key is not set in [{name}], nothing is collected.");
                return null;
            }

            return new RedRockFeedbackSender(this, logInfo, logWarning);
#else
            logWarning?.Invoke("RedRock Analytics package com.redrock.analytics is not installed, nothing is collected.");
            return null;
#endif
        }
    }

}
