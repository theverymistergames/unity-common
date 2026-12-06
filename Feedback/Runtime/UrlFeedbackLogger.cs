using MisterGames.Common.Web;
using UnityEngine;

namespace MisterGames.Feedback {

    public sealed class UrlFeedbackLogger : MonoBehaviour {

        private const string EventName = "urlOpen";
        private const string UrlParameter = "url";

        private readonly FeedbackEventParams _parameters = new();

        private void OnEnable() {
            UrlService.Main.OnUrlOpened += OnUrlOpened;
        }

        private void OnDisable() {
            UrlService.Main.OnUrlOpened -= OnUrlOpened;
        }

        private void OnUrlOpened(UrlObject url) {
            _parameters.Clear();
            _parameters.Add(UrlParameter, url.Url);

            FeedbackService.TrackEvent(FeedbackPermission.Gamedata, EventName, _parameters);
        }
    }

}
