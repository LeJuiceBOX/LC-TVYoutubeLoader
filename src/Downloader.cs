using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace YouTubeChannel
{
    /// <summary>A finished download, or the reason there isn't one.</summary>
    internal sealed class Download
    {
        public string FilePath;
        public double Seconds;
        public string Error;
    }

    /// <summary>
    /// Gets videos with yt-dlp. YouTube serves most videos as a picture and a sound file now, and the game can't play
    /// those side by side, so ffmpeg joins them into one MP4 first.
    /// </summary>
    internal sealed class Downloader : MonoBehaviour
    {
        private const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
        private const string FfmpegUrl = "https://github.com/ffbinaries/ffbinaries-prebuilt/releases/download/v6.1/ffmpeg-6.1-win-64.zip";

        // H.264 and AAC, because the game can't play YouTube's newer formats.
        private const string Format = "bv*[vcodec^=avc1]+ba[acodec^=mp4a]/b[vcodec^=avc1][acodec^=mp4a]/18";
        // The TV's screen is about 800x450, so more than 480p is wasted download.
        private const string Quality = "res:480";

        private static readonly Regex errorPrefix = new Regex(@"^ERROR:\s*(?:\[[^\]]*\]\s*(?:\S+:\s*)?)?");

        private const float SweepEvery = 5f;

        private string ytDlp, ffmpeg, videos;
        // The one video that's worth keeping, or null for none.
        private string wanted;
        private float nextSweep;
        private bool gettingTools, checkedForUpdate;

        private readonly Dictionary<string, Download> finished = new Dictionary<string, Download>();
        private readonly Dictionary<string, List<Action<Download>>> running = new Dictionary<string, List<Action<Download>>>();

        public void Setup(string folder)
        {
            ytDlp = Path.Combine(folder, "yt-dlp.exe");
            ffmpeg = Path.Combine(folder, "ffmpeg.exe");
            videos = Path.Combine(folder, "videos");
            try
            {
                // Whatever the last session couldn't delete.
                if (Directory.Exists(videos))
                {
                    Directory.Delete(videos, true);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't delete old videos: {e.Message}");
            }
            Directory.CreateDirectory(videos);
            Application.quitting += Quit;
            StartCoroutine(GetTools());
        }

        /// <summary>
        /// Calls back on the main thread, right away if the video is already here. The video before it gets deleted.
        /// </summary>
        public void Fetch(string id, Action<Download> done)
        {
            wanted = id;
            if (finished.TryGetValue(id, out Download download) && File.Exists(download.FilePath))
            {
                done(download);
                return;
            }
            if (running.TryGetValue(id, out List<Action<Download>> waiting))
            {
                waiting.Add(done);
                return;
            }
            running[id] = new List<Action<Download>> { done };
            StartCoroutine(Run(id));
        }

        /// <summary>Deletes the last video too.</summary>
        public void DropAll() => wanted = null;

        private void Update()
        {
            if (Time.unscaledTime >= nextSweep)
            {
                nextSweep = Time.unscaledTime + SweepEvery;
                Sweep();
            }
        }

        private void Quit()
        {
            DropAll();
            TVScript tv = FindObjectOfType<TVScript>();
            if (tv != null)
            {
                // It can't be deleted while it's playing.
                tv.video.Stop();
            }
            for (int tries = 0; tries < 5 && !Sweep(); tries++)
            {
                Thread.Sleep(100);
            }
        }

        // Deletes every video but the wanted one. Returns false if some are still in use, to try again later.
        private bool Sweep()
        {
            bool clean = true;
            try
            {
                foreach (string path in Directory.GetFiles(videos))
                {
                    // yt-dlp puts other things after the ID while it's working, such as ID.f134.mp4.part.
                    string id = Path.GetFileName(path).Split('.')[0];
                    if (id == wanted)
                    {
                        continue;
                    }
                    if (running.ContainsKey(id))
                    {
                        clean = false;
                        continue;
                    }
                    try
                    {
                        File.Delete(path);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                    {
                        clean = false;
                    }
                }
            }
            catch (IOException)
            {
                // Someone deleted the folder. The next download makes it again.
            }
            return clean;
        }

        private IEnumerator Run(string id)
        {
            yield return GetTools();

            var download = new Download();
            if (!File.Exists(ytDlp) || !File.Exists(ffmpeg))
            {
                download.Error = "yt-dlp or ffmpeg couldn't be downloaded.";
            }
            else
            {
                var output = new List<string>();
                var errors = new List<string>();
                Process process = null;
                try
                {
                    process = Launch(id, output, errors);
                }
                catch (Exception e)
                {
                    download.Error = "yt-dlp couldn't start: " + e.Message;
                }
                if (process != null)
                {
                    while (!process.HasExited)
                    {
                        yield return null;
                    }
                    // Returns once the last of the output is in.
                    process.WaitForExit();
                    Finish(download, id, process.ExitCode, output, errors);
                    process.Dispose();
                }
            }

            if (download.Error == null)
            {
                finished[id] = download;
            }
            else
            {
                Plugin.Log.LogError($"Couldn't get {id}: {download.Error}");
            }
            List<Action<Download>> waiting = running[id];
            running.Remove(id);
            foreach (Action<Download> done in waiting)
            {
                done(download);
            }
        }

        private Process Launch(string id, List<string> output, List<string> errors)
        {
            Directory.CreateDirectory(videos);
            string arguments = string.Join(" ", new[]
            {
                "--ignore-config",
                "--no-playlist",
                "--socket-timeout 15",
                "--match-filters " + Quote($"!is_live & duration <=? {Plugin.MaxMinutes.Value * 60}"),
                "--format " + Quote(Format),
                "--format-sort " + Quote(Quality),
                "--merge-output-format mp4",
                "--ffmpeg-location " + Quote(ffmpeg),
                "--paths " + Quote(videos),
                "--output " + Quote("%(id)s.%(ext)s"),
                "--print " + Quote("after_move:%(duration)s"),
                "--",
                Quote("https://www.youtube.com/watch?v=" + id),
            });

            var process = new Process
            {
                StartInfo = new ProcessStartInfo(ytDlp, arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = videos,
                },
            };
            process.OutputDataReceived += (_, line) => Keep(output, line.Data);
            process.ErrorDataReceived += (_, line) => Keep(errors, line.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            return process;
        }

        // Runs on yt-dlp's own thread.
        private static void Keep(List<string> lines, string line)
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                lock (lines)
                {
                    lines.Add(line.Trim());
                }
            }
        }

        private static string Quote(string text) => "\"" + text + "\"";

        private void Finish(Download download, string id, int exitCode, List<string> output, List<string> errors)
        {
            foreach (string line in errors)
            {
                Plugin.Log.LogInfo("yt-dlp: " + line);
            }
            string path = Path.Combine(videos, id + ".mp4");
            if (File.Exists(path)
                && double.TryParse(output.LastOrDefault(), NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
                && seconds > 0)
            {
                download.FilePath = path;
                download.Seconds = seconds;
                return;
            }

            string error = errors.LastOrDefault(line => line.StartsWith("ERROR:", StringComparison.Ordinal));
            if (error != null)
            {
                error = errorPrefix.Replace(error, "");
                download.Error = error.Length > 120 ? error.Substring(0, 120) + "..." : error;
            }
            else if (exitCode == 0)
            {
                download.Error = $"That's a live stream, or longer than {Plugin.MaxMinutes.Value} minutes.";
            }
            else
            {
                download.Error = $"yt-dlp failed with code {exitCode}.";
            }
        }

        // yt-dlp is replaced when it's over a day old, because YouTube breaks old versions all the time.
        private IEnumerator GetTools()
        {
            while (gettingTools)
            {
                yield return null;
            }
            gettingTools = true;

            bool old = File.Exists(ytDlp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(ytDlp) > TimeSpan.FromDays(1);
            if (!File.Exists(ytDlp) || (old && !checkedForUpdate))
            {
                checkedForUpdate = true;
                Plugin.Log.LogInfo("Downloading yt-dlp");
                yield return Save(YtDlpUrl, ytDlp);
            }

            if (!File.Exists(ffmpeg))
            {
                Plugin.Log.LogInfo("Downloading ffmpeg (52 MB, only the first time)");
                string zip = ffmpeg + ".zip";
                yield return Save(FfmpegUrl, zip);
                if (File.Exists(zip))
                {
                    Task unzip = Task.Run(() => Unzip(zip));
                    while (!unzip.IsCompleted)
                    {
                        yield return null;
                    }
                    if (unzip.IsFaulted)
                    {
                        Plugin.Log.LogError($"Couldn't unzip ffmpeg: {unzip.Exception.GetBaseException().Message}");
                    }
                }
            }

            gettingTools = false;
        }

        private static IEnumerator Save(string url, string target)
        {
            string part = target + ".part";
            string error = null;
            using (var request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbGET))
            {
                request.downloadHandler = new DownloadHandlerFile(part);
                yield return request.SendWebRequest();
                if (request.result != UnityWebRequest.Result.Success)
                {
                    error = request.error;
                }
            }
            try
            {
                if (error == null)
                {
                    File.Delete(target);
                    File.Move(part, target);
                }
                else
                {
                    File.Delete(part);
                }
            }
            catch (Exception e)
            {
                error = e.Message;
            }
            if (error != null)
            {
                Plugin.Log.LogError($"Couldn't download {url}: {error}");
            }
        }

        private void Unzip(string zip)
        {
            string part = ffmpeg + ".part";
            using (FileStream stream = File.OpenRead(zip))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                ZipArchiveEntry entry = archive.Entries.First(e => e.Name == "ffmpeg.exe");
                using (Stream from = entry.Open())
                using (FileStream to = File.Create(part))
                {
                    from.CopyTo(to);
                }
            }
            File.Move(part, ffmpeg);
            File.Delete(zip);
        }
    }
}
