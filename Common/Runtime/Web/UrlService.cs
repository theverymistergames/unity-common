using System;
using UnityEngine;

namespace MisterGames.Common.Web {

    public sealed class UrlService : IUrlService {

        public static readonly IUrlService Main = new UrlService();

        public event Action<UrlObject> OnUrlOpened = delegate { };

        public void OpenUrl(UrlObject url) {
            if (url == null) return;

            Debug.Log($"UrlService: f {Time.frameCount}, open url [{url.name}] {url.Url}");

            Application.OpenURL(url.Url);
            OnUrlOpened.Invoke(url);
        }
    }

}
