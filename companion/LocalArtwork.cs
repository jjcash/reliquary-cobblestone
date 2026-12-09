using Playnite.SDK;
using System;
using System.IO;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal static class LocalArtwork
    {
        public static BitmapImage Read(IPlayniteAPI api, string path, int decodeWidth, bool allowNetworkShare = false, bool fitLongestEdge = false)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }

            try
            {
                if (!Uri.TryCreate(path, UriKind.Absolute, out var uri))
                {
                    uri = new Uri(api.Database.GetFullFilePath(path), UriKind.Absolute);
                }

                if (!uri.IsFile || (!allowNetworkShare && uri.IsUnc) || !File.Exists(uri.LocalPath))
                {
                    return null;
                }

                if (fitLongestEdge && decodeWidth > 0)
                {
                    using (var header = File.OpenRead(uri.LocalPath))
                    {
                        var frame = BitmapDecoder.Create(header, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                        var scale = Math.Min(1, (double)decodeWidth / Math.Max(frame.PixelWidth, frame.PixelHeight));
                        decodeWidth = Math.Max(1, (int)Math.Floor(frame.PixelWidth * scale));
                    }
                }
                using (var file = File.OpenRead(uri.LocalPath))
                {
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = file;
                    bitmap.DecodePixelWidth = decodeWidth;
                    bitmap.EndInit();
                    bitmap.Freeze();
                    return bitmap;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is ArgumentException || error is FormatException ||
                                          error is NotSupportedException || error is InvalidOperationException)
            {
                return null;
            }
        }
    }
}
