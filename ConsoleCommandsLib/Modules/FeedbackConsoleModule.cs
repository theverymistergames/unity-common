using System;
using MisterGames.Common.Service;
using MisterGames.Dbg.Console.Attributes;
using MisterGames.Dbg.Console.Core;
using MisterGames.Feedback;

namespace _Project.Scripts.Runtime.Dbg {

    [Serializable]
    public class FeedbackConsoleModule : IConsoleModule {

        private static readonly FeedbackPermission[] Permissions = { FeedbackPermission.Diagnostics, FeedbackPermission.Gamedata };

        public ConsoleRunner ConsoleRunner { get; set; }

        [ConsoleCommand("feedback/clearconsents")]
        [ConsoleCommandHelp("remove consent decisions of all categories from PlayerPrefs")]
        public void ClearConsents() {
            var consents = Services.Get<IFeedbackService>()?.Consents;

            if (consents == null) {
                ConsoleRunner.AppendLine("Feedback service or its config is not found");
                return;
            }

            for (int i = 0; i < Permissions.Length; i++) {
                var permission = Permissions[i];
                var state = consents.GetState(permission);

                consents.Clear(permission);
                ConsoleRunner.AppendLine($"{permission}: {state} -> {consents.GetState(permission)}");
            }
        }
    }

}
