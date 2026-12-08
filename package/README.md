# Phrawgs TV YouTube Loader

Adds a YouTube channel to the ship's television. Type a video link in the terminal and the whole crew watches it in sync.

Everyone in the lobby needs the mod. It runs on top of Mortar's
[Television](https://thunderstore.io/c/lethal-company/p/Mortar/Television/), so your video packs still work.

This is an unofficial fan mod. It isn't made or endorsed by YouTube or Google.

## How to use it

1. Buy the Television and turn it on.
2. Look at it and press **Q** until you reach YouTube. It comes after the last video in the rotation.
3. Type one of these in the terminal:

| Command | What it does |
| --- | --- |
| `yt VIDEOURL/ID` | Plays the video and switches the TV to YouTube |
| `yt` | Only switches the TV to YouTube |

The channel says "Downloading video..." until everyone has it, or until 20 seconds after the first player has.

## What it downloads

YouTube no longer offers most videos in a form the game can play, so this mod downloads two programs from GitHub and runs
them on your PC:

- [yt-dlp](https://github.com/yt-dlp/yt-dlp), which gets the video. The mod replaces it with the newest version once a day.
- [ffmpeg](https://github.com/ffbinaries/ffbinaries-prebuilt), which joins the picture and the sound.

Together they're about 70 MB. They go in `BepInEx/cache/YouTubeChannel` the first time you start the game. If you uninstall
the mod, delete that folder too.

Every player downloads their own copy of each video to the same place. It's deleted when another video replaces it, or when
you leave the lobby or quit. Anything still in use at that moment is deleted the next time you start the game.

## Settings

In `BepInEx/config/youtubechannel.lethalcompany.cfg`:

| Setting | Default | What it does |
| --- | --- | --- |
| `Switch on play` | on | Playing a video switches the TV to YouTube. The host's setting counts. |
| `Max minutes` | 60 | The longest video you'll download. |

To put your own picture above the instructions on the channel, save it as `logo.png` next to `TVYoutubeLoader.dll`.

## Known issues

- Anyone in the lobby can play a video, and everyone else's PC downloads it.
- Live streams don't work, and neither do videos you have to sign in for.
- YouTube sometimes breaks yt-dlp until its next update. If every video fails, put
  [deno.exe](https://github.com/denoland/deno/releases) in `BepInEx/cache/YouTubeChannel`.
- Don't use it with other mods that take over the TV, such as TVLoader or BestestTelevisionMod.
- It's made for Television 0.1.0. If a newer version isn't supported, the channel turns itself off and the log says why.
