using System.Text.RegularExpressions;

namespace YouTubeChannel
{
    internal static class VideoId
    {
        private static readonly Regex id = new Regex(@"\A[A-Za-z0-9_-]{11}\z");

        private static readonly Regex link = new Regex(
            @"(?:youtu\.be/|youtube(?:-nocookie)?\.com/(?:shorts/|live/|embed/|v/|watch\?(?:[^\s#]*&)?v=))([A-Za-z0-9_-]{11})(?![A-Za-z0-9_-])",
            RegexOptions.IgnoreCase);

        public static bool IsValid(string text) => text != null && id.IsMatch(text);

        /// <summary>Gets the video's ID out of a YouTube link, or takes it as it is.</summary>
        public static bool TryRead(string text, out string videoId)
        {
            Match match = link.Match(text);
            videoId = match.Success ? match.Groups[1].Value : text;
            return IsValid(videoId);
        }
    }
}
