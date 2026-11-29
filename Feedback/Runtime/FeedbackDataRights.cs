using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace MisterGames.Feedback {

    public sealed class FeedbackDataRights {

        private const string HistoryFolder = "consent";
        private const string HistoryFileName = "data_history.json";
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        private const int SecretBytes = 32;

        private readonly FeedbackServiceConfig _config;
        private readonly string _historyPath;
        private History _history;

        [Serializable]
        private sealed class History {
            public List<Period> periods = new();
            public List<Report> reports = new();
            public List<RequestRecord> requests = new();
        }

        [Serializable]
        public sealed class Period {
            public string category;
            public string consentId;
            public string startedAt;
            public string endedAt;
        }

        [Serializable]
        public sealed class Report {
            public string category;
            public string batchId;
            public string sentAt;
        }

        [Serializable]
        public sealed class RequestRecord {
            public string requestType;
            public string requestId;
            public string createdAt;
        }

        public FeedbackDataRights(FeedbackServiceConfig config, string dataPath) {
            _config = config;
            _historyPath = Path.Combine(dataPath, HistoryFolder, HistoryFileName);

            Load();
            Prune();
        }

        public string GetOrCreateSecret() {
            if (TryGetSecret(out string secret)) return secret;

            byte[] bytes = new byte[SecretBytes];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);

            secret = ToHex(bytes);

            PlayerPrefs.SetString(_config.InstallationSecretKey, secret);
            PlayerPrefs.Save();

            return secret;
        }

        public bool TryGetSecret(out string secret) {
            secret = string.IsNullOrEmpty(_config.InstallationSecretKey)
                ? null
                : PlayerPrefs.GetString(_config.InstallationSecretKey, defaultValue: null);

            return !string.IsNullOrEmpty(secret);
        }

        public void DeleteSecret() {
            if (string.IsNullOrEmpty(_config.InstallationSecretKey) || !PlayerPrefs.HasKey(_config.InstallationSecretKey)) return;

            PlayerPrefs.DeleteKey(_config.InstallationSecretKey);
            PlayerPrefs.Save();
        }

        public static string GetVerifier(string secret, string consentId) {
            using var sha = SHA256.Create();
            return ToHex(sha.ComputeHash(Encoding.UTF8.GetBytes($"{secret}:{consentId}")));
        }

        public void EnsurePeriod(FeedbackPermission category, string consentId) {
            if (string.IsNullOrEmpty(consentId) || FindPeriod(consentId) != null) return;

            StartPeriod(category, consentId);
        }

        public void StartPeriod(FeedbackPermission category, string consentId) {
            if (string.IsNullOrEmpty(consentId)) return;

            _history.periods.Add(new Period {
                category = FeedbackConsents.GetCategoryName(category),
                consentId = consentId,
                startedAt = Now(),
                endedAt = string.Empty,
            });

            Save();
        }

        public void EndPeriod(string consentId) {
            if (FindPeriod(consentId) is not { } period || !string.IsNullOrEmpty(period.endedAt)) return;

            period.endedAt = Now();
            Save();
        }

        public void AddReport(FeedbackPermission category, string batchId) {
            _history.reports.Add(new Report {
                category = FeedbackConsents.GetCategoryName(category),
                batchId = batchId,
                sentAt = Now(),
            });

            int excess = _history.reports.Count - _config.MaxReportCodes;
            if (excess > 0) _history.reports.RemoveRange(0, excess);

            Save();
        }

        public void AddRequest(string requestType, string requestId) {
            _history.requests.Add(new RequestRecord {
                requestType = requestType,
                requestId = requestId,
                createdAt = Now(),
            });

            int excess = _history.requests.Count - _config.MaxReportCodes;
            if (excess > 0) _history.requests.RemoveRange(0, excess);

            Save();
        }

        public string[] GetKnownConsentIds() {
            Prune();

            string[] ids = new string[_history.periods.Count];

            for (int i = 0; i < ids.Length; i++) {
                ids[i] = _history.periods[i].consentId;
            }

            return ids;
        }

        public void ClearPeriodsAndReports() {
            _history.periods.Clear();
            _history.reports.Clear();

            Save();
        }

        public string GetCodesText() {
            Prune();

            var sb = new StringBuilder();
            sb.AppendLine($"{Application.productName} {Application.version}, data request codes");

            if (_history.periods.Count == 0 && _history.reports.Count == 0 && _history.requests.Count == 0) {
                sb.AppendLine("no data has been collected");
                return sb.ToString();
            }

            for (int i = 0; i < _history.periods.Count; i++) {
                var period = _history.periods[i];
                sb.AppendLine($"period {period.category}: {period.consentId}, since {period.startedAt}" +
                              (string.IsNullOrEmpty(period.endedAt) ? string.Empty : $", until {period.endedAt}"));
            }

            for (int i = 0; i < _history.reports.Count; i++) {
                var report = _history.reports[i];
                sb.AppendLine($"report {report.category}: {report.batchId}, sent {report.sentAt}");
            }

            for (int i = 0; i < _history.requests.Count; i++) {
                var request = _history.requests[i];
                sb.AppendLine($"request {request.requestType}: {request.requestId}, created {request.createdAt}");
            }

            return sb.ToString();
        }

        private Period FindPeriod(string consentId) {
            for (int i = 0; i < _history.periods.Count; i++) {
                if (_history.periods[i].consentId == consentId) return _history.periods[i];
            }

            return null;
        }

        private void Prune() {
            var minTime = DateTime.UtcNow - _config.ServerRetention;
            int count = _history.periods.Count + _history.reports.Count;

            _history.periods.RemoveAll(p => !string.IsNullOrEmpty(p.endedAt) && IsBefore(p.endedAt, minTime));
            _history.reports.RemoveAll(r => IsBefore(r.sentAt, minTime));

            if (count != _history.periods.Count + _history.reports.Count) Save();
        }

        private static bool IsBefore(string time, DateTime minTime) {
            return !DateTime.TryParseExact(time, TimeFormat, CultureInfo.InvariantCulture,
                       DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed) ||
                   parsed < minTime;
        }

        private void Load() {
            try {
                _history = File.Exists(_historyPath)
                    ? JsonUtility.FromJson<History>(File.ReadAllText(_historyPath, Encoding.UTF8)) ?? new History()
                    : new History();
            }
            catch (Exception e) {
                Debug.LogWarning($"{nameof(FeedbackDataRights)}: can not read data history {_historyPath}: {e.Message}.");
                _history = new History();
            }

            _history.periods ??= new List<Period>();
            _history.reports ??= new List<Report>();
            _history.requests ??= new List<RequestRecord>();
        }

        private void Save() {
            try {
                string folder = Path.GetDirectoryName(_historyPath);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) Directory.CreateDirectory(folder);

                File.WriteAllText(_historyPath, JsonUtility.ToJson(_history), Encoding.UTF8);
            }
            catch (Exception e) {
                Debug.LogWarning($"{nameof(FeedbackDataRights)}: can not write data history {_historyPath}: {e.Message}.");
            }
        }

        private static string Now() {
            return DateTime.UtcNow.ToString(TimeFormat, CultureInfo.InvariantCulture);
        }

        private static string ToHex(byte[] bytes) {
            return BitConverter.ToString(bytes).Replace("-", string.Empty).ToLowerInvariant();
        }
    }

}
