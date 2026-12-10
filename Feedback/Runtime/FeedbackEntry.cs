using System;

namespace MisterGames.Feedback {

    internal enum FeedbackEntryKind {
        Log,
        Event,
    }

    internal sealed class FeedbackEntry {
        public FeedbackEntryKind kind;
        public DateTime timeUtc;
        public string category;
        public string type;
        public string message;
        public string stack;
        public string code;
        public string exception;
        public int consentVersion;
        public int dropped;
        public string name;
        public FeedbackEventParam[] parameters;
        public FeedbackEvent feedbackEvent;
    }

}
