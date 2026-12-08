using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using Unity.Netcode;

namespace YouTubeChannel
{
    /// <summary>
    /// Mortar's Television mod has no API, so this reaches its private members by name. Written against 0.1.0.
    /// </summary>
    internal static class TelevisionMod
    {
        public const string Id = "tech.rethunk.mortar.Television";

        public static MethodInfo Play { get; private set; }
        public static MethodInfo SkipAhead { get; private set; }

        private static MethodInfo takeOver, schedule, hover;
        private static FieldInfo offset, lengths, channel, nextShow;

        public static bool Find(out string missing)
        {
            Type plugin = Chainloader.PluginInfos[Id].Instance.GetType();
            var lost = new List<string>();

            MethodInfo Method(string name, params Type[] parameters)
            {
                MethodInfo method = AccessTools.DeclaredMethod(plugin, name, parameters);
                if (method == null)
                {
                    lost.Add(name);
                }
                return method;
            }

            FieldInfo Field(string name)
            {
                FieldInfo field = AccessTools.DeclaredField(plugin, name);
                if (field == null)
                {
                    lost.Add(name);
                }
                return field;
            }

            Play = Method("Play", typeof(TVScript));
            SkipAhead = Method("SkipAhead", typeof(TVScript));
            takeOver = Method("TakeOver");
            schedule = Method("Schedule", typeof(TVScript));
            hover = Method("Hover", typeof(TVScript), typeof(string));
            offset = Field("offset");
            lengths = Field("lengths");
            channel = Field("channel");
            nextShow = Field("nextShow");

            missing = string.Join(", ", lost);
            return lost.Count == 0;
        }

        /// <summary>What it adds to the server's clock to get its place in the rotation.</summary>
        public static double Offset
        {
            get => (double)offset.GetValue(null);
            set => offset.SetValue(null, value);
        }

        public static void TakeOver() => takeOver.Invoke(null, null);

        public static void PlayRotation(TVScript tv) => Play.Invoke(null, new object[] { tv });

        /// <summary>Shows the name under "Next channel : [Q]" when you look at the TV.</summary>
        public static void Hover(TVScript tv, string name) => hover.Invoke(null, new object[] { tv, name });

        /// <summary>Whether the next press of Q would wrap around to the first show. Only right on the host.</summary>
        public static bool OnLastShow(TVScript tv)
        {
            // Its lengths are null until it has measured its videos, and it has no rotation before that.
            IList shows = lengths.GetValue(null) == null ? null : (IList)schedule.Invoke(null, new object[] { tv });
            if (shows == null || shows.Count == 0)
            {
                return true;
            }

            if (!PlaysAsChannel())
            {
                var next = (Dictionary<TVScript, int>)nextShow.GetValue(null);
                return next.TryGetValue(tv, out int upcoming) && upcoming % shows.Count == 0;
            }

            PropertyInfo length = shows[0].GetType().GetProperty("Length");
            double total = 0;
            foreach (object show in shows)
            {
                total += (double)length.GetValue(show);
            }
            double at = (NetworkManager.Singleton.ServerTime.Time + Offset) % total;
            for (int i = 0; i < shows.Count - 1; i++)
            {
                double seconds = (double)length.GetValue(shows[i]);
                if (at < seconds)
                {
                    return false;
                }
                at -= seconds;
            }
            return true;
        }

        /// <summary>Its "Channel" setting, which it wraps in a ConfigSync entry.</summary>
        public static bool PlaysAsChannel()
        {
            object entry = channel.GetValue(null);
            return (bool)entry.GetType().GetProperty("Value").GetValue(entry);
        }
    }

    internal static class TelevisionPatches
    {
        // Everything the Television mod puts on the screen goes through Play. On the YouTube channel, it's our turn.
        public static bool BeforePlay(TVScript __0) => Channel.Instance.OnPlay(__0);

        // The host's answer to anyone pressing Q on the TV.
        public static bool BeforeSkipAhead(TVScript __0) => Channel.Instance.OnSkip(__0);
    }
}
