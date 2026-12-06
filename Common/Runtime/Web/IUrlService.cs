using System;

namespace MisterGames.Common.Web {

    public interface IUrlService {

        event Action<UrlObject> OnUrlOpened;

        void OpenUrl(UrlObject url);
    }

}
