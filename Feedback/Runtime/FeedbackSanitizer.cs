using System;
using System.Text;
using System.Text.RegularExpressions;

namespace MisterGames.Feedback {

    internal static class FeedbackSanitizer {

        private const string UrlMask = "<url>";
        private const string EmailMask = "<email>";
        private const string IpMask = "<ip>";
        private const string UserMask = "<user>";
        private const string MachineMask = "<machine>";
        private const string PathMask = "<path>";
        private const int MinIdentityLength = 3;

        private static readonly string[] ProjectRoots = { "Assets/", "Packages/", "Library/PackageCache/" };

        private static readonly Regex UrlRegex = new(@"\b[a-zA-Z][a-zA-Z0-9+.\-]*://[^\s""'<>()]+", RegexOptions.Compiled);
        private static readonly Regex EmailRegex = new(@"[\w.+\-]+@[\w\-]+(\.[\w\-]+)+", RegexOptions.Compiled);
        private static readonly Regex IpRegex = new(@"\b\d{1,3}(\.\d{1,3}){3}(:\d+)?\b", RegexOptions.Compiled);

        private static readonly Regex PathRegex = new(
            @"(?:[A-Za-z]:[\\/]|\\\\[^\s\\/]+[\\/]|(?<![\w.])/(?:home|Users|root|var|tmp|private|mnt|Volumes|opt|data|storage|sdcard)/)[^\s:*?""<>|()\[\]]*",
            RegexOptions.Compiled);

        private static readonly Regex ExceptionTypeRegex = new(@"^\s*([A-Za-z_][\w.]*(?:Exception|Error))\b", RegexOptions.Compiled);
        private static readonly Regex DigitsRegex = new(@"\d+", RegexOptions.Compiled);

        private static readonly Regex UserRegex = CreateIdentityRegex(GetSafe(() => Environment.UserName));
        private static readonly Regex MachineRegex = CreateIdentityRegex(GetSafe(() => Environment.MachineName));

        public static string Sanitize(string text) {
            if (string.IsNullOrEmpty(text)) return text;

            text = UrlRegex.Replace(text, UrlMask);
            text = EmailRegex.Replace(text, EmailMask);
            text = PathRegex.Replace(text, m => SanitizePath(m.Value));
            text = IpRegex.Replace(text, IpMask);

            if (UserRegex != null) text = UserRegex.Replace(text, UserMask);
            if (MachineRegex != null) text = MachineRegex.Replace(text, MachineMask);

            return text;
        }

        public static string GetExceptionType(string message) {
            var match = string.IsNullOrEmpty(message) ? null : ExceptionTypeRegex.Match(message);
            return match is { Success: true } ? match.Groups[1].Value : string.Empty;
        }

        public static string GetErrorCode(string sanitizedMessage) {
            string template = DigitsRegex.Replace(GetFirstLine(sanitizedMessage).Trim(), "#");

            uint hash = 2166136261;
            byte[] bytes = Encoding.UTF8.GetBytes(template);

            for (int i = 0; i < bytes.Length; i++) {
                hash = (hash ^ bytes[i]) * 16777619;
            }

            return hash.ToString("x8");
        }

        private static string SanitizePath(string path) {
            string normalized = path.Replace('\\', '/');

            for (int i = 0; i < ProjectRoots.Length; i++) {
                int index = normalized.IndexOf(ProjectRoots[i], StringComparison.Ordinal);
                if (index >= 0) return normalized[index..];
            }

            int nameIndex = normalized.LastIndexOf('/');
            string name = nameIndex >= 0 ? normalized[(nameIndex + 1)..] : string.Empty;

            return string.IsNullOrEmpty(name) ? PathMask : $"{PathMask}/{name}";
        }

        private static string GetFirstLine(string text) {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            int index = text.IndexOf('\n');
            return index < 0 ? text : text[..index];
        }

        private static Regex CreateIdentityRegex(string identity) {
            return string.IsNullOrWhiteSpace(identity) || identity.Length < MinIdentityLength
                ? null
                : new Regex($@"(?<![\w]){Regex.Escape(identity)}(?![\w])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }

        private static string GetSafe(Func<string> getter) {
            try {
                return getter.Invoke();
            }
            catch (Exception) {
                return null;
            }
        }
    }

}
