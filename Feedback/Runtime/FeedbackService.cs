using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using MisterGames.Common.Async;
using MisterGames.Common.Service;
using MisterGames.Common.Steam;
using MisterGames.Common.Strings;
using UnityEngine;

namespace MisterGames.Feedback {

    /// <summary>
    /// Collects feedback entries and records them into the backend chosen by the country of the player:
    /// the country Steam reports by the IP address is matched against the backends of <see cref="FeedbackServiceConfig"/>.
    /// Nothing is collected and no backend starts collecting until one of the permissions is granted.
    ///
    /// <see cref="AppendLog"/> can be called from any thread and only puts an entry into a queue.
    /// The queue is recorded into the backend on the main thread.
    ///
    /// Unity Analytics backend records the event "feedbackLog", every parameter is optional:
    /// category (string), logType (string), message (string), stackTrace (string), errorCode (string),
    /// exceptionType (string), consentVersion (integer), droppedEntries (integer), logTimeUtc (timestamp).
    /// The event and its parameters must be defined in the Event Manager of the Unity Analytics dashboard,
    /// an event without a schema is ignored.
    /// </summary>
    public sealed class FeedbackService : IFeedbackService, IDisposable {

#if UNITY_EDITOR
        private const string PersistentDataPathSuffix = "_editor";
#else
        private const string PersistentDataPathSuffix = "";
#endif
        private const string EntryType = "Log";
        private const string PlayerIdKey = "MisterGames.Feedback.PlayerId";
        private const string InstallationSecretKey = "MisterGames.Feedback.InstallationSecret";
        private const string LegacyOutboxFolder = "outbox";
        private const string LegacyRequestsFolder = "consent/requests";
        private const string LegacyDataHistoryFile = "consent/data_history.json";
        private const string CountryKey = "MisterGames.Feedback.Country";
        private const string UsedBackendsKey = "MisterGames.Feedback.UsedBackends";
        private const string DataDeletedKey = "MisterGames.Feedback.DataDeleted";
        private const string PendingDeletionsKey = "MisterGames.Feedback.PendingDeletions";
        private const char UsedBackendsSeparator = ';';
        private const string NoBackendName = "none";
        private const int GeoNameBufferLength = 16;

        private static readonly FeedbackPermission[] Categories = { FeedbackPermission.Diagnostics, FeedbackPermission.Gamedata };

        private readonly ConcurrentQueue<FeedbackEntry>[] _queues = { new(), new() };
        private readonly List<(string id, IFeedbackSender sender)> _deletionSenders = new();
        private readonly int[] _droppedCounts = new int[2];
        private readonly object _forwardLock = new();
        private readonly string _logPrefix = nameof(FeedbackService).FormatColorOnlyForEditor(Color.white);

        private FeedbackServiceConfig _config;
        private FeedbackConsents _consents;
        private FeedbackBackend _backend;
        private IFeedbackSender _sender;
        private CancellationTokenSource _cts;
        private string _country;
        private int _initializeFrame;
        private bool _isEnabled;
        private bool _isBackendResolved;
        private bool _isCountryOverridden;
        private bool _isCountryFallback;
        private bool _isDeletionRequestedBeforeResolve;
        private bool _isSenderDeletionPending;
        private volatile bool _isCollectionAvailable = true;
        private volatile bool _isLoggingInternal;
        private string _lastDataRequestCodes = string.Empty;

        public event Action<string> OnDataRequestCodesChanged = delegate { };

        private int _maxEntriesInQueue;
        private int _maxMessageLength;

        private int _lastForwardedHash;
        private int _sameMessageCount;

        private bool EnableLogs => _config == null || _config.EnableLogs;

        public FeedbackConsents Consents => _consents;
        public string PrivacyPolicyUrl => _config == null ? string.Empty : _config.PrivacyPolicyUrl;
        public string ContactEmail => _config == null ? string.Empty : _config.ContactEmail;

        public bool IsCollectionAvailable {
            get {
                EnsureBackend();
                return _isCollectionAvailable;
            }
        }

        public bool CanRequestDataDeletion {
            get {
                EnsureBackend();
                return _sender == null || _sender.CanRequestDataDeletion;
            }
        }

        /// <summary>
        /// Appends an entry into the send queue of the registered feedback service, if there is one.
        /// Can be called from any thread.
        /// </summary>
        public static void Log(FeedbackPermission category, string message) {
            Services.Get<IFeedbackService>()?.AppendLog(category, message);
        }

        public static void TrackEvent(FeedbackPermission category, string name, FeedbackEventParams parameters = null) {
            Services.Get<IFeedbackService>()?.AppendEvent(category, name, parameters);
        }

        public static void TrackEvent(FeedbackPermission category, FeedbackEvent feedbackEvent, FeedbackEventParams parameters = null) {
            Services.Get<IFeedbackService>()?.AppendEvent(category, feedbackEvent, parameters);
        }

        public static bool HasDiagnosticsPermission() {
            var service = Services.Get<IFeedbackService>();
            return service != null && service.HasPermission(FeedbackPermission.Diagnostics);
        }

        public static bool HasGamedataPermission() {
            var service = Services.Get<IFeedbackService>();
            return service != null && service.HasPermission(FeedbackPermission.Gamedata);
        }

        public void Initialize(FeedbackServiceConfig config) {
            _config = config;

            if (config == null) {
                LogWarning("config is not set, feedback is not sent.");
                return;
            }

            string dataPath = Application.persistentDataPath + PersistentDataPathSuffix;
            _consents = new FeedbackConsents(config, dataPath);

            DeleteLegacyData(dataPath);

            if (!IsEnabledForPlayer(config)) return;

            _isEnabled = true;
            _maxEntriesInQueue = config.MaxEntriesInQueue;
            _maxMessageLength = config.MaxMessageLength;
            _initializeFrame = Time.frameCount;

            _consents.OnChanged += OnConsentChanged;

            if (config.ForwardUnityLogs) Application.logMessageReceivedThreaded += OnLogMessageReceivedThreaded;

            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;

            ResolveBackendOnNextFrame().Forget();
            UpdateRunner();
        }

        /// <summary>
        /// The editor and a development build are the two places where the logs are already at hand,
        /// so neither of them sends anything unless it is asked to. A release build always sends.
        /// </summary>
        private static bool IsEnabledForPlayer(FeedbackServiceConfig config) {
            if (Application.isEditor) return config.EnableInEditor;

            return !Debug.isDebugBuild || config.EnableInDevelopmentBuild;
        }

        public void Dispose() {
            Application.logMessageReceivedThreaded -= OnLogMessageReceivedThreaded;
            Application.quitting -= OnApplicationQuitting;
            if (_consents != null) _consents.OnChanged -= OnConsentChanged;

            AsyncExt.DisposeCts(ref _cts);

            if (!_isEnabled) return;

            _isEnabled = false;

            RecordQueues();
            if (_sender != null) _sender.OnUserIdChanged -= OnSenderUserIdChanged;
            _sender?.Dispose();

            for (int i = 0; i < _deletionSenders.Count; i++) {
                _deletionSenders[i].sender.Dispose();
            }

            _deletionSenders.Clear();
        }

        public void AppendLog(FeedbackPermission category, string message) {
            AppendLog(category, message, EntryType, stack: null, code: null, exception: null);
        }

        public void AppendEvent(FeedbackPermission category, string name, FeedbackEventParams parameters) {
            if (string.IsNullOrEmpty(name)) return;

            AppendEvent(category, name, feedbackEvent: null, parameters);
        }

        public void AppendEvent(FeedbackPermission category, FeedbackEvent feedbackEvent, FeedbackEventParams parameters) {
            if (feedbackEvent == null) return;

            AppendEvent(category, feedbackEvent.Name, feedbackEvent, parameters);
        }

        private void AppendEvent(FeedbackPermission category, string name, FeedbackEvent feedbackEvent, FeedbackEventParams parameters) {
            if (!CanAppend(category, out int index)) return;

            Enqueue(index, new FeedbackEntry {
                kind = FeedbackEntryKind.Event,
                timeUtc = DateTime.UtcNow,
                category = FeedbackConsents.GetCategoryName(category),
                consentVersion = _consents.GetGrantedNoticeVersion(category),
                name = name,
                parameters = CopyParameters(parameters),
                feedbackEvent = feedbackEvent,
            });
        }

        private bool CanAppend(FeedbackPermission category, out int index) {
            index = -1;
            return _isEnabled && !_isLoggingInternal && _isCollectionAvailable &&
                   _consents != null && _consents.IsGranted(category) && TryGetIndex(category, out index);
        }

        private FeedbackEventParam[] CopyParameters(FeedbackEventParams parameters) {
            if (parameters == null || parameters.Count == 0) return Array.Empty<FeedbackEventParam>();

            var copy = new FeedbackEventParam[parameters.Count];

            for (int i = 0; i < copy.Length; i++) {
                var parameter = parameters[i];
                copy[i] = parameter.type == FeedbackEventParamType.String
                    ? parameter.WithString(TruncateValue(parameter.stringValue))
                    : parameter;
            }

            return copy;
        }

        private string TruncateValue(string value) {
            return value is { Length: > 0 } && value.Length > _maxMessageLength ? value[.._maxMessageLength] : value;
        }

        private void Enqueue(int index, FeedbackEntry entry) {
            var queue = _queues[index];

            entry.dropped = Interlocked.Exchange(ref _droppedCounts[index], 0);
            queue.Enqueue(entry);

            while (queue.Count > _maxEntriesInQueue && queue.TryDequeue(out var dropped)) {
                Interlocked.Add(ref _droppedCounts[index], dropped.dropped + 1);
            }
        }

        public bool HasPermission(FeedbackPermission permission) {
            return _isCollectionAvailable && _consents != null && _consents.IsGranted(permission);
        }

        public FeedbackPermissionState GetPermissionState(FeedbackPermission permission) {
            return _consents?.GetState(permission) ?? FeedbackPermissionState.Unknown;
        }

        public void SetPermissionState(FeedbackPermission permission, FeedbackPermissionState state) {
            if (_consents == null) {
                LogWarning($"can not set permission {permission} to {state}, config is not set.");
                return;
            }

            _consents.Set(permission, state);

            LogInfo($"permission {permission} is set to {state}.");
        }

        public string GetDataRequestCodes() {
            EnsureBackend();
            return GetCurrentDataRequestCodes();
        }

        public string RequestDataCopy() {
            EnsureBackend();
            string userId = _sender?.GetUserId();

            if (string.IsNullOrEmpty(userId)) {
                LogInfo("data copy can not be requested, no analytics data has been collected in this session.");
                return null;
            }

            LogInfo($"data copy is requested for analytics user {userId}.");
            return userId;
        }

        public string DeleteDataAndDisableCollection() {
            if (_consents == null) {
                LogWarning("can not delete data and disable collection, config is not set.");
                return null;
            }

            EnsureBackend();
            string userId = _sender?.GetUserId();

            for (int i = 0; i < Categories.Length; i++) {
                if (GetPermissionState(Categories[i]) != FeedbackPermissionState.Denied) {
                    SetPermissionState(Categories[i], FeedbackPermissionState.Denied);
                }
            }

            if (!_isEnabled) {
                LogWarning("can not request data deletion, feedback is not enabled.");
                return null;
            }

            RequestDataDeletion();
            RemoveId(UsedBackendsKey, GetBackendId(_backend));

            PlayerPrefs.DeleteKey(CountryKey);
            PlayerPrefs.SetInt(DataDeletedKey, 1);
            PlayerPrefs.Save();

            NotifyDataRequestCodes();

            UpdateRunner();

            LogInfo($"data deletion is requested for user {userId}, collection is disabled.");
            return userId;
        }

        private bool HasAnyPermission() {
            return HasPermission(FeedbackPermission.Diagnostics) || HasPermission(FeedbackPermission.Gamedata);
        }

        private void OnConsentChanged(FeedbackPermission category, FeedbackConsents.Change change) {
            if (!_isEnabled) return;

            if (change.current is { state: FeedbackPermissionState.Granted } && PlayerPrefs.HasKey(DataDeletedKey)) {
                PlayerPrefs.DeleteKey(DataDeletedKey);
                PlayerPrefs.Save();

                NotifyDataRequestCodes();
            }

            if (!HasPermission(category)) ClearCategory(category);

            if (_isBackendResolved) ApplyCollecting();

            if (change.IsRevoked && _consents.IsDataDeletedOnRevoke(category)) RequestDataDeletion();

            UpdateRunner();
        }

        private async UniTaskVoid ResolveBackendOnNextFrame() {
            await UniTask.NextFrame();
            EnsureBackend();
        }

        private void EnsureBackend() {
            if (_isBackendResolved || !_isEnabled || Time.frameCount <= _initializeFrame) return;

            _isBackendResolved = true;
            _country = GetCountry(out _isCountryOverridden, out _isCountryFallback);
            _backend = SelectBackend(_country);
            _sender = _backend == null ? null : _backend.CreateSender(LogInfo, LogWarning);
            _isCollectionAvailable = _sender != null;

            if (_sender != null) _sender.OnUserIdChanged += OnSenderUserIdChanged;

            LogInfo($"country [{_country ?? "unknown"}]{(_isCountryOverridden ? " (override)" : _isCountryFallback ? " (windows region)" : string.Empty)}, " +
                    $"backend [{(_backend == null ? NoBackendName : _backend.name)}], " +
                    $"collection is {(_isCollectionAvailable ? "available" : "not available")}.");

            if (!_isCollectionAvailable) {
                for (int i = 0; i < Categories.Length; i++) {
                    ClearCategory(Categories[i]);
                }
            }

            ApplyCollecting();
            ResumePendingDeletions();

            if (_isDeletionRequestedBeforeResolve) {
                _isDeletionRequestedBeforeResolve = false;
                RequestDataDeletion();
            }

            UpdateRunner();
            NotifyDataRequestCodes();
        }

        private void OnSenderUserIdChanged() {
            NotifyDataRequestCodes();
        }

        private string GetCurrentDataRequestCodes() {
            return PlayerPrefs.HasKey(DataDeletedKey) ? string.Empty : _sender?.GetUserId() ?? string.Empty;
        }

        private void NotifyDataRequestCodes() {
            string codes = GetCurrentDataRequestCodes();
            if (codes == _lastDataRequestCodes) return;

            _lastDataRequestCodes = codes;
            OnDataRequestCodesChanged.Invoke(codes);
        }

        private string GetCountry(out bool isOverridden, out bool isFallback) {
            string countryOverride = _config.CountryOverride;
            isOverridden = (Application.isEditor || Debug.isDebugBuild) && !string.IsNullOrWhiteSpace(countryOverride);
            isFallback = false;

            if (isOverridden) return NormalizeCountry(countryOverride);

            if (SteamExt.TryGetIpCountry(out string country)) return NormalizeCountry(country);

            isFallback = TryGetWindowsRegion(out country);
            return isFallback ? NormalizeCountry(country) : null;
        }

        private bool TryGetWindowsRegion(out string country) {
            country = null;

#if (UNITY_STANDALONE_WIN && !UNITY_EDITOR) || UNITY_EDITOR_WIN
            try {
                var buffer = new char[GeoNameBufferLength];
                int length = GetUserDefaultGeoName(buffer, buffer.Length) - 1;

                if (length == 2 && char.IsLetter(buffer[0]) && char.IsLetter(buffer[1])) {
                    country = new string(buffer, 0, length);
                }
            }
            catch (Exception e) {
                LogWarning($"can not get Windows region: {e.Message}");
            }
#endif

            return country != null;
        }

#if (UNITY_STANDALONE_WIN && !UNITY_EDITOR) || UNITY_EDITOR_WIN
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetUserDefaultGeoName([Out] char[] geoName, int geoNameCount);
#endif

        private static string NormalizeCountry(string country) {
            return country.Trim().ToUpperInvariant();
        }

        private FeedbackBackend SelectBackend(string country) {
            if (string.IsNullOrEmpty(country)) return _config.UnknownCountryBackend;

            var countryBackends = _config.CountryBackends;

            for (int i = 0; i < countryBackends?.Length; i++) {
                if (countryBackends[i].Contains(country)) return countryBackends[i].backend;
            }

            return _config.DefaultBackend;
        }

        private FeedbackBackend FindBackend(string id) {
            if (IsBackend(_config.DefaultBackend, id)) return _config.DefaultBackend;
            if (IsBackend(_config.UnknownCountryBackend, id)) return _config.UnknownCountryBackend;

            var countryBackends = _config.CountryBackends;

            for (int i = 0; i < countryBackends?.Length; i++) {
                if (IsBackend(countryBackends[i].backend, id)) return countryBackends[i].backend;
            }

            return null;
        }

        private static bool IsBackend(FeedbackBackend backend, string id) {
            return backend != null && backend.Id == id;
        }

        private static string GetBackendId(FeedbackBackend backend) {
            return backend == null ? NoBackendName : backend.Id;
        }

        private void ApplyCollecting() {
            if (_sender == null) return;

            bool collecting = HasAnyPermission();
            if (collecting) AddId(UsedBackendsKey, _backend.Id);

            _sender.SetCollecting(collecting);
        }

        private void RequestDataDeletion() {
            if (!_isBackendResolved) {
                _isDeletionRequestedBeforeResolve = true;
                return;
            }

            string currentId = GetBackendId(_backend);
            var ids = GetIds(UsedBackendsKey);

            if (_sender != null && !ids.Contains(currentId)) ids.Add(currentId);

            AddIds(PendingDeletionsKey, ids);
            RequestDataDeletion(ids);
        }

        private void ResumePendingDeletions() {
            var ids = GetIds(PendingDeletionsKey);
            if (ids.Count == 0) return;

            LogInfo($"data deletion is not confirmed in backends [{string.Join(", ", ids)}], it is requested again.");
            RequestDataDeletion(ids);
        }

        private void RequestDataDeletion(List<string> ids) {
            string currentId = GetBackendId(_backend);

            for (int i = 0; i < ids.Count; i++) {
                string id = ids[i];

                if (id == currentId) {
                    if (_sender == null) continue;

                    _sender.RequestDataDeletion();
                    _isSenderDeletionPending = true;
                    continue;
                }

                if (HasDeletionSender(id)) continue;

                var backend = FindBackend(id);
                var sender = backend == null ? null : backend.CreateSender(LogInfo, LogWarning);

                if (sender == null) {
                    RemoveId(UsedBackendsKey, id);
                    RemoveId(PendingDeletionsKey, id);
                    LogWarning($"can not request data deletion in backend [{id}], it is not found in config.");
                    continue;
                }

                sender.RequestDataDeletion();
                _deletionSenders.Add((id, sender));

                LogInfo($"data deletion is requested in previously used backend [{id}].");
            }

            CheckSenderDeletion();
        }

        private void CheckSenderDeletion() {
            if (!_isSenderDeletionPending || _sender == null || _sender.IsDataDeletionPending) return;

            _isSenderDeletionPending = false;

            string id = GetBackendId(_backend);
            RemoveId(PendingDeletionsKey, id);

            LogInfo($"data deletion request is done in backend [{id}].");
        }

        private bool HasDeletionSender(string id) {
            for (int i = 0; i < _deletionSenders.Count; i++) {
                if (_deletionSenders[i].id == id) return true;
            }

            return false;
        }

        private void UpdateDeletionSenders() {
            for (int i = _deletionSenders.Count - 1; i >= 0; i--) {
                var (id, sender) = _deletionSenders[i];

                sender.Update();
                if (sender.HasPendingWork) continue;

                sender.Dispose();
                _deletionSenders.RemoveAt(i);
                RemoveId(UsedBackendsKey, id);
                RemoveId(PendingDeletionsKey, id);

                LogInfo($"data deletion request is done in previously used backend [{id}].");
            }
        }

        private static List<string> GetIds(string key) {
            string value = PlayerPrefs.GetString(key, string.Empty);
            return new List<string>(value.Split(UsedBackendsSeparator, StringSplitOptions.RemoveEmptyEntries));
        }

        private static void AddIds(string key, List<string> added) {
            var ids = GetIds(key);
            int count = ids.Count;

            for (int i = 0; i < added.Count; i++) {
                if (!ids.Contains(added[i])) ids.Add(added[i]);
            }

            if (ids.Count != count) SaveIds(key, ids);
        }

        private static void AddId(string key, string id) {
            var ids = GetIds(key);
            if (ids.Contains(id)) return;

            ids.Add(id);
            SaveIds(key, ids);
        }

        private static void RemoveId(string key, string id) {
            var ids = GetIds(key);
            if (ids.Remove(id)) SaveIds(key, ids);
        }

        private static void SaveIds(string key, List<string> ids) {
            if (ids.Count == 0) PlayerPrefs.DeleteKey(key);
            else PlayerPrefs.SetString(key, string.Join(UsedBackendsSeparator, ids));

            PlayerPrefs.Save();
        }

        private void UpdateRunner() {
            bool shouldRun = HasAnyPermission() || _isSenderDeletionPending || _sender is { HasPendingWork: true } ||
                             _deletionSenders.Count > 0;

            if (shouldRun && _cts == null) {
                AsyncExt.RecreateCts(ref _cts);
                Run(_cts.Token).Forget();
                return;
            }

            if (!shouldRun && _cts != null) AsyncExt.DisposeCts(ref _cts);
        }

        private async UniTaskVoid Run(CancellationToken cancellationToken) {
            while (!cancellationToken.IsCancellationRequested) {
                EnsureBackend();
                _sender?.Update();
                CheckSenderDeletion();
                UpdateDeletionSenders();
                RecordQueues();

                await UniTask
                    .Delay(TimeSpan.FromSeconds(_config.TickPeriodSec), DelayType.Realtime, cancellationToken: cancellationToken)
                    .SuppressCancellationThrow();

                if (cancellationToken.IsCancellationRequested) break;

                UpdateRunner();
            }
        }

        private void RecordQueues() {
            if (_sender is not { IsCollecting: true }) return;

            for (int i = 0; i < Categories.Length; i++) {
                var category = Categories[i];
                var queue = _queues[i];

                while (HasPermission(category) && queue.TryDequeue(out var entry)) {
                    if (entry.kind != FeedbackEntryKind.Event) _sender.Record(entry);
                    else if (entry.feedbackEvent != null) entry.feedbackEvent.Dispatch(_sender, entry);
                    else _sender.RecordEvent(entry);
                }
            }
        }

        private void AppendLog(FeedbackPermission category, string message, string type, string stack, string code, string exception) {
            if (!_isEnabled || _isLoggingInternal || string.IsNullOrEmpty(message)) return;

            var consents = _consents;
            if (!_isCollectionAvailable || consents == null || !consents.IsGranted(category) ||
                !TryGetIndex(category, out int index))
            {
                return;
            }

            message = FeedbackSanitizer.Sanitize(message);
            stack = FeedbackSanitizer.Sanitize(stack);

            if (message.Length > _maxMessageLength) message = message[.._maxMessageLength];
            if (stack is { Length: > 0 } && stack.Length > _maxMessageLength) stack = stack[.._maxMessageLength];

            Enqueue(index, new FeedbackEntry {
                timeUtc = DateTime.UtcNow,
                category = FeedbackConsents.GetCategoryName(category),
                type = type,
                message = message,
                stack = stack,
                code = code,
                exception = exception,
                consentVersion = consents.GetGrantedNoticeVersion(category),
            });
        }

        /// <summary>
        /// Unity calls it from any thread, so nothing but the queue can be touched here.
        /// </summary>
        private void OnLogMessageReceivedThreaded(string condition, string stackTrace, LogType type) {
            if (!_isEnabled || _isLoggingInternal || !IsForwardedType(type) ||
                !HasPermission(FeedbackPermission.Diagnostics))
            {
                return;
            }

            int count;

            lock (_forwardLock) {
                int hash = condition?.GetHashCode() ?? 0;

                if (hash != _lastForwardedHash) {
                    _lastForwardedHash = hash;
                    _sameMessageCount = 0;
                }

                count = ++_sameMessageCount;
            }

            int maxInRow = _config.MaxSameMessagesInRow;

            string sanitized = FeedbackSanitizer.Sanitize(condition);
            string code = FeedbackSanitizer.GetErrorCode(sanitized);
            string exception = type == LogType.Exception ? FeedbackSanitizer.GetExceptionType(sanitized) : string.Empty;

            if (count <= maxInRow) {
                string message = IsAllowedErrorMessage(sanitized)
                    ? sanitized
                    : $"{(string.IsNullOrEmpty(exception) ? type.ToString() : exception)} {code}";

                AppendLog(FeedbackPermission.Diagnostics, message, type.ToString(), stackTrace, code, exception);
                return;
            }

            // An error printed every frame would fill the whole queue: report the flood once and skip the rest.
            if (count == maxInRow + 1) {
                AppendLog(FeedbackPermission.Diagnostics,
                    $"the same message is repeated more than {maxInRow} times in a row, the rest is skipped",
                    type.ToString(), stack: null, code, exception);
            }
        }

        private bool IsAllowedErrorMessage(string message) {
            string[] prefixes = _config.AllowedErrorMessagePrefixes;

            for (int i = 0; i < prefixes?.Length; i++) {
                if (!string.IsNullOrEmpty(prefixes[i]) && message.StartsWith(prefixes[i], StringComparison.Ordinal)) return true;
            }

            return false;
        }

        private bool IsForwardedType(LogType type) {
            return type switch {
                LogType.Error => _config.ForwardErrors,
                LogType.Assert => _config.ForwardAsserts,
                LogType.Exception => _config.ForwardExceptions,
                _ => false,
            };
        }

        /// <summary>
        /// Quit is not guaranteed to happen: a crash or a process kill leaves the session without such an entry,
        /// and a session with no quit entry at all is a session that ended in one of those ways.
        /// </summary>
        private void OnApplicationQuitting() {
            if (HasPermission(FeedbackPermission.Diagnostics)) {
                AppendLog(FeedbackPermission.Diagnostics, $"Application: quit after {Time.realtimeSinceStartup:0} s of session",
                    EntryType, stack: null, code: null, exception: null);
            }

            RecordQueues();
        }

        private void ClearCategory(FeedbackPermission category) {
            if (!TryGetIndex(category, out int index)) return;

            var queue = _queues[index];
            while (queue.TryDequeue(out _)) { }

            Interlocked.Exchange(ref _droppedCounts[index], 0);
        }

        private void DeleteLegacyData(string dataPath) {
            if (PlayerPrefs.HasKey(PlayerIdKey) || PlayerPrefs.HasKey(InstallationSecretKey)) {
                PlayerPrefs.DeleteKey(PlayerIdKey);
                PlayerPrefs.DeleteKey(InstallationSecretKey);
                PlayerPrefs.Save();
            }

            try {
                string outbox = Path.Combine(dataPath, LegacyOutboxFolder);
                string requests = Path.Combine(dataPath, LegacyRequestsFolder);
                string dataHistory = Path.Combine(dataPath, LegacyDataHistoryFile);

                if (Directory.Exists(outbox)) Directory.Delete(outbox, recursive: true);
                if (Directory.Exists(requests)) Directory.Delete(requests, recursive: true);
                if (File.Exists(dataHistory)) File.Delete(dataHistory);
            }
            catch (Exception e) {
                LogWarning($"can not remove legacy feedback data: {e.Message}.");
            }
        }

        private bool TryGetIndex(FeedbackPermission category, out int index) {
            index = (int) category;
            return index >= 0 && index < _queues.Length;
        }

        private void LogInfo(string message) {
            if (EnableLogs) {
                // Own logs must not be appended back by a log listener that calls AppendLog.
                _isLoggingInternal = true;
                Debug.Log($"{_logPrefix}: f {Time.frameCount}, {message}");
                _isLoggingInternal = false;
            }
        }

        private void LogWarning(string message) {
            if (EnableLogs) {
                _isLoggingInternal = true;
                Debug.LogWarning($"{_logPrefix}: f {Time.frameCount}, {message}");
                _isLoggingInternal = false;
            }
        }
    }

}
