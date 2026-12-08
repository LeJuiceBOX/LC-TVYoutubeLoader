using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Video;

namespace YouTubeChannel
{
    /// <summary>
    /// The YouTube channel. The host decides what's on and when it starts, every player downloads their own copy, and
    /// the server's clock keeps the copies together.
    /// </summary>
    internal sealed class Channel : MonoBehaviour
    {
        private const string Message = "YouTubeChannel";
        // Players send the first four to the host. The host answers with State.
        private const byte Ask = 0, Switch = 1, Request = 2, Ready = 3, State = 4;

        private const float TickEvery = 0.25f;
        // How long the host waits for the others once someone has the video, and how long for anyone at all.
        private const float WaitForOthers = 20f;
        private const float WaitForAnyone = 600f;
        // How early to open the video so it can start on time.
        private const double OpenAhead = 2;
        private const float OpenTimeout = 6f;
        private const int OpenTries = 3;
        private const double AllowedDrift = 1.5;

        private enum Showing
        {
            Nothing,
            Card,
            Opening,
            Video,
        }

        public static Channel Instance { get; private set; }

        private Downloader downloader;

        // The host's word, the same for everyone.
        private bool tuned;
        private int round;
        private string videoId = "";
        // On the server's clock. Below 0 until the video starts.
        private double startsAt = -1;

        // This player's copy of the video.
        private string file;
        private double seconds;
        private bool failed;

        private bool inLobby;

        // Only used on the host.
        private readonly HashSet<ulong> players = new HashSet<ulong>();
        private readonly HashSet<ulong> waitingFor = new HashSet<ulong>();
        private double longest;
        private float waitUntil;
        private double rotationPaused;
        private double offsetWhenTuned;

        // Only used by the other players: whether the host has answered yet.
        private bool synced;
        private int asksLeft;
        private float nextAsk;

        private TVScript television;
        private Showing showing;
        private int opened;
        private float nextCheck;
        private float nextTick;
        // Just left the channel, and the Television mod hasn't put anything on yet.
        private bool leaving;
        private float leaveUntil;

        private static double Now => NetworkManager.Singleton.ServerTime.Time;

        /// <summary>False on a lobby whose host doesn't have this mod.</summary>
        public bool Connected => synced;

        public void Setup(Downloader from)
        {
            Instance = this;
            downloader = from;
        }

        /// <summary>Called when the ship loads, on the host and on every player who joins.</summary>
        public void Joined()
        {
            tuned = false;
            round = 0;
            videoId = "";
            startsAt = -1;
            file = null;
            failed = false;
            inLobby = true;
            players.Clear();
            waitingFor.Clear();
            showing = Showing.Nothing;

            NetworkManager network = NetworkManager.Singleton;
            if (network == null || network.CustomMessagingManager == null)
            {
                return;
            }
            network.CustomMessagingManager.RegisterNamedMessageHandler(Message, Received);
            synced = network.IsServer;
            asksLeft = 10;
            nextAsk = 0;
        }

        // ---- What players can do ----

        public void PlayVideo(string id)
        {
            if (NetworkManager.Singleton.IsServer)
            {
                StartVideo(id);
                return;
            }
            using var message = new FastBufferWriter(64, Allocator.Temp);
            message.WriteValueSafe(Request);
            message.WriteValueSafe(id);
            Send(NetworkManager.ServerClientId, message);
        }

        public void TuneIn()
        {
            if (NetworkManager.Singleton.IsServer)
            {
                Tune();
                SendStateToAll();
                return;
            }
            SendKind(Switch);
        }

        // ---- The Television mod ----

        /// <summary>The Television mod wants to put something on. Returns whether it may.</summary>
        public bool OnPlay(TVScript tv)
        {
            if (!tuned)
            {
                leaving = false;
                return true;
            }
            television = tv;
            Refresh(tv);
            return false;
        }

        /// <summary>
        /// On the host, someone pressed Q. YouTube comes after the last show in the rotation and before the first.
        /// Returns whether the Television mod should go to its next show.
        /// </summary>
        public bool OnSkip(TVScript tv)
        {
            if (tuned)
            {
                // Its rotation runs on the clock, so put it back where it was and let it move on from there.
                TelevisionMod.Offset = rotationPaused - Now;
                tuned = false;
                // Goes out before the Television mod's own message, so players know to let that one through.
                SendStateToAll();
                return true;
            }
            if (!TelevisionMod.OnLastShow(tv))
            {
                return true;
            }
            Tune();
            SendStateToAll();
            return false;
        }

        // ---- The host ----

        private void Tune()
        {
            if (!tuned)
            {
                offsetWhenTuned = TelevisionMod.Offset;
                rotationPaused = Now + offsetWhenTuned;
                tuned = true;
            }
        }

        private void StartVideo(string id)
        {
            round++;
            videoId = id;
            startsAt = -1;
            longest = 0;
            waitUntil = Time.unscaledTime + WaitForAnyone;
            waitingFor.Clear();
            waitingFor.Add(NetworkManager.ServerClientId);
            waitingFor.UnionWith(players);
            if (Plugin.SwitchOnPlay.Value)
            {
                Tune();
            }
            SendStateToAll();
            LoadVideo();
        }

        // A player has the video, or can't get it (length 0).
        private void PlayerReady(ulong player, double length)
        {
            waitingFor.Remove(player);
            if (length > longest)
            {
                longest = length;
                waitUntil = Mathf.Min(waitUntil, Time.unscaledTime + WaitForOthers);
            }
        }

        private void HostTick(NetworkManager network)
        {
            // Another mod moved the rotation, such as Linux Terminal's tv command. Someone wants to see that instead.
            if (tuned && TelevisionMod.Offset != offsetWhenTuned)
            {
                tuned = false;
                SendStateToAll();
                ShowRotation();
            }
            if (videoId == "")
            {
                return;
            }
            if (startsAt >= 0)
            {
                if (Now > startsAt + longest + 1)
                {
                    StopVideo();
                }
                return;
            }
            waitingFor.RemoveWhere(player => !network.ConnectedClientsIds.Contains(player));
            if (waitingFor.Count > 0 && Time.unscaledTime < waitUntil)
            {
                return;
            }
            if (longest > 0)
            {
                startsAt = Now + 1;
                SendStateToAll();
            }
            else
            {
                StopVideo();
            }
        }

        private void StopVideo()
        {
            videoId = "";
            startsAt = -1;
            file = null;
            SendStateToAll();
        }

        // ---- Everyone ----

        private void LoadVideo()
        {
            file = null;
            seconds = 0;
            failed = false;
            opened = 0;
            if (videoId == "")
            {
                return;
            }
            int forRound = round;
            string id = videoId;
            downloader.Fetch(id, download =>
            {
                // Something else was put on in the meantime, or we're in another lobby by now.
                if (forRound != round || id != videoId || NetworkManager.Singleton == null || !NetworkManager.Singleton.IsListening)
                {
                    return;
                }
                if (download.Error != null)
                {
                    failed = true;
                    Warn(download.Error);
                }
                else
                {
                    file = download.FilePath;
                    seconds = download.Seconds;
                }
                if (NetworkManager.Singleton.IsServer)
                {
                    PlayerReady(NetworkManager.ServerClientId, seconds);
                    return;
                }
                using var message = new FastBufferWriter(64, Allocator.Temp);
                message.WriteValueSafe(Ready);
                message.WriteValueSafe(forRound);
                message.WriteValueSafe(seconds);
                Send(NetworkManager.ServerClientId, message);
            });
        }

        private void Update()
        {
            NetworkManager network = NetworkManager.Singleton;
            if (network == null || !network.IsListening || StartOfRound.Instance == null)
            {
                if (inLobby)
                {
                    Left();
                }
                return;
            }
            if (network.ShutdownInProgress)
            {
                return;
            }

            if (tuned && television != null && television.wasTvOnLastFrame)
            {
                Refresh(television);
            }
            else
            {
                showing = Showing.Nothing;
                opened = 0;
            }

            if (Time.unscaledTime < nextTick)
            {
                return;
            }
            nextTick = Time.unscaledTime + TickEvery;

            if (!synced && asksLeft > 0 && Time.unscaledTime >= nextAsk)
            {
                asksLeft--;
                nextAsk = Time.unscaledTime + 5f;
                SendKind(Ask);
            }
            if (network.IsServer)
            {
                HostTick(network);
            }
            if (tuned && television == null)
            {
                television = FindObjectOfType<TVScript>();
            }
            if (leaving && Time.unscaledTime >= leaveUntil)
            {
                leaving = false;
                ShowRotation();
            }
        }

        // Without its Channel setting, the Television mod would go a video too far, and it doesn't need the help.
        private void ShowRotation()
        {
            if (television != null && television.wasTvOnLastFrame && TelevisionMod.PlaysAsChannel())
            {
                TelevisionMod.PlayRotation(television);
            }
        }

        private void Left()
        {
            inLobby = false;
            leaving = false;
            tuned = false;
            videoId = "";
            file = null;
            downloader.DropAll();
        }

        // Puts on the TV whatever belongs there right now. Runs every frame the channel is on.
        private void Refresh(TVScript tv)
        {
            VideoPlayer video = tv.video;
            double at = Now - startsAt;
            if (videoId == "" || failed || (file != null && startsAt >= 0 && at >= seconds))
            {
                ShowCard(tv, downloading: false);
                return;
            }
            // Still downloading here, or waiting for the others to finish.
            if (file == null || startsAt < 0 || at < -OpenAhead)
            {
                ShowCard(tv, downloading: true);
                return;
            }

            switch (showing)
            {
                case Showing.Opening:
                    if (at < 0)
                    {
                        Card.DrawDownloading(video.targetTexture);
                    }
                    if (video.isPrepared)
                    {
                        if (at >= 0)
                        {
                            if (at > 0.5)
                            {
                                video.time = at;
                            }
                            video.Play();
                            showing = Showing.Video;
                            nextCheck = Time.unscaledTime + 3f;
                        }
                    }
                    else if (Time.unscaledTime > nextCheck)
                    {
                        showing = Showing.Nothing;
                    }
                    break;

                case Showing.Video:
                    if (Time.unscaledTime < nextCheck)
                    {
                        break;
                    }
                    if (!video.isPlaying)
                    {
                        showing = Showing.Nothing;
                        break;
                    }
                    opened = 0;
                    if (Math.Abs(video.time - at) > AllowedDrift)
                    {
                        video.time = at;
                        nextCheck = Time.unscaledTime + 3f;
                    }
                    break;

                default:
                    // Not worth opening for the last moments. This is also where a video that just ended comes out.
                    if (seconds - at > 2)
                    {
                        Open(tv);
                    }
                    else
                    {
                        ShowCard(tv, downloading: false);
                    }
                    break;
            }
        }

        private void Open(TVScript tv)
        {
            if (++opened > OpenTries)
            {
                Plugin.Log.LogError($"The TV couldn't open {file}");
                Warn("The TV couldn't open the video.");
                file = null;
                failed = true;
                ShowCard(tv, downloading: false);
                return;
            }
            Clear(tv);
            VideoPlayer video = tv.video;
            // Sound before the file. The other way round, Unity plays the picture without it.
            video.audioOutputMode = VideoAudioOutputMode.AudioSource;
            video.controlledAudioTrackCount = 1;
            video.EnableAudioTrack(0, true);
            video.SetTargetAudioSource(0, tv.tvSFX);
            video.source = VideoSource.Url;
            video.url = new Uri(file).AbsoluteUri;
            video.isLooping = false;
            video.Prepare();
            showing = Showing.Opening;
            nextCheck = Time.unscaledTime + OpenTimeout;
        }

        private void ShowCard(TVScript tv, bool downloading)
        {
            if (showing != Showing.Card)
            {
                Clear(tv);
                showing = Showing.Card;
            }
            // Drawn again every time, for the dots and in case a last frame of the video lands on top of it.
            if (downloading)
            {
                Card.DrawDownloading(tv.video.targetTexture);
            }
            else
            {
                Card.DrawInstructions(tv.video.targetTexture);
            }
        }

        private static void Clear(TVScript tv)
        {
            tv.video.Stop();
            // Only when a clip is playing, or the click of the TV's switch gets cut off.
            if (tv.tvSFX.clip != null)
            {
                tv.tvSFX.Stop();
                tv.tvSFX.clip = null;
            }
            tv.SetTVScreenMaterial(true);
            TelevisionMod.Hover(tv, "YouTube");
        }

        private static void Warn(string text)
        {
            if (HUDManager.Instance != null)
            {
                HUDManager.Instance.DisplayTip("YouTube", text, true);
            }
        }

        // ---- Network ----

        private void Received(ulong sender, FastBufferReader message)
        {
            bool host = NetworkManager.Singleton.IsServer;
            message.ReadValueSafe(out byte kind);
            if (kind == State)
            {
                if (!host && sender == NetworkManager.ServerClientId)
                {
                    message.ReadValueSafe(out bool nowTuned);
                    message.ReadValueSafe(out int nowRound);
                    message.ReadValueSafe(out double nowStartsAt);
                    message.ReadValueSafe(out string nowId);
                    Follow(nowTuned, nowRound, nowStartsAt, VideoId.IsValid(nowId) ? nowId : "");
                }
                return;
            }
            if (!host)
            {
                return;
            }
            switch (kind)
            {
                case Ask:
                    players.Add(sender);
                    SendState(sender);
                    break;

                case Switch:
                    Tune();
                    SendStateToAll();
                    break;

                case Request:
                    message.ReadValueSafe(out string id);
                    // It ends up on yt-dlp's command line, so nothing but a real ID gets through.
                    if (VideoId.IsValid(id))
                    {
                        StartVideo(id);
                    }
                    break;

                case Ready:
                    message.ReadValueSafe(out int forRound);
                    message.ReadValueSafe(out double length);
                    if (forRound == round)
                    {
                        PlayerReady(sender, length);
                    }
                    break;
            }
        }

        private void Follow(bool nowTuned, int nowRound, double nowStartsAt, string nowId)
        {
            synced = true;
            if (tuned && !nowTuned)
            {
                // The Television mod's message normally comes right after this. If it came before, it was held back.
                leaving = true;
                leaveUntil = Time.unscaledTime + 1f;
            }
            else if (nowTuned)
            {
                leaving = false;
            }
            tuned = nowTuned;
            startsAt = nowStartsAt;
            if (nowRound != round || nowId != videoId)
            {
                round = nowRound;
                videoId = nowId;
                LoadVideo();
            }
        }

        private void SendStateToAll()
        {
            foreach (ulong client in NetworkManager.Singleton.ConnectedClientsIds)
            {
                if (client != NetworkManager.ServerClientId)
                {
                    SendState(client);
                }
            }
        }

        private void SendState(ulong to)
        {
            using var message = new FastBufferWriter(128, Allocator.Temp);
            message.WriteValueSafe(State);
            message.WriteValueSafe(tuned);
            message.WriteValueSafe(round);
            message.WriteValueSafe(startsAt);
            message.WriteValueSafe(videoId);
            Send(to, message);
        }

        private static void SendKind(byte kind)
        {
            using var message = new FastBufferWriter(16, Allocator.Temp);
            message.WriteValueSafe(kind);
            Send(NetworkManager.ServerClientId, message);
        }

        // The same delivery the Television mod uses, so its messages and ours arrive in the order they were sent.
        private static void Send(ulong to, FastBufferWriter message) =>
            NetworkManager.Singleton.CustomMessagingManager.SendNamedMessage(
                Message, to, message, NetworkDelivery.ReliableFragmentedSequenced);
    }
}
