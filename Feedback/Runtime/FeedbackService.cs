using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using MisterGames.Common.Async;
using MisterGames.Common.Files;
using MisterGames.Common.Service;
using MisterGames.Common.Strings;
using UnityEngine;
using UnityEngine.Networking;

namespace MisterGames.Feedback {

    /// <summary>
    /// Collects feedback entries and sends them in batches into a Google Apps Script web app,
    /// which writes them into Google Sheets. Google API is never accessed directly,
    /// so no OAuth or service account key is shipped with the build.
    ///
    /// <see cref="AppendLog"/> can be called from any thread and only puts an entry into a queue.
    /// Queue is flushed into batch files inside Application.persistentDataPath/outbox, and a batch file
    /// is deleted only after the web app answered with { "ok": true }, so entries survive
    /// a crash, a process kill or a connection loss and are sent on the next launch.
    ///
    /// Request body is raw json, sent as text/plain to stay a CORS simple request:
    /// Apps Script does not answer CORS preflight, which matters for WebGL builds.
    ///
    /// Batch:
    /// {
    ///   "token": "...",                              // shared secret, must match the one in Apps Script
    ///   "sessionId": "...", "build": "...",
    ///   "batchId": "...",                            // unique, can be used for deduplication
    ///   "createdAt": "2026-08-31T12:00:00.000Z",
    ///   "category": "diagnostics", "consentId": "...", "consentVersion": 1,
    ///   "dropped": 0,                                // entries lost on queue overflow since the previous batch
    ///   "logs": [ { "timeUtc": "...", "type": "Log", "message": "...", "stack": "", "code": "", "exception": "",
    ///               "category": "diagnostics", "consentId": "...", "consentVersion": 1 } ]
    /// }
    ///
    /// Consent request, kept apart from the telemetry and sent before it:
    /// {
    ///   "token": "...", "requestType": "consentGranted" | "consentRevoked", "requestId": "...",
    ///   "category": "gamedata", "consentId": "...", "deleteData": true,
    ///   "timeUtc": "...", "build": "...", "receipt": { ... }
    /// }
    ///
    /// Expected answer: { "ok": true } or { "ok": false, "error": "..." }.
    /// A batch answered with the "consent_revoked" error belongs to a revoked period and is removed.
    /// </summary>
    public sealed class FeedbackService : IFeedbackService, IDisposable {

        private const string OutboxFolder = "outbox";
        private const string ConsentFolder = "consent";
        private const string RequestsFolder = "requests";

#if UNITY_EDITOR
        /// <summary>
        /// Editor writes its outbox next to the one of the player, so a build and the editor running
        /// on the same machine never pick up the batches of each other.
        /// </summary>
        private const string PersistentDataPathSuffix = "_editor";
#else
        private const string PersistentDataPathSuffix = "";
#endif
        private const string BatchFileExtension = ".json";
        private const string BatchFileTimeFormat = "yyyyMMdd_HHmmss_fff";
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        private const string ContentType = "text/plain;charset=utf-8";
        private const string LocationHeader = "Location";
        private const string EntryType = "Log";
        private const string RequestTypeGranted = "consentGranted";
        private const string RequestTypeRevoked = "consentRevoked";
        private const string RequestTypeDataAccess = "dataAccessRequested";
        private const string RequestTypeDataDeletion = "dataDeletionRequested";
        private const string ConsentRevokedError = "consent_revoked";
        private const string PlayerIdKey = "MisterGames.Feedback.PlayerId";
        private const int MaxAnswerLogLength = 300;
        private const int FileBufferSize = 4096;

        private static readonly FeedbackPermission[] Categories = { FeedbackPermission.Diagnostics, FeedbackPermission.Gamedata };

        private readonly ConcurrentQueue<Entry>[] _queues = { new(), new() };
        private readonly CancellationTokenSource[] _categoryCts = new CancellationTokenSource[2];
        private readonly int[] _droppedCounts = new int[2];
        private readonly bool[] _isOutboxReady = new bool[2];
        private readonly object _fileLock = new();
        private readonly object _forwardLock = new();
        private readonly string _logPrefix = nameof(FeedbackService).FormatColorOnlyForEditor(Color.white);

        private FeedbackServiceConfig _config;
        private FeedbackConsents _consents;
        private FeedbackDataRights _dataRights;
        private CancellationTokenSource _cts;
        private string _outboxPath;
        private string _requestsPath;
        private string _sessionId;
        private string _build;
        private DateTime _lastFlushTimeUtc;
        private DateTime _nextSendTimeUtc;
        private float _retryPeriodSec;
        private bool _isEnabled;
        private volatile bool _isLoggingInternal;

        // Copies of the settings used by AppendLog, which can be called from any thread.
        private int _maxEntriesInQueue;
        private int _maxMessageLength;

        private int _lastForwardedHash;
        private int _sameMessageCount;

        private bool EnableLogs => _config == null || _config.EnableLogs;

        public FeedbackConsents Consents => _consents;
        public string PrivacyPolicyUrl => _config == null ? string.Empty : _config.PrivacyPolicyUrl;
        public string ContactEmail => _config == null ? string.Empty : _config.ContactEmail;

        private enum SendResult {
            Sent,
            Failed,
            Rejected,
        }

        [Serializable]
        private sealed class Batch {
            public string token;
            public string sessionId;
            public string build;
            public string batchId;
            public string createdAt;
            public string category;
            public string consentId;
            public int consentVersion;
            public int dropped;
            public Entry[] logs;
        }

        [Serializable]
        private sealed class Entry {
            public string timeUtc;
            public string type;
            public string message;
            public string stack;
            public string code;
            public string exception;
            public string category;
            public string consentId;
            public int consentVersion;
        }

        [Serializable]
        private sealed class ConsentRequest {
            public string token;
            public string requestType;
            public string requestId;
            public string category;
            public string consentId;
            public string[] consentIds;
            public bool deleteData;
            public string secret;
            public string verifier;
            public string timeUtc;
            public string build;
            public FeedbackConsents.Receipt receipt;
        }

        [Serializable]
        private sealed class Response {
            public bool ok;
            public string error;
        }

        /// <summary>
        /// Appends an entry into the send queue of the registered feedback service, if there is one.
        /// Can be called from any thread.
        /// </summary>
        public static void Log(FeedbackPermission category, string message) {
            Services.Get<IFeedbackService>()?.AppendLog(category, message);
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
            _dataRights = new FeedbackDataRights(config, dataPath);

            DeleteLegacyPlayerId();

            if (!IsEnabledForPlayer(config)) return;

            if (string.IsNullOrWhiteSpace(config.WebAppUrl) || string.IsNullOrWhiteSpace(config.Token)) {
                LogWarning($"web app url or token is not set in config [{config.name}], feedback is not sent.");
                return;
            }

            _isEnabled = true;
            _maxEntriesInQueue = config.MaxEntriesInQueue;
            _maxMessageLength = config.MaxMessageLength;

            _outboxPath = Path.Combine(dataPath, OutboxFolder);
            _requestsPath = Path.Combine(dataPath, ConsentFolder, RequestsFolder);
            _sessionId = Guid.NewGuid().ToString("N");
            _build = $"{Application.productName} {Application.version}";

            _lastFlushTimeUtc = DateTime.UtcNow;
            _nextSendTimeUtc = DateTime.UtcNow;
            _retryPeriodSec = config.RetryPeriodMinSec;

            for (int i = 0; i < _categoryCts.Length; i++) {
                AsyncExt.RecreateCts(ref _categoryCts[i]);
            }

            DeleteLegacyOutboxFiles();

            for (int i = 0; i < Categories.Length; i++) {
                var category = Categories[i];

                if (HasPermission(category)) _dataRights.EnsurePeriod(category, _consents.GetGrantedConsentId(category));
                else ClearCategory(category);
            }

            EnforceOutboxLimits();

            _consents.OnChanged += OnConsentChanged;

            if (config.ForwardUnityLogs) Application.logMessageReceivedThreaded += OnLogMessageReceivedThreaded;

            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;

            UpdateSender();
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

            for (int i = 0; i < _categoryCts.Length; i++) {
                AsyncExt.DisposeCts(ref _categoryCts[i]);
            }

            if (!_isEnabled) return;

            _isEnabled = false;

            // Entries left in the queue must reach the outbox to be sent on the next launch.
            WriteQueuesIntoOutboxSync();
        }

        public void AppendLog(FeedbackPermission category, string message) {
            AppendLog(category, message, EntryType, stack: null, code: null, exception: null);
        }

        public bool HasPermission(FeedbackPermission permission) {
            return _consents != null && _consents.IsGranted(permission);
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

        private bool HasAnyPermission() {
            for (int i = 0; i < Categories.Length; i++) {
                if (HasPermission(Categories[i])) return true;
            }

            return false;
        }

        private void OnConsentChanged(FeedbackPermission category, FeedbackConsents.Change change) {
            if (!_isEnabled) return;

            bool isGranted = HasPermission(category);
            bool isNewPeriod = isGranted && change.previous is not { state: FeedbackPermissionState.Granted };

            if (change.IsRevoked) CancelCategory(category);
            if (!isGranted || isNewPeriod) ClearCategory(category);

            if (isGranted) {
                string consentId = change.current.consentId;
                if (isNewPeriod) _dataRights.StartPeriod(category, consentId);

                var request = CreateConsentRequest(RequestTypeGranted, category);
                request.consentId = consentId;
                request.verifier = FeedbackDataRights.GetVerifier(_dataRights.GetOrCreateSecret(), consentId);
                request.receipt = change.receipt;

                WriteConsentRequest(request);
            }
            else if (change.IsRevoked) {
                string consentId = change.previous.consentId;
                _dataRights.EndPeriod(consentId);

                var request = CreateConsentRequest(RequestTypeRevoked, category);
                request.consentId = consentId;
                request.deleteData = _consents.IsDataDeletedOnRevoke(category);
                request.secret = _dataRights.TryGetSecret(out string secret) ? secret : string.Empty;
                request.receipt = change.receipt;

                WriteConsentRequest(request);
            }

            UpdateSender();
        }

        private void UpdateSender() {
            bool shouldRun = HasAnyPermission() || HasConsentRequests();

            if (shouldRun && _cts == null) {
                _nextSendTimeUtc = DateTime.UtcNow;
                _retryPeriodSec = _config.RetryPeriodMinSec;

                AsyncExt.RecreateCts(ref _cts);
                Run(_cts.Token).Forget();

                LogInfo("sender is started.");
                return;
            }

            if (!shouldRun && _cts != null) {
                AsyncExt.DisposeCts(ref _cts);
                LogInfo("sender is stopped, no permission is granted and no consent request is pending.");
            }
        }

        private void AppendLog(FeedbackPermission category, string message, string type, string stack, string code, string exception) {
            if (!_isEnabled || _isLoggingInternal || string.IsNullOrEmpty(message)) return;

            var consents = _consents;
            if (consents == null || !consents.IsGranted(category) || !TryGetIndex(category, out int index)) return;

            message = FeedbackSanitizer.Sanitize(message);
            stack = FeedbackSanitizer.Sanitize(stack);

            if (message.Length > _maxMessageLength) message = message[.._maxMessageLength];
            if (stack is { Length: > 0 } && stack.Length > _maxMessageLength) stack = stack[.._maxMessageLength];

            var queue = _queues[index];

            queue.Enqueue(new Entry {
                timeUtc = DateTime.UtcNow.ToString(TimeFormat, CultureInfo.InvariantCulture),
                type = type,
                message = message,
                stack = stack ?? string.Empty,
                code = code ?? string.Empty,
                exception = exception ?? string.Empty,
                category = FeedbackConsents.GetCategoryName(category),
                consentId = consents.GetGrantedConsentId(category),
                consentVersion = consents.GetGrantedNoticeVersion(category),
            });

            // Sending can be slower than logging: drop the oldest entries to keep memory bounded.
            while (queue.Count > _maxEntriesInQueue && queue.TryDequeue(out _)) {
                Interlocked.Increment(ref _droppedCounts[index]);
            }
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
            if (!HasPermission(FeedbackPermission.Diagnostics)) return;

            AppendLog(FeedbackPermission.Diagnostics, $"Application: quit after {Time.realtimeSinceStartup:0} s of session",
                EntryType, stack: null, code: null, exception: null);
        }

        private static void DeleteLegacyPlayerId() {
            if (!PlayerPrefs.HasKey(PlayerIdKey)) return;

            PlayerPrefs.DeleteKey(PlayerIdKey);
            PlayerPrefs.Save();
        }

        private async UniTaskVoid Run(CancellationToken cancellationToken) {
            // Batches left from the previous session: crash, process kill or failed requests.
            await SendPending(cancellationToken);

            while (!cancellationToken.IsCancellationRequested) {
                await UniTask
                    .Delay(TimeSpan.FromSeconds(_config.TickPeriodSec), DelayType.Realtime, cancellationToken: cancellationToken)
                    .SuppressCancellationThrow();

                if (cancellationToken.IsCancellationRequested) break;

                var now = DateTime.UtcNow;
                int count = GetQueuedCount();

                if (count >= _config.MaxEntriesInBatch ||
                    count > 0 && (now - _lastFlushTimeUtc).TotalSeconds >= _config.FlushPeriodSec)
                {
                    await WriteQueuesIntoOutbox(cancellationToken);
                }

                if (DateTime.UtcNow >= _nextSendTimeUtc) await SendPending(cancellationToken);

                if (cancellationToken.IsCancellationRequested) break;

                UpdateSender();
            }
        }

        private async UniTask SendPending(CancellationToken cancellationToken) {
            if (!await SendConsentRequests(cancellationToken)) return;

            await SendOutbox(cancellationToken);
        }

        private int GetQueuedCount() {
            int count = 0;

            for (int i = 0; i < _queues.Length; i++) {
                count += _queues[i].Count;
            }

            return count;
        }

        private async UniTask WriteQueuesIntoOutbox(CancellationToken cancellationToken) {
            _lastFlushTimeUtc = DateTime.UtcNow;

            for (int i = 0; i < Categories.Length && !cancellationToken.IsCancellationRequested; i++) {
                await WriteQueueIntoOutbox(Categories[i], cancellationToken);
            }

            EnforceOutboxLimits();
        }

        private async UniTask WriteQueueIntoOutbox(FeedbackPermission category, CancellationToken cancellationToken) {
            if (!TryGetIndex(category, out int index)) return;

            var queue = _queues[index];
            if (queue.IsEmpty || !HasPermission(category) || !TryEnsureOutboxFolder(category)) return;

            int maxEntriesInBatch = _config.MaxEntriesInBatch;
            var entries = new List<Entry>(maxEntriesInBatch);

            while (!cancellationToken.IsCancellationRequested && !queue.IsEmpty && HasPermission(category)) {
                string consentId = _consents.GetGrantedConsentId(category);

                if (!TryDequeueBatchEntries(queue, consentId, maxEntriesInBatch, entries)) break;

                var batch = CreateBatch(category, consentId, entries.ToArray());
                string path = GetBatchFilePath(category, batch);

                var result = await JsonExtensions.WriteJsonIntoFile(batch, path, FileBufferSize, _fileLock);

                if (result.status != JsonExtensions.Status.Success) {
                    Interlocked.Add(ref _droppedCounts[index], batch.logs.Length);
                    LogWarning($"can not write batch into file {path}: {result.message}.");
                    continue;
                }

                if (!_consents.IsCurrentConsent(category, batch.consentId)) JsonExtensions.DeleteFile(path, _fileLock);
            }
        }

        private void WriteQueuesIntoOutboxSync() {
            if (GetQueuedCount() == 0) return;

            for (int i = 0; i < Categories.Length; i++) {
                WriteQueueIntoOutboxSync(Categories[i]);
            }
        }

        private void WriteQueueIntoOutboxSync(FeedbackPermission category) {
            if (!TryGetIndex(category, out int index)) return;

            var queue = _queues[index];
            if (queue.IsEmpty || !HasPermission(category) || !TryEnsureOutboxFolder(category)) return;

            int maxEntriesInBatch = _config.MaxEntriesInBatch;
            var entries = new List<Entry>(maxEntriesInBatch);
            string consentId = _consents.GetGrantedConsentId(category);

            while (TryDequeueBatchEntries(queue, consentId, maxEntriesInBatch, entries)) {
                var batch = CreateBatch(category, consentId, entries.ToArray());
                string path = GetBatchFilePath(category, batch);
                string json = JsonExtensions.SerializeJson(batch);

                try {
                    lock (_fileLock) {
                        File.WriteAllText(path, json, Encoding.UTF8);
                    }
                }
                catch (Exception e) {
                    LogWarning($"can not write batch into file {path} on dispose: {e.Message}.");
                }
            }
        }

        private static bool TryDequeueBatchEntries(ConcurrentQueue<Entry> queue, string consentId, int max, List<Entry> entries) {
            entries.Clear();

            while (entries.Count < max && queue.TryDequeue(out var entry)) {
                if (entry.consentId == consentId) entries.Add(entry);
            }

            return entries.Count > 0;
        }

        private async UniTask SendOutbox(CancellationToken cancellationToken) {
            EnforceOutboxLimits();

            for (int i = 0; i < Categories.Length && !cancellationToken.IsCancellationRequested; i++) {
                if (!await SendOutbox(Categories[i], cancellationToken)) return;
            }
        }

        private async UniTask<bool> SendOutbox(FeedbackPermission category, CancellationToken cancellationToken) {
            if (!HasPermission(category) || !TryGetIndex(category, out int index) || _categoryCts[index] == null) return true;

            var categoryToken = _categoryCts[index].Token;
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, categoryToken);

            string categoryName = FeedbackConsents.GetCategoryName(category);
            string[] files = GetOutboxFiles(category);

            for (int i = 0; i < files.Length && !linkedCts.IsCancellationRequested; i++) {
                string path = files[i];
                var readResult = await JsonExtensions.ReadJsonFromFile<Batch>(path, FileBufferSize, _fileLock);

                if (categoryToken.IsCancellationRequested) return true;

                if (readResult.status != JsonExtensions.Status.Success || readResult.value?.logs == null ||
                    readResult.value.category != categoryName)
                {
                    LogWarning($"removing invalid batch file {path}: {readResult.message}.");
                    JsonExtensions.DeleteFile(path, _fileLock);
                    continue;
                }

                var batch = readResult.value;

                if (!_consents.IsCurrentConsent(category, batch.consentId) || IsExpired(GetOldestEventTime(batch))) {
                    JsonExtensions.DeleteFile(path, _fileLock);
                    continue;
                }

                // Token is applied on send and is never stored on disk.
                batch.token = _config.Token;

                var result = await SendJson(JsonExtensions.SerializeJson(batch),
                    $"batch {batch.batchId} [{batch.category}] with {batch.logs.Length} entries", linkedCts.Token);

                if (categoryToken.IsCancellationRequested) return true;

                if (result == SendResult.Failed) {
                    // Keep the file and retry later, batches are sent in order of creation.
                    ScheduleRetry();
                    return false;
                }

                ResetRetry();
                JsonExtensions.DeleteFile(path, _fileLock);

                if (result == SendResult.Sent) _dataRights.AddReport(category, batch.batchId);
            }

            return true;
        }

        public string GetDataRequestCodes() {
            return _dataRights?.GetCodesText() ?? string.Empty;
        }

        public string RequestDataCopy() {
            if (!TryGetDataRequestArgs(RequestTypeDataAccess, out string[] consentIds, out string secret)) return null;

            var request = CreateConsentRequest(RequestTypeDataAccess, category: null);
            request.consentIds = consentIds;
            request.secret = secret;

            if (!WriteConsentRequest(request)) return null;

            _dataRights.AddRequest(request.requestType, request.requestId);
            UpdateSender();

            LogInfo($"data copy is requested, request {request.requestId}.");
            return request.requestId;
        }

        public string DeleteDataAndDisableCollection() {
            if (_consents == null) {
                LogWarning("can not delete data and disable collection, config is not set.");
                return null;
            }

            string[] consentIds = _dataRights.GetKnownConsentIds();

            for (int i = 0; i < Categories.Length; i++) {
                if (GetPermissionState(Categories[i]) != FeedbackPermissionState.Denied) {
                    SetPermissionState(Categories[i], FeedbackPermissionState.Denied);
                }
            }

            if (!TryGetDataRequestArgs(RequestTypeDataDeletion, consentIds, out string secret)) return null;

            var request = CreateConsentRequest(RequestTypeDataDeletion, category: null);
            request.consentIds = consentIds;
            request.secret = secret;
            request.deleteData = true;

            if (!WriteConsentRequest(request)) return null;

            _dataRights.AddRequest(request.requestType, request.requestId);
            _dataRights.ClearPeriodsAndReports();
            _dataRights.DeleteSecret();

            UpdateSender();

            LogInfo($"data deletion is requested, request {request.requestId}, collection is disabled.");
            return request.requestId;
        }

        private bool TryGetDataRequestArgs(string requestType, out string[] consentIds, out string secret) {
            consentIds = _dataRights?.GetKnownConsentIds();
            return TryGetDataRequestArgs(requestType, consentIds, out secret);
        }

        private bool TryGetDataRequestArgs(string requestType, string[] consentIds, out string secret) {
            secret = null;

            if (!_isEnabled) {
                LogWarning($"can not write {requestType}, feedback is not enabled.");
                return false;
            }

            if (consentIds is not { Length: > 0 }) {
                LogInfo($"{requestType} is not needed, no data has been collected in the last " +
                        $"{_config.ServerRetention.TotalDays:0} days.");
                return false;
            }

            if (!_dataRights.TryGetSecret(out secret)) {
                LogWarning($"can not write {requestType}, installation secret is not found.");
                return false;
            }

            return true;
        }

        private ConsentRequest CreateConsentRequest(string requestType, FeedbackPermission? category) {
            return new ConsentRequest {
                requestType = requestType,
                requestId = Guid.NewGuid().ToString("N"),
                category = category.HasValue ? FeedbackConsents.GetCategoryName(category.Value) : string.Empty,
                consentId = string.Empty,
                consentIds = Array.Empty<string>(),
                secret = string.Empty,
                verifier = string.Empty,
                timeUtc = DateTime.UtcNow.ToString(TimeFormat, CultureInfo.InvariantCulture),
                build = _build,
            };
        }

        private bool WriteConsentRequest(ConsentRequest request) {
            string requestType = request.requestType;
            string time = DateTime.UtcNow.ToString(BatchFileTimeFormat, CultureInfo.InvariantCulture);
            string path = Path.Combine(_requestsPath, $"{time}_{request.requestId}{BatchFileExtension}");

            try {
                lock (_fileLock) {
                    if (!Directory.Exists(_requestsPath)) Directory.CreateDirectory(_requestsPath);
                    File.WriteAllText(path, JsonExtensions.SerializeJson(request), Encoding.UTF8);
                }

                _nextSendTimeUtc = DateTime.UtcNow;
                return true;
            }
            catch (Exception e) {
                LogWarning($"can not write consent request {requestType} [{request.category}] into file {path}: {e.Message}.");
                return false;
            }
        }

        private bool HasConsentRequests() {
            try {
                return Directory.Exists(_requestsPath) &&
                       Directory.GetFiles(_requestsPath, $"*{BatchFileExtension}").Length > 0;
            }
            catch (Exception) {
                return false;
            }
        }

        private async UniTask<bool> SendConsentRequests(CancellationToken cancellationToken) {
            string[] files;

            try {
                if (!Directory.Exists(_requestsPath)) return true;

                files = Directory.GetFiles(_requestsPath, $"*{BatchFileExtension}");
                Array.Sort(files, StringComparer.Ordinal);
            }
            catch (Exception e) {
                LogWarning($"can not read consent requests folder {_requestsPath}: {e.Message}.");
                return true;
            }

            for (int i = 0; i < files.Length && !cancellationToken.IsCancellationRequested; i++) {
                string path = files[i];
                var readResult = await JsonExtensions.ReadJsonFromFile<ConsentRequest>(path, FileBufferSize, _fileLock);

                if (readResult.status != JsonExtensions.Status.Success || string.IsNullOrEmpty(readResult.value?.requestType)) {
                    LogWarning($"removing invalid consent request file {path}: {readResult.message}.");
                    JsonExtensions.DeleteFile(path, _fileLock);
                    continue;
                }

                var request = readResult.value;
                request.token = _config.Token;

                var result = await SendJson(JsonExtensions.SerializeJson(request),
                    $"consent request {request.requestType} [{request.category}] {request.requestId}", cancellationToken);

                if (result == SendResult.Failed) {
                    ScheduleRetry();
                    return false;
                }

                ResetRetry();
                JsonExtensions.DeleteFile(path, _fileLock);
            }

            return true;
        }

        private void ScheduleRetry() {
            _retryPeriodSec = Mathf.Min(_retryPeriodSec * 2f, _config.RetryPeriodMaxSec);
            _nextSendTimeUtc = DateTime.UtcNow.AddSeconds(_retryPeriodSec);
        }

        private void ResetRetry() {
            _retryPeriodSec = _config.RetryPeriodMinSec;
            _nextSendTimeUtc = DateTime.UtcNow;
        }

        private async UniTask<SendResult> SendJson(string json, string description, CancellationToken cancellationToken) {
            byte[] body = Encoding.UTF8.GetBytes(json);
            float startTime = Time.realtimeSinceStartup;

            using var request = new UnityWebRequest(_config.WebAppUrl, UnityWebRequest.kHttpVerbPOST);

            request.uploadHandler = new UploadHandlerRaw(body) { contentType = ContentType };
            request.downloadHandler = new DownloadHandlerBuffer();
            request.timeout = _config.RequestTimeoutSec;

            // Apps Script answers a post with a redirect to script.googleusercontent.com, where the answer
            // body is served. Unity follows redirects with the original method, and that address answers
            // to a get only, so the redirect is followed manually below instead.
            request.redirectLimit = 0;

            if (!await SendRequest(request, description, body.Length, startTime, cancellationToken)) return SendResult.Failed;

            var answeredRequest = request;
            string answer = request.downloadHandler?.text;

            if (IsRedirect(request.responseCode)) {
                string location = request.GetResponseHeader(LocationHeader);

                if (string.IsNullOrEmpty(location)) {
                    LogWarning($"{description} is not sent, redirect without location header. " +
                               $"{GetRequestInfo(request, body.Length, startTime)}");
                    return SendResult.Failed;
                }

                using var redirect = UnityWebRequest.Get(location);
                redirect.timeout = _config.RequestTimeoutSec;

                if (!await SendRequest(redirect, description, bodySize: 0, startTime, cancellationToken)) return SendResult.Failed;

                answer = redirect.downloadHandler?.text;

                var redirectResult = GetSendResult(answer);
                LogSendResult(redirectResult, description, redirect, 0, startTime);

                return redirectResult;
            }

            var result = GetSendResult(answer);
            LogSendResult(result, description, answeredRequest, body.Length, startTime);

            return result;
        }

        private void LogSendResult(SendResult result, string description, UnityWebRequest request, int bodySize, float startTime) {
            switch (result) {
                case SendResult.Sent:
                    LogInfo($"{description} is sent in {Time.realtimeSinceStartup - startTime:0.00} s.");
                    break;

                case SendResult.Rejected:
                    LogInfo($"{description} is rejected, its consent is revoked, it is removed.");
                    break;

                default:
                    LogWarning($"{description} is not accepted. {GetRequestInfo(request, bodySize, startTime)}");
                    break;
            }
        }

        private async UniTask<bool> SendRequest(
            UnityWebRequest request,
            string description,
            int bodySize,
            float startTime,
            CancellationToken cancellationToken)
        {
            try {
                await request.SendWebRequest().WithCancellation(cancellationToken);
            }
            catch (OperationCanceledException) {
                return false;
            }
            catch (Exception e) {
                // A not followed redirect can be reported as an error, depending on the platform.
                if (IsRedirect(request.responseCode)) return true;

                LogWarning($"{description} is not sent: {e.Message}. {GetRequestInfo(request, bodySize, startTime)}");
                return false;
            }

            if (request.result == UnityWebRequest.Result.Success || IsRedirect(request.responseCode)) return true;

            LogWarning($"{description} is not sent. {GetRequestInfo(request, bodySize, startTime)}");
            return false;
        }

        private static bool IsRedirect(long responseCode) {
            return responseCode is >= 300 and < 400;
        }

        private static string GetRequestInfo(UnityWebRequest request, int bodySize, float startTime) {
            string answer = request.downloadHandler?.text;
            if (answer is { Length: > MaxAnswerLogLength }) answer = answer[..MaxAnswerLogLength];

            return $"[result {request.result}, http code {request.responseCode}, error {request.error}, " +
                   $"url {request.uri?.Host}{request.uri?.AbsolutePath}, " +
                   $"sent {bodySize} bytes in {Time.realtimeSinceStartup - startTime:0.00} s, " +
                   $"answer: {answer}]";
        }

        private static SendResult GetSendResult(string text) {
            if (string.IsNullOrEmpty(text)) return SendResult.Failed;

            try {
                // Apps Script answers with html on internal errors, such answer is not a success.
                var response = JsonUtility.FromJson<Response>(text);

                return response == null ? SendResult.Failed
                    : response.ok ? SendResult.Sent
                    : response.error == ConsentRevokedError ? SendResult.Rejected
                    : SendResult.Failed;
            }
            catch (Exception) {
                return SendResult.Failed;
            }
        }

        private Batch CreateBatch(FeedbackPermission category, string consentId, Entry[] entries) {
            TryGetIndex(category, out int index);

            return new Batch {
                sessionId = _sessionId,
                build = _build,
                batchId = Guid.NewGuid().ToString("N"),
                createdAt = DateTime.UtcNow.ToString(TimeFormat, CultureInfo.InvariantCulture),
                category = FeedbackConsents.GetCategoryName(category),
                consentId = consentId,
                consentVersion = _consents.GetGrantedNoticeVersion(category),
                dropped = Interlocked.Exchange(ref _droppedCounts[index], 0),
                logs = entries,
            };
        }

        private void CancelCategory(FeedbackPermission category) {
            if (!TryGetIndex(category, out int index)) return;

            AsyncExt.RecreateCts(ref _categoryCts[index]);
        }

        private void ClearCategory(FeedbackPermission category) {
            if (!TryGetIndex(category, out int index)) return;

            var queue = _queues[index];
            while (queue.TryDequeue(out _)) { }

            Interlocked.Exchange(ref _droppedCounts[index], 0);

            string folder = GetOutboxFolder(category);

            try {
                lock (_fileLock) {
                    if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                }

                _isOutboxReady[index] = false;
            }
            catch (Exception e) {
                LogWarning($"can not remove outbox folder {folder}: {e.Message}.");
            }
        }

        private void DeleteLegacyOutboxFiles() {
            try {
                if (!Directory.Exists(_outboxPath)) return;

                string[] files = Directory.GetFiles(_outboxPath, $"*{BatchFileExtension}", SearchOption.TopDirectoryOnly);

                for (int i = 0; i < files.Length; i++) {
                    JsonExtensions.DeleteFile(files[i], _fileLock);
                }

                if (files.Length > 0) LogInfo($"{files.Length} batches without a category are removed from the outbox.");
            }
            catch (Exception e) {
                LogWarning($"can not read outbox folder {_outboxPath}: {e.Message}.");
            }
        }

        private string GetOutboxFolder(FeedbackPermission category) {
            return Path.Combine(_outboxPath, FeedbackConsents.GetCategoryName(category));
        }

        private string GetBatchFilePath(FeedbackPermission category, Batch batch) {
            string time = GetOldestEventTime(batch).ToString(BatchFileTimeFormat, CultureInfo.InvariantCulture);
            return Path.Combine(GetOutboxFolder(category), $"{time}_{batch.batchId}{BatchFileExtension}");
        }

        private string[] GetOutboxFiles(FeedbackPermission category) {
            string folder = GetOutboxFolder(category);

            try {
                if (!Directory.Exists(folder)) return Array.Empty<string>();

                string[] files = Directory.GetFiles(folder, $"*{BatchFileExtension}");

                // File names start with the utc time of the oldest event, so ordinal sort keeps batches in order.
                Array.Sort(files, StringComparer.Ordinal);

                return files;
            }
            catch (Exception e) {
                LogWarning($"can not read outbox folder {folder}: {e.Message}.");
                return Array.Empty<string>();
            }
        }

        private void EnforceOutboxLimits() {
            var files = new List<(string path, DateTime time, long size)>();
            int expired = 0;

            for (int i = 0; i < Categories.Length; i++) {
                string[] paths = GetOutboxFiles(Categories[i]);

                for (int j = 0; j < paths.Length; j++) {
                    string path = paths[j];

                    if (!TryGetBatchFileTime(path, out var time) || IsExpired(time)) {
                        JsonExtensions.DeleteFile(path, _fileLock);
                        expired++;
                        continue;
                    }

                    files.Add((path, time, GetFileSize(path)));
                }
            }

            files.Sort((a, b) => a.time.CompareTo(b.time));

            long totalSize = 0L;
            for (int i = 0; i < files.Count; i++) {
                totalSize += files[i].size;
            }

            int maxFiles = _config.MaxOutboxFiles;
            long maxSize = _config.MaxOutboxSizeBytes;
            int removed = 0;

            for (int i = 0; i < files.Count && (files.Count - removed > maxFiles || totalSize > maxSize); i++) {
                JsonExtensions.DeleteFile(files[i].path, _fileLock);
                totalSize -= files[i].size;
                removed++;
            }

            if (expired > 0) LogInfo($"{expired} expired batches are removed from the outbox.");

            if (removed > 0) {
                LogWarning($"outbox exceeds {maxFiles} batches or {maxSize / 1048576f:0.#} MiB, " +
                           $"{removed} oldest batches are removed.");
            }
        }

        private bool IsExpired(DateTime eventTimeUtc) {
            return DateTime.UtcNow - eventTimeUtc > _config.MaxOutboxAge;
        }

        private static DateTime GetOldestEventTime(Batch batch) {
            var oldest = DateTime.MaxValue;

            for (int i = 0; i < batch.logs?.Length; i++) {
                if (TryParseTime(batch.logs[i]?.timeUtc, out var time) && time < oldest) oldest = time;
            }

            return oldest == DateTime.MaxValue
                ? TryParseTime(batch.createdAt, out var createdAt) ? createdAt : DateTime.MinValue
                : oldest;
        }

        private static bool TryParseTime(string value, out DateTime time) {
            return DateTime.TryParseExact(value, TimeFormat, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out time);
        }

        private static bool TryGetBatchFileTime(string path, out DateTime time) {
            string name = Path.GetFileName(path);

            if (name == null || name.Length < BatchFileTimeFormat.Length) {
                time = default;
                return false;
            }

            return DateTime.TryParseExact(name[..BatchFileTimeFormat.Length], BatchFileTimeFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out time);
        }

        private static long GetFileSize(string path) {
            try {
                return new FileInfo(path).Length;
            }
            catch (Exception) {
                return 0L;
            }
        }

        private bool TryEnsureOutboxFolder(FeedbackPermission category) {
            if (!TryGetIndex(category, out int index)) return false;
            if (_isOutboxReady[index]) return true;

            string folder = GetOutboxFolder(category);

            try {
                lock (_fileLock) {
                    if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                }

                _isOutboxReady[index] = true;
            }
            catch (Exception e) {
                LogWarning($"can not create outbox folder {folder}: {e.Message}.");
            }

            return _isOutboxReady[index];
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
