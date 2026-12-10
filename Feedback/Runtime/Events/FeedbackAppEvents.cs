namespace MisterGames.Feedback {

    public sealed class FeedbackGameReadyEvent : FeedbackEvent<FeedbackGameReadyEvent> {

        public FeedbackGameReadyEvent(string name) : base(name) { }
    }

    public sealed class FeedbackScreenEvent : FeedbackEvent<FeedbackScreenEvent> {

        public string Screen { get; }

        public FeedbackScreenEvent(string name, string screen) : base(name) {
            Screen = screen;
        }
    }

}
