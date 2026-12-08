# Phrawgs TV YouTube Loader

Source of the Lethal Company mod. What players see on Thunderstore is in `package/`.

## Building it

1. Install the [.NET SDK](https://dotnet.microsoft.com/download) (8 or newer).
2. If you want a logo on the channel, put it next to `YouTubeChannel.csproj` as `logo.png`.
3. Run `build.bat`. It makes `dist/Phrawgs_TV_YouTube_Loader.zip`, which you can import in r2modman or upload to Thunderstore.

## Releasing an update

Raise the version in three places: `YouTubeChannel.csproj`, `src/Plugin.cs` and `package/manifest.json`. Then add it to
`package/CHANGELOG.md` and build.
