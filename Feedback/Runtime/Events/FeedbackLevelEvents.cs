namespace MisterGames.Feedback {

    public sealed class FeedbackLevelStartEvent : FeedbackEvent<FeedbackLevelStartEvent> {

        public string Level { get; }
        public int Attempt { get; }

        public FeedbackLevelStartEvent(string name, string level, int attempt = 0) : base(name) {
            Level = level;
            Attempt = attempt;
        }
    }

    public sealed class FeedbackLevelCompleteEvent : FeedbackEvent<FeedbackLevelCompleteEvent> {

        public string Level { get; }
        public float DurationSec { get; }

        public FeedbackLevelCompleteEvent(string name, string level, float durationSec = -1f) : base(name) {
            Level = level;
            DurationSec = durationSec;
        }
    }

    public sealed class FeedbackLevelAbandonEvent : FeedbackEvent<FeedbackLevelAbandonEvent> {

        public string Level { get; }

        public FeedbackLevelAbandonEvent(string name, string level) : base(name) {
            Level = level;
        }
    }

}
