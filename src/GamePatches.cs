using System;
using HarmonyLib;
using UnityEngine;

namespace YouTubeChannel
{
    [HarmonyPatch(typeof(StartOfRound), "Start")]
    internal static class ShipPatch
    {
        [HarmonyPostfix]
        private static void Loaded() => Channel.Instance.Joined();
    }

    // The terminal normally cuts you off before a whole link fits.
    [HarmonyPatch(typeof(Terminal), "TextChanged")]
    internal static class TerminalLengthPatch
    {
        private const int MaxCharacters = 200;

        [HarmonyPrefix]
        private static void AllowLinks(Terminal __instance)
        {
            TerminalNode page = __instance.currentNode;
            if (page != null && page.maxCharactersToType < MaxCharacters)
            {
                page.maxCharactersToType = MaxCharacters;
            }
        }
    }

    // Lists the command on the game's "other" page and in its list of words. That's also where terminal mods look for
    // commands to show in their own help and complete with Tab.
    [HarmonyPatch(typeof(Terminal), "Start")]
    internal static class TerminalListPatch
    {
        private const string Entry = ">YT {VIDEOURL/ID}\nTo play a YouTube video on the television.\n\n";

        [HarmonyPostfix]
        private static void AddCommand(Terminal __instance)
        {
            // The game can keep both of these from one lobby to the next, so check that they're not there yet.
            TerminalKeyword[] words = __instance.terminalNodes.allKeywords;
            TerminalKeyword other = Find(words, "other");
            if (other != null && other.specialKeywordResult != null)
            {
                TerminalNode page = other.specialKeywordResult;
                string text = page.displayText ?? "";
                if (!text.Contains(Entry))
                {
                    page.displayText = text.TrimEnd() + "\n\n" + Entry;
                }
            }

            if (Find(words, "yt") != null)
            {
                return;
            }
            TerminalKeyword yt = ScriptableObject.CreateInstance<TerminalKeyword>();
            yt.name = "YtKeyword";
            yt.hideFlags = HideFlags.HideAndDontSave;
            yt.word = "yt";
            yt.compatibleNouns = new CompatibleNoun[0];
            // Only shown for a misspelling that the game takes for yt. The command itself is handled below.
            yt.specialKeywordResult = TerminalCommandPatch.Page("Type: yt VIDEOURL/ID");
            yt.specialKeywordResult.hideFlags = HideFlags.HideAndDontSave;

            Array.Resize(ref words, words.Length + 1);
            words[words.Length - 1] = yt;
            __instance.terminalNodes.allKeywords = words;
        }

        private static TerminalKeyword Find(TerminalKeyword[] words, string name) =>
            Array.Find(words, word => word != null && word.word == name);
    }

    // Before the game's own parser, which drops punctuation and capitals and would ruin any link or ID.
    [HarmonyPatch(typeof(Terminal), "ParsePlayerSentence")]
    internal static class TerminalCommandPatch
    {
        [HarmonyPrefix]
        [HarmonyPriority(Priority.First)]
        private static bool Parse(Terminal __instance, int ___textAdded, ref TerminalNode __result)
        {
            string screen = __instance.screenText.text;
            if (___textAdded <= 0 || ___textAdded > screen.Length)
            {
                return true;
            }

            // The TV shows the command in backticks, so don't mind someone typing those too.
            string typed = screen.Substring(screen.Length - ___textAdded).Trim().Trim('`').Trim();
            string[] words = typed.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || !words[0].Equals("yt", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            __result = Page(Answer(words.Length > 1 ? words[1].Trim() : ""));
            return false;
        }

        internal static TerminalNode Page(string text)
        {
            TerminalNode page = ScriptableObject.CreateInstance<TerminalNode>();
            page.clearPreviousText = true;
            page.maxCharactersToType = 200;
            page.terminalEvent = "";
            page.terminalOptions = new CompatibleNoun[0];
            page.displayText = text + "\n\n";
            return page;
        }

        private static string Answer(string video)
        {
            TVScript tv = UnityEngine.Object.FindObjectOfType<TVScript>();
            if (tv == null)
            {
                return "There's no television on the ship.";
            }
            if (!Channel.Instance.Connected)
            {
                return "The host doesn't have the Phrawgs TV YouTube Loader mod.";
            }

            string off = tv.tvOn ? "" : "\n\nThe television is off.";
            if (video == "")
            {
                Channel.Instance.TuneIn();
                return "Switched the television to YouTube." + off;
            }
            if (!VideoId.TryRead(video, out string id))
            {
                return "That's not a YouTube link or video ID.\n\nType: yt VIDEOURL/ID";
            }
            Channel.Instance.PlayVideo(id);
            return "Loading video " + id + ".\n\nIt starts once everyone has it." + off;
        }
    }
}
