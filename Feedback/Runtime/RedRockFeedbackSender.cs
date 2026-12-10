#if MISTERGAMES_REDROCK
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using RedRock.Analytics;
using UnityEngine;
using Object = UnityEngine.Object;

namespace MisterGames.Feedback {

    internal sealed class RedRockFeedbackSender :
        IFeedbackSender,
        IFeedbackEventHandler<FeedbackLevelStartEvent>,
        IFeedbackEventHandler<FeedbackLevelCompleteEvent>,
        IFeedbackEventHandler<FeedbackLevelAbandonEvent>,
        IFeedbackEventHandler<FeedbackRunStartEvent>,
        IFeedbackEventHandler<FeedbackRunProgressEvent>,
        IFeedbackEventHandler<FeedbackRunEndEvent>,
        IFeedbackEventHandler<FeedbackDeathEvent>,
        IFeedbackEventHandler<FeedbackGameReadyEvent>,
        IFeedbackEventHandler<FeedbackScreenEvent>
    {

        private const string EventName = "feedback_log";
        private const string CategoryParameter = "category";
        private const string LogTypeParameter = "log_type";
        private const string MessageParameter = "message";
        private const string ErrorCodeParameter = "error_code";
        private const string ExceptionTypeParameter = "exception_type";
        private const string ConsentVersionParameter = "consent_version";
        private const string DroppedEntriesParameter = "dropped_entries";
        private const string LogTimeParameter = "log_time_utc";
        private const string LogTimeFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        private const string LogEntryType = "Log";

        private const string RunnerObjectName = "[RedRock Analytics]";
        private const string QueueFileName = "redrock_analytics_queue.jsonl";
        private const string PlayerIdKey = "redrock_analytics_player_id";

        private static bool _isSdkStopped;

        private readonly RedRockFeedbackBackend _settings;
        private readonly Action<string> _logInfo;
        private readonly Action<string> _logWarning;
        private readonly Dictionary<string, object> _props = new();
        private readonly Dictionary<string, string> _snakeCaseNames = new();

        private bool _isCollectingRequested;
        private string _lastUserId;

        public event Action OnUserIdChanged = delegate { };

        public bool IsCollecting => _isCollectingRequested && !_isSdkStopped && RedRockAnalytics.IsInitialized;
        public bool HasPendingWork => false;
        public bool CanRequestDataDeletion => false;
        public bool IsDataDeletionPending => false;

        public RedRockFeedbackSender(RedRockFeedbackBackend settings, Action<string> logInfo, Action<string> logWarning) {
            _settings = settings;
            _logInfo = logInfo;
            _logWarning = logWarning;
            _lastUserId = GetUserId();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() {
            _isSdkStopped = false;
        }

        public void Dispose() { }

        public void Update() { }

        public void SetCollecting(bool collecting) {
            _isCollectingRequested = collecting;

            if (collecting) StartSdk();
            else StopSdk();
        }

        public void RequestDataDeletion() {
            string playerId = GetUserId();

            StopSdk();
            DeleteQueueFile();

            PlayerPrefs.DeleteKey(PlayerIdKey);
            PlayerPrefs.Save();

            CheckUserId();

            _logWarning($"RedRock Analytics has no data deletion request: the local queue and player id are removed, " +
                        $"the data of player {playerId} must be deleted on the RedRock Analytics side manually.");
        }

        public string GetUserId() {
            string playerId = RedRockAnalytics.IsInitialized
                ? RedRockAnalytics.PlayerId
                : PlayerPrefs.GetString(PlayerIdKey, string.Empty);

            return string.IsNullOrEmpty(playerId) ? null : playerId;
        }

        public void Record(FeedbackEntry entry) {
            if (!IsCollecting) return;

            if (entry.type != LogEntryType) {
                RedRockAnalytics.Error(entry.message, entry.stack);
                return;
            }

            _props.Clear();
            _props[CategoryParameter] = entry.category;
            _props[LogTypeParameter] = entry.type;
            _props[MessageParameter] = entry.message;
            _props[ConsentVersionParameter] = entry.consentVersion;
            _props[LogTimeParameter] = entry.timeUtc.ToString(LogTimeFormat, CultureInfo.InvariantCulture);

            if (!string.IsNullOrEmpty(entry.code)) _props[ErrorCodeParameter] = entry.code;
            if (!string.IsNullOrEmpty(entry.exception)) _props[ExceptionTypeParameter] = entry.exception;
            if (entry.dropped > 0) _props[DroppedEntriesParameter] = entry.dropped;

            RedRockAnalytics.Event(EventName, null, _props);
        }

        public void RecordEvent(FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.Event(ToSnakeCase(entry.name), null, GetProps(entry));
        }

        void IFeedbackEventHandler<FeedbackLevelStartEvent>.Handle(FeedbackLevelStartEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.LevelStart(feedbackEvent.Level, feedbackEvent.Attempt);
        }

        void IFeedbackEventHandler<FeedbackLevelCompleteEvent>.Handle(FeedbackLevelCompleteEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            double? duration = feedbackEvent.DurationSec >= 0f ? feedbackEvent.DurationSec : null;

            RedRockAnalytics.LevelComplete(feedbackEvent.Level, durationSec: duration, props: GetProps(entry));
        }

        void IFeedbackEventHandler<FeedbackLevelAbandonEvent>.Handle(FeedbackLevelAbandonEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.LevelAbandon(feedbackEvent.Level);
        }

        void IFeedbackEventHandler<FeedbackRunStartEvent>.Handle(FeedbackRunStartEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.RunStart(feedbackEvent.Mode, GetProps(entry));
        }

        void IFeedbackEventHandler<FeedbackRunProgressEvent>.Handle(FeedbackRunProgressEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.RunProgress(feedbackEvent.Depth, feedbackEvent.Label);
        }

        void IFeedbackEventHandler<FeedbackRunEndEvent>.Handle(FeedbackRunEndEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.RunEnd(GetRunResult(feedbackEvent.Result), props: GetProps(entry));
        }

        void IFeedbackEventHandler<FeedbackDeathEvent>.Handle(FeedbackDeathEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            int? wave = feedbackEvent.Wave >= 0 ? feedbackEvent.Wave : null;
            var props = GetProps(entry);

            if (feedbackEvent.Position is { } position) {
                RedRockAnalytics.Death(feedbackEvent.Cause, position, xz: true, wave: wave, props: props);
                return;
            }

            RedRockAnalytics.Death(feedbackEvent.Cause, wave: wave, props: props);
        }

        void IFeedbackEventHandler<FeedbackGameReadyEvent>.Handle(FeedbackGameReadyEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.GameReady();
        }

        void IFeedbackEventHandler<FeedbackScreenEvent>.Handle(FeedbackScreenEvent feedbackEvent, FeedbackEntry entry) {
            if (!IsCollecting) return;

            RedRockAnalytics.Screen(feedbackEvent.Screen);
        }

        private Dictionary<string, object> GetProps(FeedbackEntry entry) {
            _props.Clear();

            var parameters = entry.parameters;

            for (int i = 0; i < parameters?.Length; i++) {
                var parameter = parameters[i];
                if (string.IsNullOrEmpty(parameter.key)) continue;

                _props[ToSnakeCase(parameter.key)] = GetValue(parameter);
            }

            return _props;
        }

        private static string GetRunResult(FeedbackRunResult result) {
            return result switch {
                FeedbackRunResult.Win => RunResult.Win,
                FeedbackRunResult.Lose => RunResult.Lose,
                FeedbackRunResult.Quit => RunResult.Quit,
                FeedbackRunResult.Death => RunResult.Death,
                _ => throw new ArgumentOutOfRangeException(nameof(result), result, null),
            };
        }

        private static object GetValue(FeedbackEventParam parameter) {
            return parameter.type switch {
                FeedbackEventParamType.Int => parameter.intValue,
                FeedbackEventParamType.Float => parameter.floatValue,
                FeedbackEventParamType.Bool => parameter.boolValue,
                _ => parameter.stringValue,
            };
        }

        private string ToSnakeCase(string name) {
            if (_snakeCaseNames.TryGetValue(name, out string result)) return result;

            var builder = new StringBuilder(name.Length + 4);

            for (int i = 0; i < name.Length; i++) {
                char c = name[i];

                if (char.IsUpper(c)) {
                    if (i > 0 && name[i - 1] != '_' && !char.IsUpper(name[i - 1])) builder.Append('_');
                    builder.Append(char.ToLowerInvariant(c));
                    continue;
                }

                builder.Append(c);
            }

            result = builder.ToString();
            _snakeCaseNames[name] = result;

            return result;
        }

        private void StartSdk() {
            if (RedRockAnalytics.IsInitialized) return;

            if (_isSdkStopped) {
                _logWarning("RedRock Analytics was stopped in this session and can not be initialized twice, " +
                            "collection resumes on the next launch.");
                return;
            }

            RedRockAnalytics.Init(CreateConfig());

            _logInfo($"RedRock Analytics is initialized: {_settings.Endpoint}, edition [{_settings.Edition}].");

            CheckUserId();
        }

        private void CheckUserId() {
            string userId = GetUserId();
            if (userId == _lastUserId) return;

            _lastUserId = userId;
            OnUserIdChanged.Invoke();
        }

        private void StopSdk() {
            if (!RedRockAnalytics.IsInitialized || _isSdkStopped) return;

            _isSdkStopped = true;

            var runner = GameObject.Find(RunnerObjectName);

            if (runner == null) {
                _logWarning($"RedRock Analytics runner [{RunnerObjectName}] is not found, " +
                            $"the SDK can keep sending its own events until the game is restarted.");
                return;
            }

            Object.Destroy(runner);
            DeleteQueueFile();

            _logInfo("RedRock Analytics is stopped until the next launch, its unsent events are removed.");
        }

        private void DeleteQueueFile() {
            try {
                string path = Path.Combine(Application.persistentDataPath, QueueFileName);

                if (File.Exists(path)) File.Delete(path);
                if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp");
            }
            catch (Exception e) {
                _logWarning($"can not remove RedRock Analytics queue file: {e.Message}");
            }
        }

        private AnalyticsConfig CreateConfig() {
            return new AnalyticsConfig {
                Key = _settings.Key,
                Endpoint = _settings.Endpoint,
                Build = Application.version,
                Edition = _settings.Edition,
                MarkAsSteam = _settings.MarkAsSteam,
                Debug = _settings.Debug,
                AutoClicks = false,
                AutoErrors = false,
                AutoScreens = false,
                AutoViewport = false,
                AutoPerf = false,
                AutoActivity = false,
                AutoBoot = false,
                Crumbs = false,
                RemoteConfig = false,
                Surveys = false,
            };
        }
    }

}
#endif
