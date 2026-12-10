using System;

namespace MisterGames.Feedback {

    public interface IFeedbackService {

        event Action<string> OnDataRequestCodesChanged;

        FeedbackConsents Consents { get; }

        string PrivacyPolicyUrl { get; }

        string ContactEmail { get; }

        bool IsCollectionAvailable { get; }

        bool CanRequestDataDeletion { get; }

        /// <summary>
        /// Appends an entry into the send queue of the category. Can be called from any thread,
        /// including the threaded Application.logMessageReceivedThreaded callback.
        /// </summary>
        void AppendLog(FeedbackPermission category, string message);

        void AppendEvent(FeedbackPermission category, string name, FeedbackEventParams parameters);

        void AppendEvent(FeedbackPermission category, FeedbackEvent feedbackEvent, FeedbackEventParams parameters);

        bool HasPermission(FeedbackPermission permission);

        FeedbackPermissionState GetPermissionState(FeedbackPermission permission);

        void SetPermissionState(FeedbackPermission permission, FeedbackPermissionState state);

        string GetDataRequestCodes();

        string RequestDataCopy();

        string DeleteDataAndDisableCollection();
    }

}
