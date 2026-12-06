using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Unity.Services.Analytics;
using Unity.Services.Core;
using Unity.Services.Core.Environments;
using UnityEngine;
using UnityEngine.UnityConsent;

namespace MisterGames.Feedback {

    internal sealed class UnityAnalyticsFeedbackSender : IFeedbackSender {

        private const string EventName = "feedbackLog";
        private const string CategoryParameter = "category";
        private const string LogTypeParameter = "logType";
        private const string MessageParameter = "message";
        private const string StackTraceParameter = "stackTrace";
        private const string ErrorCodeParameter = "errorCode";
        private const string ExceptionTypeParameter = "exceptionType";
        private const string ConsentVersionParameter = "consentVersion";
        private const string DroppedEntriesParameter = "droppedEntries";
        private const string LogTimeParameter = "logTimeUtc";

        private const string DataDeletionStatusKey = "unity.services.analytics.data_deletion_status";
        private const string AnalyticsUserIdKey = "UnityAnalyticsUserId";
        private const int DataDeletionInProgress = 1;

        private readonly UnityAnalyticsFeedbackBackend _settings;
        private readonly Action<string> _logInfo;
        private readonly Action<string> _logWarning;
        private readonly CustomEvent _event = new(EventName);
        private readonly Dictionary<string, CustomEvent> _customEvents = new();

        private InitState _initState;
        private DateTime _nextInitTimeUtc;
        private float _retryPeriodSec;
        private bool _isCollectingRequested;
        private bool _isDeletionRequested;
        private bool _isDisposed;
        private string _lastUserId;

        public event Action OnUserIdChanged = delegate { };

        public bool IsCollecting => _initState == InitState.Initialized && IsConsentGranted();
        public bool CanRequestDataDeletion => true;
        public bool IsDataDeletionPending => _isDeletionRequested || _initState == InitState.Initialized && IsDataDeletionInProgress();
        public bool HasPendingWork => IsDataDeletionPending || _isCollectingRequested && !IsCollecting;

        private enum InitState {
            NotInitialized,
            Initializing,
            Initialized,
        }

        private sealed class CustomEvent : Unity.Services.Analytics.Event {

            public CustomEvent(string name) : base(name) { }

            public void Set(string name, string value) {
                if (!string.IsNullOrEmpty(value)) SetParameter(name, value);
            }

            public void Set(string name, int value) {
                SetParameter(name, value);
            }

            public void Set(string name, float value) {
                SetParameter(name, value);
            }

            public void Set(string name, bool value) {
                SetParameter(name, value);
            }

            public void Set(string name, DateTime value) {
                SetParameter(name, value);
            }
        }

        public UnityAnalyticsFeedbackSender(UnityAnalyticsFeedbackBackend settings, Action<string> logInfo, Action<string> logWarning) {
            _settings = settings;
            _logInfo = logInfo;
            _logWarning = logWarning;
            _retryPeriodSec = settings.RetryPeriodMinSec;
            _nextInitTimeUtc = DateTime.UtcNow;
            _lastUserId = GetUserId();

            SetConsent(granted: false);
        }

        public void Dispose() {
            _isDisposed = true;
        }

        public void SetCollecting(bool collecting) {
            _isCollectingRequested = collecting;
            Update();
        }

        public void RequestDataDeletion() {
            _isDeletionRequested = true;
            Update();
        }

        public string GetUserId() {
            string userId = PlayerPrefs.GetString(AnalyticsUserIdKey, string.Empty);
            return string.IsNullOrEmpty(userId) ? null : userId;
        }

        public void Update() {
            if (_isDisposed) return;

            if ((_isCollectingRequested || _isDeletionRequested) && _initState == InitState.NotInitialized &&
                DateTime.UtcNow >= _nextInitTimeUtc)
            {
                InitializeAsync().Forget();
            }

            if (_initState != InitState.Initialized) {
                if (!_isCollectingRequested) SetConsent(granted: false);
                return;
            }

            if (_isDeletionRequested) {
                _isDeletionRequested = false;

                SetConsent(granted: false);
                AnalyticsService.Instance.RequestDataDeletion();

                _logInfo("analytics data deletion is requested, collection is paused until the request is sent.");
            }

            bool granted = _isCollectingRequested && !IsDataDeletionInProgress();
            bool wasGranted = IsConsentGranted();

            SetConsent(granted);

            if (granted != wasGranted) _logInfo($"analytics data collection is {(granted ? "started" : "stopped")}.");

            CheckUserId();
        }

        private void CheckUserId() {
            string userId = GetUserId();
            if (userId == _lastUserId) return;

            _lastUserId = userId;
            OnUserIdChanged.Invoke();
        }

        public void Record(FeedbackEntry entry) {
            if (!IsCollecting) return;

            _event.Set(CategoryParameter, entry.category);
            _event.Set(LogTypeParameter, entry.type);
            _event.Set(MessageParameter, entry.message);
            _event.Set(StackTraceParameter, entry.stack);
            _event.Set(ErrorCodeParameter, entry.code);
            _event.Set(ExceptionTypeParameter, entry.exception);
            _event.Set(ConsentVersionParameter, entry.consentVersion);
            _event.Set(LogTimeParameter, entry.timeUtc);

            if (entry.dropped > 0) _event.Set(DroppedEntriesParameter, entry.dropped);

            AnalyticsService.Instance.RecordEvent(_event);
        }

        public void RecordEvent(FeedbackEntry entry) {
            if (!IsCollecting) return;

            if (!_customEvents.TryGetValue(entry.name, out var customEvent)) {
                customEvent = new CustomEvent(entry.name);
                _customEvents[entry.name] = customEvent;
            }

            var parameters = entry.parameters;

            for (int i = 0; i < parameters?.Length; i++) {
                var parameter = parameters[i];
                if (string.IsNullOrEmpty(parameter.key)) continue;

                switch (parameter.type) {
                    case FeedbackEventParamType.Int:
                        customEvent.Set(parameter.key, parameter.intValue);
                        break;

                    case FeedbackEventParamType.Float:
                        customEvent.Set(parameter.key, parameter.floatValue);
                        break;

                    case FeedbackEventParamType.Bool:
                        customEvent.Set(parameter.key, parameter.boolValue);
                        break;

                    default:
                        customEvent.Set(parameter.key, parameter.stringValue);
                        break;
                }
            }

            AnalyticsService.Instance.RecordEvent(customEvent);
        }

        private async UniTaskVoid InitializeAsync() {
            _initState = InitState.Initializing;

            try {
                var options = new InitializationOptions();
                if (!string.IsNullOrWhiteSpace(_settings.EnvironmentName)) options.SetEnvironmentName(_settings.EnvironmentName);

                await UnityServices.InitializeAsync(options);
            }
            catch (Exception e) {
                _initState = InitState.NotInitialized;
                _nextInitTimeUtc = DateTime.UtcNow.AddSeconds(_retryPeriodSec);

                _logWarning($"Unity Gaming Services are not initialized, retry in {_retryPeriodSec:0} s: {e.Message}");

                _retryPeriodSec = Mathf.Min(_retryPeriodSec * 2f, _settings.RetryPeriodMaxSec);
                return;
            }

            _initState = InitState.Initialized;
            _retryPeriodSec = _settings.RetryPeriodMinSec;

            _logInfo($"Unity Gaming Services are initialized, environment [{_settings.EnvironmentName}].");

            Update();
        }

        private static bool IsDataDeletionInProgress() {
            return PlayerPrefs.GetInt(DataDeletionStatusKey, 0) == DataDeletionInProgress;
        }

        private static bool IsConsentGranted() {
            return EndUserConsent.GetConsentState().AnalyticsIntent == ConsentStatus.Granted;
        }

        private static void SetConsent(bool granted) {
            var state = EndUserConsent.GetConsentState();
            var status = granted ? ConsentStatus.Granted : ConsentStatus.Denied;

            if (state.AnalyticsIntent == status) return;

            state.AnalyticsIntent = status;
            EndUserConsent.SetConsentState(state);
        }
    }

}
