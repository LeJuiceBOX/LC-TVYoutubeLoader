using System;
using System.IO;
using UnityEngine;

namespace YouTubeChannel
{
    /// <summary>
    /// The picture on the channel while no video is playing: the logo, with the instructions or "Downloading video..."
    /// under it.
    /// </summary>
    internal static class Card
    {
        // Where the logo goes on the 1280x720 card. Unity measures from the bottom left.
        private static readonly RectInt logoBox = new RectInt(290, 330, 700, 300);

        private const float SecondsPerDot = 0.5f;

        private static Texture2D instructions;
        // With one, two and three dots.
        private static readonly Texture2D[] downloading = new Texture2D[3];

        public static void Build(string logoFile)
        {
            Texture2D logo = LoadLogo(logoFile);
            instructions = Load(Resource("screen.png"));
            DrawLogo(logo, instructions);
            UnityEngine.Object.Destroy(logo);

            // The same logo on the others, copied instead of drawn again.
            Color[] drawn = instructions.GetPixels(logoBox.x, logoBox.y, logoBox.width, logoBox.height);
            for (int i = 0; i < downloading.Length; i++)
            {
                Texture2D frame = Load(Resource($"downloading{i + 1}.png"));
                frame.SetPixels(logoBox.x, logoBox.y, logoBox.width, logoBox.height, drawn);
                frame.Apply(true, true);
                downloading[i] = frame;
            }
            instructions.Apply(true, true);
        }

        public static void DrawInstructions(RenderTexture screen) => Draw(instructions, screen);

        public static void DrawDownloading(RenderTexture screen) =>
            Draw(downloading[(int)(Time.unscaledTime / SecondsPerDot) % downloading.Length], screen);

        private static void Draw(Texture2D picture, RenderTexture screen)
        {
            if (screen == null || picture == null)
            {
                return;
            }
            RenderTexture active = RenderTexture.active;
            Graphics.Blit(picture, screen);
            RenderTexture.active = active;
        }

        private static Texture2D LoadLogo(string file)
        {
            try
            {
                if (File.Exists(file))
                {
                    return Load(File.ReadAllBytes(file));
                }
                Plugin.Log.LogWarning($"There's no {file}, so the channel shows a placeholder");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't read {file}: {e.Message}");
            }
            return Load(Resource("placeholder.png"));
        }

        // As big as fits in the box, in the middle of it.
        private static void DrawLogo(Texture2D logo, Texture2D card)
        {
            float scale = Mathf.Min((float)logoBox.width / logo.width, (float)logoBox.height / logo.height);
            int width = Mathf.Max(1, Mathf.RoundToInt(logo.width * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(logo.height * scale));
            int left = logoBox.x + (logoBox.width - width) / 2;
            int bottom = logoBox.y + (logoBox.height - height) / 2;
            // A smaller copy of a big logo, or shrinking it leaves jagged edges.
            int mip = Mathf.Clamp(Mathf.FloorToInt(Mathf.Log(1f / scale, 2f)), 0, logo.mipmapCount - 1);

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    Color over = logo.GetPixelBilinear((x + 0.5f) / width, (y + 0.5f) / height, mip);
                    Color under = card.GetPixel(left + x, bottom + y);
                    Color mixed = Color.Lerp(under, over, over.a);
                    mixed.a = 1f;
                    card.SetPixel(left + x, bottom + y, mixed);
                }
            }
        }

        private static Texture2D Load(byte[] image)
        {
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
            if (!texture.LoadImage(image))
            {
                throw new InvalidDataException("it isn't a PNG or JPG");
            }
            texture.hideFlags = HideFlags.HideAndDontSave;
            return texture;
        }

        private static byte[] Resource(string name)
        {
            using (Stream stream = typeof(Card).Assembly.GetManifestResourceStream(name))
            using (var bytes = new MemoryStream())
            {
                stream.CopyTo(bytes);
                return bytes.ToArray();
            }
        }
    }
}
