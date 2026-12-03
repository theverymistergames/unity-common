using System;

namespace MisterGames.Feedback {

    internal sealed class FeedbackEntry {
        public DateTime timeUtc;
        public string category;
        public string type;
        public string message;
        public string stack;
        public string code;
        public string exception;
        public int consentVersion;
        public int dropped;
    }

}
