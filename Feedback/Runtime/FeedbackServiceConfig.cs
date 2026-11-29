using System;
using UnityEngine;

namespace MisterGames.Feedback {

    /// <summary>
    /// Settings of the <see cref="FeedbackService"/>: where entries are sent and how they are batched.
    /// </summary>
    [CreateAssetMenu(fileName = nameof(FeedbackServiceConfig), menuName = "MisterGames/Feedback/" + nameof(FeedbackServiceConfig))]
    public sealed class FeedbackServiceConfig : ScriptableObject {

        [Header("Connection")]
        [Tooltip("Google Apps Script web app url, deployed with access for anyone, ends with /exec. " +
                 "Feedback is not sent while the url or the token is empty.")]
        [SerializeField] private string _webAppUrl;
        [Tooltip("Shared secret checked on the Apps Script side.")]
        [SerializeField] private string _token;
        [Tooltip("Request timeout in seconds. Apps Script needs time to start up on the first request, " +
                 "so a small timeout can drop batches that would be accepted otherwise.")]
        [SerializeField] [Min(1)] private int _requestTimeoutSec = 60;

        [Header("Batching")]
        [Tooltip("Period of checking the queue and the outbox, in seconds.")]
        [SerializeField] [Min(0.1f)] private float _tickPeriodSec = 5f;
        [Tooltip("Queue is written into an outbox batch file at least this often, in seconds.")]
        [SerializeField] [Min(0.1f)] private float _flushPeriodSec = 30f;
        [Tooltip("Max entries in one batch. Queue is written into the outbox at once when it holds that many entries. " +
                 "Must not exceed the row limit of the receiving Apps Script, which cuts the rest of the batch silently.")]
        [SerializeField] [Min(1)] private int _maxEntriesInBatch = 50;
        [Tooltip("Max entries waiting in the queue. The oldest entries are dropped on overflow.")]
        [SerializeField] [Min(1)] private int _maxEntriesInQueue = 1000;
        [Tooltip("Entry message is truncated to this length.")]
        [SerializeField] [Min(1)] private int _maxMessageLength = 4000;

        [Header("Retry")]
        [Tooltip("Delay before the first retry of a failed batch, in seconds. It is doubled on each failure.")]
        [SerializeField] [Min(0f)] private float _retryPeriodMinSec = 10f;
        [Tooltip("Max delay between retries of a failed batch, in seconds.")]
        [SerializeField] [Min(0f)] private float _retryPeriodMaxSec = 300f;

        [Header("Outbox retention")]
        [Tooltip("Max batch files kept in the outbox of all the categories together. " +
                 "The oldest batches are removed on overflow.")]
        [SerializeField] [Min(1)] private int _maxOutboxFiles = 64;
        [Tooltip("Max total size of the outbox of all the categories together, in MiB. " +
                 "The oldest batches are removed on overflow.")]
        [SerializeField] [Min(0.1f)] private float _maxOutboxSizeMib = 10f;
        [Tooltip("Max age of a batch in the outbox, in days. The age is counted from the oldest event of the batch, " +
                 "so failed sends and retries never extend it. An expired batch is removed without sending.")]
        [SerializeField] [Min(0.01f)] private float _maxOutboxAgeDays = 7f;

        [Header("Unity logs")]
        [Tooltip("Forward Unity logs into the feedback. The handler is called from any thread and only puts " +
                 "an entry into the queue, so no work is done on the thread that printed the log.")]
        [SerializeField] private bool _forwardUnityLogs = true;
        [Tooltip("Forward Debug.LogError and LogErrorFormat.")]
        [SerializeField] private bool _forwardErrors = true;
        [Tooltip("Forward failed assertions.")]
        [SerializeField] private bool _forwardAsserts = true;
        [Tooltip("Forward unhandled exceptions.")]
        [SerializeField] private bool _forwardExceptions = true;
        [Tooltip("Amount of the same message in a row that is forwarded: an error printed every frame " +
                 "would fill the whole queue otherwise. One entry reports that the rest is skipped.")]
        [SerializeField] [Min(1)] private int _maxSameMessagesInRow = 5;
        [Tooltip("Error messages starting with one of these prefixes are checked and sent as sanitized text. " +
                 "Any other error is sent as its exception type and error code only: a hash of the sanitized " +
                 "first line with the numbers masked, so the same errors are grouped without their arbitrary text.")]
        [SerializeField] private string[] _allowedErrorMessagePrefixes;

        [Header("Permissions")]
        [Tooltip("Permission to collect the technical data: hardware, settings, performance, errors and stack traces.")]
        [SerializeField] private ConsentSettings _diagnosticsConsent = new() {
            stateKey = "MisterGames.Feedback.DiagnosticsPermission",
            noticeVersion = 1,
            deleteDataOnRevoke = false,
        };
        [Tooltip("Permission to collect the game data: battles, levels, deaths, records.")]
        [SerializeField] private ConsentSettings _gamedataConsent = new() {
            stateKey = "MisterGames.Feedback.GamedataPermission",
            noticeVersion = 1,
            deleteDataOnRevoke = true,
        };

        [Serializable]
        public struct ConsentSettings {

            [Tooltip("PlayerPrefs key of the permission state, stored as int: 0 unknown, 1 granted, -1 denied. " +
                     "The time of the decision and the version of the shown notice are stored next to it, " +
                     "under the same key with the " + FeedbackConsents.TimeKeySuffix + " and " +
                     FeedbackConsents.NoticeVersionKeySuffix + " suffixes.")]
            public string stateKey;

            [Tooltip("Version of the notice the player decides on. Raise it on a material change of the purposes " +
                     "or of the collected data: a decision made on an older notice is unknown again and is asked anew.")]
            [Min(1)] public int noticeVersion;

            [Tooltip("The revocation request asks the server to delete the data collected in the revoked period. " +
                     "Without it the server only rejects the batches of that period. Consent receipts are kept anyway.")]
            public bool deleteDataOnRevoke;

            [Tooltip("Archive of every notice shown to the players, the current one included. " +
                     "A receipt refers to the notice by its version and the hash of its texts.")]
            public ConsentNotice[] notices;
        }

        [Serializable]
        public struct ConsentNotice {

            [Min(1)] public int version;

            [Tooltip("Version of the implementation the notice describes: what is collected and where it is sent.")]
            public string implementationVersion;

            [Tooltip("Texts of the notice exactly as they are shown, one per language.")]
            public TextAsset[] texts;
        }

        [Header("Data rights")]
        [Tooltip("Privacy policy page opened from the settings.")]
        [SerializeField] private string _privacyPolicyUrl;
        [Tooltip("Contact email for the data requests, opened from the settings with the request codes in the letter.")]
        [SerializeField] private string _contactEmail;
        [Tooltip("PlayerPrefs key of the installation secret. It proves that the data of a consent period belongs " +
                 "to this installation: a grant sends only its hash with the period id, a data request sends the secret. " +
                 "It is created on the first grant and is never a part of the telemetry.")]
        [SerializeField] private string _installationSecretKey = "MisterGames.Feedback.InstallationSecret";
        [Tooltip("Days the server keeps the raw records. Periods and report codes older than that are not listed anymore.")]
        [SerializeField] [Min(1)] private int _serverRetentionDays = 30;
        [Tooltip("Amount of the last sent report codes and data requests kept for the data requests.")]
        [SerializeField] [Min(1)] private int _maxReportCodes = 20;

        [Header("Debug")]
        [Tooltip("Write logs of the feedback service itself into the console.")]
        [SerializeField] private bool _enableLogs = true;
        [Tooltip("Send feedback while playing in the editor.")]
        [SerializeField] private bool _enableInEditor = true;
        [Tooltip("Send feedback from a development build. It is off by default: such a build is usually " +
                 "played by the team, and its logs would mix into the ones of the testers.")]
        [SerializeField] private bool _enableInDevelopmentBuild;

        public string WebAppUrl => _webAppUrl;
        public string Token => _token;
        public int RequestTimeoutSec => _requestTimeoutSec;

        public float TickPeriodSec => _tickPeriodSec;
        public float FlushPeriodSec => _flushPeriodSec;
        public int MaxEntriesInBatch => _maxEntriesInBatch;
        public int MaxEntriesInQueue => _maxEntriesInQueue;
        public int MaxMessageLength => _maxMessageLength;

        public float RetryPeriodMinSec => _retryPeriodMinSec;
        public float RetryPeriodMaxSec => _retryPeriodMaxSec;
        public int MaxOutboxFiles => _maxOutboxFiles;
        public long MaxOutboxSizeBytes => (long) (_maxOutboxSizeMib * 1024f * 1024f);
        public TimeSpan MaxOutboxAge => TimeSpan.FromDays(_maxOutboxAgeDays);

        public bool ForwardUnityLogs => _forwardUnityLogs;
        public bool ForwardErrors => _forwardErrors;
        public bool ForwardAsserts => _forwardAsserts;
        public bool ForwardExceptions => _forwardExceptions;
        public int MaxSameMessagesInRow => _maxSameMessagesInRow;
        public string[] AllowedErrorMessagePrefixes => _allowedErrorMessagePrefixes;

        public string PrivacyPolicyUrl => _privacyPolicyUrl;
        public string ContactEmail => _contactEmail;
        public string InstallationSecretKey => _installationSecretKey;
        public TimeSpan ServerRetention => TimeSpan.FromDays(_serverRetentionDays);
        public int MaxReportCodes => _maxReportCodes;

        public ConsentSettings DiagnosticsConsent => _diagnosticsConsent;
        public ConsentSettings GamedataConsent => _gamedataConsent;

        public bool EnableLogs => _enableLogs;
        public bool EnableInEditor => _enableInEditor;
        public bool EnableInDevelopmentBuild => _enableInDevelopmentBuild;

#if UNITY_EDITOR
        // Settings of the feedback log analyzer window. They are editor only on purpose: the credentials
        // are a service account key, and a field that does not exist in a build can not drag it into one.

        [Header("Analyzer (editor only)")]
        [Tooltip("Service account json with read access to the feedback spreadsheet, " +
                 "the same asset the GoogleSheetImporter uses. Never included into a build.")]
        [SerializeField] private UnityEngine.TextAsset _analyzerCredentials;
        [Tooltip("Id of the feedback spreadsheet, the part of its url between /d/ and /edit.")]
        [SerializeField] private string _analyzerSpreadsheetId;
        [Tooltip("Name of the tab the web app writes rows into.")]
        [SerializeField] private string _analyzerSheetName = "Logs";

        public UnityEngine.TextAsset AnalyzerCredentials => _analyzerCredentials;
        public string AnalyzerSpreadsheetId => _analyzerSpreadsheetId;
        public string AnalyzerSheetName => _analyzerSheetName;
#endif
    }

}
