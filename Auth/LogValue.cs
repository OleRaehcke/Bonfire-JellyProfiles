using System;
using System.Text;

namespace Jellyfin.Profiles.Auth
{
    /// <summary>Untrusted names are one bounded log field, never another log line.</summary>
    public static class LogValue
    {
        public static string Clean(string? value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            var result = new StringBuilder(Math.Min(value.Length, 256));
            foreach (var ch in value)
            {
                if (result.Length == 256) break;
                result.Append(char.IsControl(ch) || ch == '\u2028' || ch == '\u2029'
                    || (ch >= '\u202a' && ch <= '\u202e') || (ch >= '\u2066' && ch <= '\u2069') ? ' ' : ch);
            }
            return result.ToString();
        }
    }
}
