namespace MisterGames.Feedback {

    public enum FeedbackPermission {
        Diagnostics,
        Gamedata,
    }

    public enum FeedbackPermissionState {
        Denied = -1,
        Unknown = 0,
        Granted = 1,
    }

}
