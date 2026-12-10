namespace MisterGames.Feedback {

    internal interface IFeedbackEventHandler<in TEvent> where TEvent : FeedbackEvent {

        void Handle(TEvent feedbackEvent, FeedbackEntry entry);
    }

}
