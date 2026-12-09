using System;
using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    public sealed class AchievementArtConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is ImageSource image)
            {
                return image;
            }

            var source = (value as string)?.Trim();
            if (string.IsNullOrEmpty(source))
            {
                return null;
            }

            // Playnite Achievements encodes image transforms and cache tokens in its theme strings.
            bool gray = false;
            bool refresh = false;
            while (true)
            {
                if (source.StartsWith("gray:", StringComparison.OrdinalIgnoreCase))
                {
                    gray = true;
                    source = source.Substring(5);
                }
                else if (source.StartsWith("cachebust|", StringComparison.OrdinalIgnoreCase))
                {
                    int pathStart = source.IndexOf('|', 10) + 1;
                    if (pathStart == 0 || pathStart == source.Length)
                    {
                        return null;
                    }

                    refresh = true;
                    source = source.Substring(pathStart);
                }
                else
                {
                    break;
                }
            }

            if (!Uri.TryCreate(source, UriKind.Absolute, out Uri uri) ||
                (uri.Scheme != "pack" && !uri.IsFile && uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                return null;
            }

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = uri;
                bitmap.DecodePixelWidth = 96;
                if (uri.IsFile)
                {
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                }
                if (refresh)
                {
                    bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                }
                bitmap.EndInit();
                if (gray && !bitmap.IsDownloading)
                {
                    return new FormatConvertedBitmap(bitmap, PixelFormats.Gray32Float, null, 0);
                }

                return bitmap;
            }
            catch (Exception error) when (error is IOException || error is FormatException ||
                error is InvalidOperationException || error is NotSupportedException ||
                error is ArgumentException || error is UnauthorizedAccessException)
            {
                return null;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
