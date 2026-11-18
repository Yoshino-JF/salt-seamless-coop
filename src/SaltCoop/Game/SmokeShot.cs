using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;
using ProjectTower;

namespace SaltCoop.Game
{
    /// <summary>
    /// Saves what the game actually rendered, read from the back buffer, for unattended visual checks. Screen capture cannot
    /// see this window reliably. A smoke script requests a shot by creating "shot-NAME.request" in the profile's log folder.
    /// </summary>
    internal static class SmokeShot
    {
        private const double PollSeconds = 0.25;
        private static double _nextPoll;

        public static void OnDraw(double now)
        {
            if (now < _nextPoll) return;
            _nextPoll = now + PollSeconds;

            var dir = CoopRuntime.Profile.LogDir;
            foreach (var request in Directory.GetFiles(dir, "shot-*.request"))
            {
                var output = Path.ChangeExtension(request, ".png");
                try
                {
                    Save(output);
                    CoopRuntime.Log.Event("shot_saved", new { path = output });
                }
                catch (Exception e)
                {
                    CoopRuntime.Log.Event("shot_failed", new { message = e.ToString() });
                }
                File.Delete(request);
            }
        }

        private static void Save(string path)
        {
            var device = Game1.game.GraphicsDevice;
            var w = device.PresentationParameters.BackBufferWidth;
            var h = device.PresentationParameters.BackBufferHeight;
            var pixels = new int[w * h];
            device.GetBackBufferData(pixels);

            // RGBA in memory to the BGRA that GDI+ expects, with alpha forced opaque.
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                pixels[i] = unchecked((int)0xFF000000) | ((c & 0xFF) << 16) | (c & 0xFF00) | ((c >> 16) & 0xFF);
            }

            using (var bitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                var data = bitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                Marshal.Copy(pixels, 0, data.Scan0, pixels.Length);
                bitmap.UnlockBits(data);
                bitmap.Save(path, ImageFormat.Png);
            }
        }
    }
}
