using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ReliquaryCobblestone.PostCardRenderer;

namespace ReliquaryCobblestone
{
    internal static class LibraryMediaTemplate
    {
        public static readonly string[] Names = { "Cobblestone", "Ember Brass" };

        public static string Describe(IPlayniteAPI api, Game game) =>
            string.Join(Environment.NewLine, new[] { game.Name }.Concat(MetadataLines(api, game)));

        internal static IEnumerable<string> MetadataLines(IPlayniteAPI api, Game game) =>
            new[]
            {
                Line("Platforms", game.PlatformIds?.Select(id => api.Database.Platforms?[id]?.Name).ToArray()),
                Line("Genres", game.GenreIds?.Select(id => api.Database.Genres?[id]?.Name).ToArray()),
                Line("Developers", game.DeveloperIds?.Select(id => api.Database.Companies?[id]?.Name).ToArray()),
                Line("Publishers", game.PublisherIds?.Select(id => api.Database.Companies?[id]?.Name).ToArray()),
                Line("Released", new[] { game.ReleaseDate?.ToString() })
            }.Where(line => line != null);

        private static string Line(string caption, string[] values)
        {
            var value = string.Join(", ", (values ?? Array.Empty<string>()).Where(name => !string.IsNullOrWhiteSpace(name)).Distinct());
            return value.Length == 0 ? null : caption + " · " + value;
        }

        internal static Size Dimensions(LibraryField field) => field == LibraryField.Cover ? new Size(640, 960) :
            field == LibraryField.Icon ? new Size(256, 256) : new Size(1280, 720);

        public static BitmapSource Draw(Game game, LibraryField field, int template, string library, BitmapSource art)
        {
            var size = Dimensions(field);
            var width = (int)size.Width;
            var height = (int)size.Height;
            var baseColor = template == 0 ? Color.FromRgb(42, 62, 77) : Color.FromRgb(87, 52, 41);
            var plate = new SolidColorBrush(baseColor);
            var shade = new SolidColorBrush(Color.FromRgb(16, 19, 24));
            var brass = new SolidColorBrush(Color.FromRgb(226, 186, 113));
            var ivory = new SolidColorBrush(Color.FromRgb(251, 236, 208));
            var stone = Find("ReliquaryStoneBrush") as Brush ?? shade;
            var grain = Find("ReliquarySlateGrainBrush") as Brush ?? Brushes.Transparent;
            var font = Find("ReliquaryActionFont") as FontFamily ?? new FontFamily("Consolas");
            var pixel = new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var title = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            var output = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(output, BitmapScalingMode.HighQuality);
            using (var drawing = output.RenderOpen())
            {
                Fill(drawing, shade, new Rect(0, 0, width, height));
                Fill(drawing, stone, new Rect(0, 0, width, height));
                var margin = field == LibraryField.Icon ? 12 : 22;
                var outer = new Rect(margin, margin, width - margin * 2, height - margin * 2);
                Frame(drawing, outer, plate);
                outer.Inflate(-12, -12);
                drawing.PushClip(new RectangleGeometry(outer));
                if (art != null)
                {
                    var scale = Math.Max(outer.Width / art.PixelWidth, outer.Height / art.PixelHeight);
                    var w = art.PixelWidth * scale;
                    var h = art.PixelHeight * scale;
                    drawing.DrawImage(art, new Rect(outer.X + (outer.Width - w) / 2, outer.Y + (outer.Height - h) / 2, w, h));
                    Fill(drawing, new LinearGradientBrush(Color.FromArgb(40, 0, 0, 0), Color.FromArgb(235, 10, 13, 17), 90), outer);
                }
                else
                {
                    Fill(drawing, new LinearGradientBrush(baseColor, shade.Color, 66), outer);
                    Fill(drawing, grain, outer);
                    var center = new Point(outer.X + outer.Width / 2, outer.Y + outer.Height * .38);
                    var radius = Math.Min(outer.Width, outer.Height) * .25;
                    var crest = Geometry.Parse("M0,-10 H3 V-8 H6 V-5 H8 V-2 H10 V2 H8 V6 H5 V8 H2 V10 H-2 V8 H-5 V6 H-8 V2 H-10 V-2 H-8 V-5 H-6 V-8 H-3 V-10 Z");
                    drawing.PushTransform(new TranslateTransform(center.X, center.Y));
                    drawing.PushTransform(new ScaleTransform(radius / 10, radius / 10));
                    drawing.DrawGeometry(shade, new Pen(brass, .28), crest);
                    drawing.Pop();
                    drawing.Pop();
                    if (field != LibraryField.Icon)
                        Text(drawing, Initials(game.Name), pixel, brass, radius * .85,
                            new Rect(center.X - radius, center.Y - radius, radius * 2, radius * 2), TextAlignment.Center);
                }

                if (field == LibraryField.Icon)
                {
                    var box = new Rect(outer.X + 6, outer.Y + outer.Height * .27, outer.Width - 12, outer.Height * .59);
                    Text(drawing, Initials(game.Name), pixel, ivory, 76, box, TextAlignment.Center);
                }
                else
                {
                    var strip = new Rect(outer.X, outer.Bottom - 190, outer.Width, 190);
                    Fill(drawing, shade, strip);
                    Fill(drawing, grain, strip);
                    Fill(drawing, brass, new Rect(strip.X + 16, strip.Y + 9, strip.Width - 32, 2));
                    Text(drawing, game.Name, title, ivory, field == LibraryField.Cover ? 44 : 59,
                        new Rect(strip.X + 18, strip.Y + 19, strip.Width - 36, 107), TextAlignment.Center);
                    Text(drawing, library, pixel, brass, 24,
                        new Rect(strip.X + 18, strip.Y + 128, strip.Width - 36, 43), TextAlignment.Center);
                }
                drawing.Pop();
            }

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(output);
            bitmap.Freeze();
            return bitmap;
        }

        private static object Find(string key) => Application.Current?.TryFindResource(key);

        private static string Initials(string name)
        {
            var words = (name ?? "").Split(new[] { ' ', '-', ':' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(word => new System.Globalization.StringInfo(word)).Take(2).ToArray();
            return words.Length == 0 ? "?" : string.Concat(words.Select(word => word.SubstringByTextElements(0, 1))).ToUpperInvariant();
        }
    }
}
