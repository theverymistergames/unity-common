using System;
using UnityEngine;

namespace MisterGames.Feedback {

    [CreateAssetMenu(fileName = nameof(UnityAnalyticsFeedbackBackend), menuName = "MisterGames/Feedback/" + nameof(UnityAnalyticsFeedbackBackend))]
    public sealed class UnityAnalyticsFeedbackBackend : FeedbackBackend {

        [Header("Unity Gaming Services")]
        [Tooltip("Unity Gaming Services environment the analytics events are sent into.")]
        [SerializeField] private string _environmentName = "production";
        [Tooltip("Unity Gaming Services environment used in the editor and in development builds. " +
                 "The release environment is used while it is empty.")]
        [SerializeField] private string _developmentEnvironmentName;

        [Header("Retry")]
        [Tooltip("Delay before the first retry of a failed initialization of Unity Gaming Services, in seconds. " +
                 "It is doubled on each failure.")]
        [SerializeField] [Min(0f)] private float _retryPeriodMinSec = 10f;
        [Tooltip("Max delay between retries of a failed initialization of Unity Gaming Services, in seconds.")]
        [SerializeField] [Min(0f)] private float _retryPeriodMaxSec = 300f;

        public string EnvironmentName => IsDevelopment && !string.IsNullOrWhiteSpace(_developmentEnvironmentName)
            ? _developmentEnvironmentName
            : _environmentName;
        public float RetryPeriodMinSec => _retryPeriodMinSec;
        public float RetryPeriodMaxSec => _retryPeriodMaxSec;

        internal override string Id => "unity_analytics";

        internal override IFeedbackSender CreateSender(Action<string> logInfo, Action<string> logWarning) {
            return new UnityAnalyticsFeedbackSender(this, logInfo, logWarning);
        }
    }

}
