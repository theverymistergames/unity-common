namespace MisterGames.Feedback {

    public interface IFeedbackService {

        FeedbackConsents Consents { get; }

        string PrivacyPolicyUrl { get; }

        string ContactEmail { get; }

        /// <summary>
        /// Appends an entry into the send queue of the category. Can be called from any thread,
        /// including the threaded Application.logMessageReceivedThreaded callback.
        /// </summary>
        void AppendLog(FeedbackPermission category, string message);

        bool HasPermission(FeedbackPermission permission);

        FeedbackPermissionState GetPermissionState(FeedbackPermission permission);

        void SetPermissionState(FeedbackPermission permission, FeedbackPermissionState state);

        string GetDataRequestCodes();

        string RequestDataCopy();

        string DeleteDataAndDisableCollection();
    }

}
