using System;
using UnityEngine;

namespace MisterGames.Feedback {

    /// <summary>
    /// Settings of the <see cref="FeedbackService"/>: where entries are sent and how they are queued.
    /// </summary>
    [CreateAssetMenu(fileName = nameof(FeedbackServiceConfig), menuName = "MisterGames/Feedback/" + nameof(FeedbackServiceConfig))]
    public sealed class FeedbackServiceConfig : ScriptableObject {

        [Header("Backends")]
        [Tooltip("Backend of a country that is not listed in the country backends. Empty means no collection.")]
        [SerializeField] private FeedbackBackend _defaultBackend;
        [Tooltip("Backend used when the country is unknown: Steam is not running or is not initialized. " +
                 "Empty means no collection.")]
        [SerializeField] private FeedbackBackend _unknownCountryBackend;
        [Tooltip("Backends of the listed countries, the first match is used. A country is the ISO 3166-1 alpha-2 code " +
                 "Steam reports by the IP address, for example RU. The country is remembered on the first consent, " +
                 "so the data of an installation stays in one backend.")]
        [SerializeField] private CountryBackend[] _countryBackends;

        [Serializable]
        public struct CountryBackend {

            public string[] countries;

            [Tooltip("Empty means no collection.")]
            public FeedbackBackend backend;

            public bool Contains(string country) {
                for (int i = 0; i < countries?.Length; i++) {
                    if (string.Equals(countries[i]?.Trim(), country, StringComparison.OrdinalIgnoreCase)) return true;
                }

                return false;
            }
        }

        [Header("Queue")]
        [Tooltip("Period of recording the queued entries into the backend, in seconds.")]
        [SerializeField] [Min(0.1f)] private float _tickPeriodSec = 5f;
        [Tooltip("Max entries waiting in the queue. The oldest entries are dropped on overflow.")]
        [SerializeField] [Min(1)] private int _maxEntriesInQueue = 1000;
        [Tooltip("Entry message is truncated to this length.")]
        [SerializeField] [Min(1)] private int _maxMessageLength = 4000;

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

            [Tooltip("Revocation requests the deletion of the data of this installation in every backend it has used. " +
                     "Unity Analytics deletes the data of a player as a whole, so the data of the other category is deleted too. " +
                     "Consent receipts are kept anyway.")]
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
        [Tooltip("Contact email for the data requests, opened from the settings with the analytics user id in the letter.")]
        [SerializeField] private string _contactEmail;

        [Header("Debug")]
        [Tooltip("Write logs of the feedback service itself into the console.")]
        [SerializeField] private bool _enableLogs = true;
        [Tooltip("Send feedback while playing in the editor.")]
        [SerializeField] private bool _enableInEditor = true;
        [Tooltip("Send feedback from a development build. It is off by default: such a build is usually " +
                 "played by the team, and its logs would mix into the ones of the testers.")]
        [SerializeField] private bool _enableInDevelopmentBuild;
        [Tooltip("Country used instead of the one Steam reports, in the editor and in a development build only. " +
                 "The country remembered on the first consent is ignored and is not overwritten while it is set.")]
        [SerializeField] private string _countryOverride;

        public FeedbackBackend DefaultBackend => _defaultBackend;
        public FeedbackBackend UnknownCountryBackend => _unknownCountryBackend;
        public CountryBackend[] CountryBackends => _countryBackends;

        public float TickPeriodSec => _tickPeriodSec;
        public int MaxEntriesInQueue => _maxEntriesInQueue;
        public int MaxMessageLength => _maxMessageLength;


        public bool ForwardUnityLogs => _forwardUnityLogs;
        public bool ForwardErrors => _forwardErrors;
        public bool ForwardAsserts => _forwardAsserts;
        public bool ForwardExceptions => _forwardExceptions;
        public int MaxSameMessagesInRow => _maxSameMessagesInRow;
        public string[] AllowedErrorMessagePrefixes => _allowedErrorMessagePrefixes;

        public string PrivacyPolicyUrl => _privacyPolicyUrl;
        public string ContactEmail => _contactEmail;

        public ConsentSettings DiagnosticsConsent => _diagnosticsConsent;
        public ConsentSettings GamedataConsent => _gamedataConsent;

        public bool EnableLogs => _enableLogs;
        public bool EnableInEditor => _enableInEditor;
        public bool EnableInDevelopmentBuild => _enableInDevelopmentBuild;
        public string CountryOverride => _countryOverride;
    }

}
