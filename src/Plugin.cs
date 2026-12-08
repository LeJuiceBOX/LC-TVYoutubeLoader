using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace YouTubeChannel
{
    [BepInPlugin(Id, "Phrawgs TV YouTube Loader", "1.0.0")]
    [BepInDependency(TelevisionMod.Id)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Id = "youtubechannel.lethalcompany";

        internal static ManualLogSource Log;
        internal static ConfigEntry<bool> SwitchOnPlay;
        internal static ConfigEntry<int> MaxMinutes;

        private void Awake()
        {
            Log = Logger;
            SwitchOnPlay = Config.Bind("YouTube", "Switch on play", true,
                "Switch the TV to the YouTube channel when someone plays a video. The host's setting counts.");
            MaxMinutes = Config.Bind("YouTube", "Max minutes", 60,
                "The longest video you'll download. Every player downloads their own copy.");

            if (!TelevisionMod.Find(out string missing))
            {
                Log.LogError($"This version of the Television mod isn't supported (no {missing}), so there's no YouTube channel.");
                return;
            }

            Card.Build(Path.Combine(Path.GetDirectoryName(Info.Location), "logo.png"));

            // On its own hidden object, because the game can destroy the one BepInEx puts plugins on.
            var holder = new GameObject("YouTubeChannel");
            DontDestroyOnLoad(holder);
            holder.hideFlags = HideFlags.HideAndDontSave;
            Downloader downloader = holder.AddComponent<Downloader>();
            // Not in the plugins folder: the Television mod watches that and would add the videos to its own rotation.
            downloader.Setup(Path.Combine(Paths.CachePath, "YouTubeChannel"));
            holder.AddComponent<Channel>().Setup(downloader);

            var harmony = new Harmony(Id);
            harmony.PatchAll(typeof(Plugin).Assembly);
            harmony.Patch(TelevisionMod.Play,
                prefix: new HarmonyMethod(typeof(TelevisionPatches), nameof(TelevisionPatches.BeforePlay)));
            harmony.Patch(TelevisionMod.SkipAhead,
                prefix: new HarmonyMethod(typeof(TelevisionPatches), nameof(TelevisionPatches.BeforeSkipAhead)));

            // Without any video packs the Television mod leaves the TV alone. This makes it run the game's own clips
            // as its rotation, so there's something for the YouTube channel to sit next to.
            TelevisionMod.TakeOver();
            Log.LogInfo("YouTube channel ready");
        }
    }
}
