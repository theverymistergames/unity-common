using UnityEngine;

namespace MisterGames.Feedback {

    public enum FeedbackRunResult {
        Win,
        Lose,
        Quit,
        Death,
    }

    public sealed class FeedbackRunStartEvent : FeedbackEvent<FeedbackRunStartEvent> {

        public string Mode { get; }

        public FeedbackRunStartEvent(string name, string mode) : base(name) {
            Mode = mode;
        }
    }

    public sealed class FeedbackRunProgressEvent : FeedbackEvent<FeedbackRunProgressEvent> {

        public int Depth { get; }
        public string Label { get; }

        public FeedbackRunProgressEvent(string name, int depth, string label) : base(name) {
            Depth = depth;
            Label = label;
        }
    }

    public sealed class FeedbackRunEndEvent : FeedbackEvent<FeedbackRunEndEvent> {

        public FeedbackRunResult Result { get; }

        public FeedbackRunEndEvent(string name, FeedbackRunResult result) : base(name) {
            Result = result;
        }
    }

    public sealed class FeedbackDeathEvent : FeedbackEvent<FeedbackDeathEvent> {

        public string Cause { get; }
        public Vector3? Position { get; }
        public int Wave { get; }

        public FeedbackDeathEvent(string name, string cause, Vector3? position = null, int wave = -1) : base(name) {
            Cause = cause;
            Position = position;
            Wave = wave;
        }
    }

}
