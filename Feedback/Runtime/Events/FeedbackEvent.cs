namespace MisterGames.Feedback {

    public abstract class FeedbackEvent {

        public string Name { get; }

        protected FeedbackEvent(string name) {
            Name = name;
        }

        internal abstract void Dispatch(IFeedbackSender sender, FeedbackEntry entry);
    }

    public abstract class FeedbackEvent<TSelf> : FeedbackEvent where TSelf : FeedbackEvent<TSelf> {

        protected FeedbackEvent(string name) : base(name) { }

        internal override void Dispatch(IFeedbackSender sender, FeedbackEntry entry) {
            if (sender is IFeedbackEventHandler<TSelf> handler) {
                handler.Handle((TSelf) this, entry);
                return;
            }

            if (!string.IsNullOrEmpty(Name)) sender.RecordEvent(entry);
        }
    }

}
