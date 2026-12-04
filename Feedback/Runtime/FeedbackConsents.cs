using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace MisterGames.Feedback {

    public sealed class FeedbackConsents {

        public const string TimeKeySuffix = ".Time";
        public const string NoticeVersionKeySuffix = ".NoticeVersion";
        public const string ConsentIdKeySuffix = ".ConsentId";

        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        private const string ReceiptsFolder = "consent";
        private const string ReceiptsFileName = "receipts.jsonl";

        public event Action<FeedbackPermission, Change> OnChanged = delegate { };

        private readonly FeedbackServiceConfig _config;
        private readonly string _receiptsPath;
        private volatile Record _diagnostics;
        private volatile Record _gamedata;

        public sealed class Record {

            public readonly FeedbackPermissionState state;
            public readonly string timeUtc;
            public readonly int noticeVersion;
            public readonly string consentId;
            public readonly bool isOutdated;

            public Record(FeedbackPermissionState state, string timeUtc, int noticeVersion, string consentId, bool isOutdated = false) {
                this.state = state;
                this.timeUtc = timeUtc;
                this.noticeVersion = noticeVersion;
                this.consentId = consentId;
                this.isOutdated = isOutdated;
            }
        }

        public readonly struct Change {

            public readonly Record previous;
            public readonly Record current;
            public readonly Receipt receipt;

            public bool IsRevoked => previous is { state: FeedbackPermissionState.Granted } &&
                                     current is not { state: FeedbackPermissionState.Granted };

            public Change(Record previous, Record current, Receipt receipt) {
                this.previous = previous;
                this.current = current;
                this.receipt = receipt;
            }
        }

        [Serializable]
        public sealed class Receipt {
            public string receiptId;
            public string category;
            public string state;
            public string consentId;
            public int noticeVersion;
            public string noticeHash;
            public string implementationVersion;
            public string build;
            public string timeUtc;
        }

        public FeedbackConsents(FeedbackServiceConfig config, string dataPath) {
            _config = config;
            _receiptsPath = Path.Combine(dataPath, ReceiptsFolder, ReceiptsFileName);

            _diagnostics = Load(FeedbackPermission.Diagnostics);
            _gamedata = Load(FeedbackPermission.Gamedata);
        }

        public bool IsGranted(FeedbackPermission permission) {
            return GetState(permission) == FeedbackPermissionState.Granted;
        }

        public bool IsCurrentConsent(FeedbackPermission permission, string consentId) {
            return GetRecord(permission) is { state: FeedbackPermissionState.Granted } record &&
                   !string.IsNullOrEmpty(consentId) &&
                   record.consentId == consentId;
        }

        public bool IsOutdated(FeedbackPermission permission) {
            return GetRecord(permission) is { isOutdated: true };
        }

        public FeedbackPermissionState GetState(FeedbackPermission permission) {
            return GetRecord(permission)?.state ?? FeedbackPermissionState.Unknown;
        }

        public string GetTime(FeedbackPermission permission) {
            return GetRecord(permission)?.timeUtc ?? string.Empty;
        }

        public string GetGrantedConsentId(FeedbackPermission permission) {
            return GetRecord(permission) is { state: FeedbackPermissionState.Granted } record ? record.consentId : string.Empty;
        }

        public int GetGrantedNoticeVersion(FeedbackPermission permission) {
            return GetRecord(permission) is { state: FeedbackPermissionState.Granted } record ? record.noticeVersion : 0;
        }

        public int GetCurrentNoticeVersion(FeedbackPermission permission) {
            return GetSettings(permission).noticeVersion;
        }

        public bool IsDataDeletedOnRevoke(FeedbackPermission permission) {
            return GetSettings(permission).deleteDataOnRevoke;
        }

        public bool TryGetCurrentNotice(FeedbackPermission permission, out FeedbackServiceConfig.ConsentNotice notice) {
            return TryGetNotice(permission, GetCurrentNoticeVersion(permission), out notice);
        }

        public void Set(FeedbackPermission permission, FeedbackPermissionState state) {
            var settings = GetSettings(permission);

            if (string.IsNullOrEmpty(settings.stateKey)) {
                Debug.LogWarning($"{nameof(FeedbackConsents)}: can not set permission {permission} to {state}, " +
                                 $"PlayerPrefs key is not set.");
                return;
            }

            var previous = GetRecord(permission);

            string time = state == FeedbackPermissionState.Unknown
                ? string.Empty
                : DateTime.UtcNow.ToString(TimeFormat, CultureInfo.InvariantCulture);

            string consentId = state != FeedbackPermissionState.Granted ? string.Empty
                : previous is { state: FeedbackPermissionState.Granted } ? previous.consentId
                : Guid.NewGuid().ToString("N");

            var record = new Record(state, time, settings.noticeVersion, consentId);

            PlayerPrefs.SetInt(settings.stateKey, (int) state);
            PlayerPrefs.SetString(settings.stateKey + TimeKeySuffix, time);
            PlayerPrefs.SetInt(settings.stateKey + NoticeVersionKeySuffix, settings.noticeVersion);
            PlayerPrefs.SetString(settings.stateKey + ConsentIdKeySuffix, consentId);
            PlayerPrefs.Save();

            SetRecord(permission, record);

            var receipt = state == FeedbackPermissionState.Unknown ? null : CreateReceipt(permission, record);
            if (receipt != null) WriteReceipt(receipt);

            OnChanged.Invoke(permission, new Change(previous, record, receipt));
        }

        public void Clear(FeedbackPermission permission) {
            var settings = GetSettings(permission);
            if (string.IsNullOrEmpty(settings.stateKey)) return;

            var previous = GetRecord(permission);
            var record = new Record(FeedbackPermissionState.Unknown, string.Empty, 0, string.Empty);

            PlayerPrefs.DeleteKey(settings.stateKey);
            PlayerPrefs.DeleteKey(settings.stateKey + TimeKeySuffix);
            PlayerPrefs.DeleteKey(settings.stateKey + NoticeVersionKeySuffix);
            PlayerPrefs.DeleteKey(settings.stateKey + ConsentIdKeySuffix);
            PlayerPrefs.Save();

            SetRecord(permission, record);

            OnChanged.Invoke(permission, new Change(previous, record, receipt: null));
        }

        public static string GetCategoryName(FeedbackPermission permission) {
            return permission switch {
                FeedbackPermission.Diagnostics => "diagnostics",
                FeedbackPermission.Gamedata => "gamedata",
                _ => "unknown",
            };
        }

        private Record Load(FeedbackPermission permission) {
            var settings = GetSettings(permission);
            if (string.IsNullOrEmpty(settings.stateKey)) return null;

            var state = (FeedbackPermissionState) Math.Clamp(PlayerPrefs.GetInt(settings.stateKey, 0), -1, 1);
            string time = PlayerPrefs.GetString(settings.stateKey + TimeKeySuffix, string.Empty);
            int noticeVersion = PlayerPrefs.GetInt(settings.stateKey + NoticeVersionKeySuffix, 0);
            string consentId = PlayerPrefs.GetString(settings.stateKey + ConsentIdKeySuffix, string.Empty);

            bool isOutdated = state != FeedbackPermissionState.Unknown && noticeVersion < settings.noticeVersion;
            bool isGrantedWithoutPeriod = state == FeedbackPermissionState.Granted && string.IsNullOrEmpty(consentId);

            return isOutdated || isGrantedWithoutPeriod
                ? new Record(FeedbackPermissionState.Unknown, string.Empty, noticeVersion, string.Empty, isOutdated: true)
                : new Record(state, time, noticeVersion, consentId);
        }

        private Record GetRecord(FeedbackPermission permission) {
            return permission switch {
                FeedbackPermission.Diagnostics => _diagnostics,
                FeedbackPermission.Gamedata => _gamedata,
                _ => null,
            };
        }

        private void SetRecord(FeedbackPermission permission, Record record) {
            switch (permission) {
                case FeedbackPermission.Diagnostics:
                    _diagnostics = record;
                    break;

                case FeedbackPermission.Gamedata:
                    _gamedata = record;
                    break;
            }
        }

        private FeedbackServiceConfig.ConsentSettings GetSettings(FeedbackPermission permission) {
            if (_config == null) return default;

            return permission switch {
                FeedbackPermission.Diagnostics => _config.DiagnosticsConsent,
                FeedbackPermission.Gamedata => _config.GamedataConsent,
                _ => default,
            };
        }

        private bool TryGetNotice(FeedbackPermission permission, int version, out FeedbackServiceConfig.ConsentNotice notice) {
            var notices = GetSettings(permission).notices;

            for (int i = 0; i < notices?.Length; i++) {
                if (notices[i].version != version) continue;

                notice = notices[i];
                return true;
            }

            notice = default;
            return false;
        }

        private Receipt CreateReceipt(FeedbackPermission permission, Record record) {
            bool hasNotice = TryGetNotice(permission, record.noticeVersion, out var notice);

            if (!hasNotice) {
                Debug.LogWarning($"{nameof(FeedbackConsents)}: notice {record.noticeVersion} of permission {permission} " +
                                 $"is not archived in config [{_config.name}], the receipt has no notice hash.");
            }

            return new Receipt {
                receiptId = Guid.NewGuid().ToString("N"),
                category = GetCategoryName(permission),
                state = record.state.ToString(),
                consentId = record.consentId,
                noticeVersion = record.noticeVersion,
                noticeHash = hasNotice ? GetNoticeHash(notice) : string.Empty,
                implementationVersion = hasNotice ? notice.implementationVersion : string.Empty,
                build = Application.version,
                timeUtc = record.timeUtc,
            };
        }

        private static string GetNoticeHash(FeedbackServiceConfig.ConsentNotice notice) {
            var sb = new StringBuilder();

            for (int i = 0; i < notice.texts?.Length; i++) {
                if (notice.texts[i] != null) sb.Append(notice.texts[i].text).Append('\n');
            }

            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));

            return BitConverter.ToString(hash).Replace("-", string.Empty).ToLowerInvariant();
        }

        private void WriteReceipt(Receipt receipt) {
            try {
                string folder = Path.GetDirectoryName(_receiptsPath);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder)) Directory.CreateDirectory(folder);

                File.AppendAllText(_receiptsPath, JsonUtility.ToJson(receipt) + "\n", Encoding.UTF8);
            }
            catch (Exception e) {
                Debug.LogWarning($"{nameof(FeedbackConsents)}: can not write consent receipt into {_receiptsPath}: {e.Message}.");
            }
        }
    }

}
