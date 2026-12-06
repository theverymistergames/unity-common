using System;

namespace MisterGames.Feedback {

    internal interface IFeedbackSender {

        event Action OnUserIdChanged;

        bool IsCollecting { get; }

        bool HasPendingWork { get; }

        bool CanRequestDataDeletion { get; }

        bool IsDataDeletionPending { get; }

        void SetCollecting(bool collecting);

        void Record(FeedbackEntry entry);

        void RecordEvent(FeedbackEntry entry);

        void RequestDataDeletion();

        string GetUserId();

        void Update();

        void Dispose();
    }

}
