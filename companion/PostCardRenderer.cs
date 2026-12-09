using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal enum PostTemplate { Favorites, Rating, Completion, Collage, Recap }
    internal enum PostArtwork { Cover, Icon, Background, None }

    internal sealed class PostCard
    {
        public PostTemplate Template { get; set; }
        public Game[] Games { get; set; }
        public int? Score { get; set; }
        public string Status { get; set; }
        public DateTime? CompletionDate { get; set; }
        public ulong? Playtime { get; set; }
        public bool AtCompletion { get; set; }
        public PostArtwork Artwork { get; set; }
        public bool IncludeTitles { get; set; } = true;
        public bool Portrait { get; set; }
        public PostRecap Recap { get; set; }

        public string Title => Template == PostTemplate.Favorites ? "Favorite Games" :
            Template == PostTemplate.Collage ? "Game Collage" :
            Template == PostTemplate.Recap ? Recap.Title :
            Template == PostTemplate.Rating ? "Personal Rating" : "Game Completed";
        public string TimeCaption => AtCompletion ? "Playtime at completion" : "Total playtime";

        public string Caption()
        {
            if (Template == PostTemplate.Recap) return Recap.Caption();
            if (Template == PostTemplate.Favorites || Template == PostTemplate.Collage)
            {
                return Title + Environment.NewLine + string.Join(Environment.NewLine, Games.Select(game => "• " + game.Name));
            }

            var text = Games[0].Name;
            if (!string.IsNullOrWhiteSpace(Status)) text += " · " + Status;
            if (Score.HasValue) text += " · " + Score + "/100";
            if (CompletionDate.HasValue) text += Environment.NewLine + CompletionDate.Value.ToString("D", CultureInfo.CurrentCulture);
            if (Playtime.HasValue) text += Environment.NewLine + TimeCaption + " · " + JournalUi.Duration(Playtime.Value);
            return text;
        }
    }

    internal sealed partial class PostCardRenderer
    {
        private const int Size = 1080;
        private static readonly Brush Well = Paint(24, 28, 33);
        private static readonly Brush Plate = Paint(42, 48, 54);
        private static readonly Brush Ivory = Paint(249, 238, 217);
        private static readonly Brush Muted = Paint(192, 199, 200);
        private static readonly Brush Brass = Paint(207, 169, 100);
        private static readonly Brush DarkBrass = Paint(108, 80, 46);
        private static readonly Brush Shadow = Paint(12, 14, 16);
        private readonly IPlayniteAPI api;
        private readonly Brush stone;
        private readonly Brush grain;
        private readonly Typeface title;
        private readonly Typeface body = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        public PostCardRenderer(IPlayniteAPI api)
        {
            this.api = api;
            stone = Application.Current?.TryFindResource("ReliquaryStoneBrush") as Brush ?? Shadow;
            grain = Application.Current?.TryFindResource("ReliquarySlateGrainBrush") as Brush;
            var font = Application.Current?.TryFindResource("ReliquaryActionFont") as FontFamily ?? new FontFamily("Consolas");
            title = new Typeface(font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        }

        public BitmapSource Draw(PostCard card)
        {
            var height = card.Portrait ? 1350 : Size;
            var output = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(output, BitmapScalingMode.HighQuality);
            using (var drawing = output.RenderOpen())
            {
                Fill(drawing, Shadow, new Rect(0, 0, Size, height));
                Fill(drawing, stone, new Rect(0, 0, Size, height));
                Frame(drawing, new Rect(25, 25, 1030, height - 50), Well);
                Fill(drawing, Plate, new Rect(43, 43, 994, 86));
                if (grain != null) Fill(drawing, grain, new Rect(43, 43, 994, 86));
                Text(drawing, card.Title, title, Brass, 49, new Rect(63, 51, 954, 70), TextAlignment.Center);
                if (card.Template == PostTemplate.Favorites || card.Template == PostTemplate.Collage) CoverGrid(drawing, card, height);
                else if (card.Template == PostTemplate.Recap) Recap(drawing, card);
                else Single(drawing, card);
            }

            var bitmap = new RenderTargetBitmap(Size, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(output);
            bitmap.Freeze();
            return bitmap;
        }

        private void CoverGrid(DrawingContext drawing, PostCard card, int canvasHeight)
        {
            var columns = Math.Min(card.Artwork == PostArtwork.Background ? 2 : 3, card.Games.Length);
            var rows = (card.Games.Length + columns - 1) / columns;
            const int gap = 20;
            var width = Math.Min(card.Artwork == PostArtwork.Background && columns == 1 ? 840 : 480,
                (952 - (columns - 1) * gap) / columns);
            var height = (canvasHeight - 222 - (rows - 1) * gap) / rows;
            var top = 156.0;
            var noImage = card.Artwork == PostArtwork.None;
            var titleSpace = card.IncludeTitles ? 78 : 20;
            var tileHeight = Math.Min(height, noImage ? 132 : (int)((width - 20) / Aspect(card.Artwork)) + titleSpace);
            top += (height - tileHeight) * rows / 2.0;
            height = tileHeight;
            Divider(drawing, (129 + top) / 2);
            Divider(drawing, (top + height * rows + gap * (rows - 1) + canvasHeight - 36) / 2);
            for (var index = 0; index < card.Games.Length; index++)
            {
                var countInRow = Math.Min(columns, card.Games.Length - (index / columns) * columns);
                var x = (Size - countInRow * width - (countInRow - 1) * gap) / 2 + (index % columns) * (width + gap);
                var cell = new Rect(x, top + (index / columns) * (height + gap), width, height);
                Frame(drawing, cell, Plate);
                var game = card.Games[index];
                var label = new Rect(cell.X + 14, cell.Y + 8, cell.Width - 28, cell.Height - 16);
                if (!noImage)
                {
                    var artHeight = cell.Height - titleSpace;
                    var artWidth = Math.Min(cell.Width - 20, artHeight * Aspect(card.Artwork));
                    var art = new Rect(cell.X + (cell.Width - artWidth) / 2, cell.Y + 10, artWidth, artHeight);
                    Artwork(drawing, game, art, card.Artwork);
                    if (card.IncludeTitles)
                        label = new Rect(label.X, art.Bottom + 4, label.Width, cell.Bottom - art.Bottom - 11);
                }
                if (card.IncludeTitles)
                    Text(drawing, game.Name, body, Ivory, rows == 1 ? 35 : 29, label, TextAlignment.Center);
            }
        }

        private void Recap(DrawingContext drawing, PostCard card)
        {
            var recap = card.Recap;
            Text(drawing, recap.DateRange, title, Ivory, 28, new Rect(64, 144, 952, 60), TextAlignment.Center);
            var metrics = new[] { "Tracked playtime", "Games played", "Sessions", "Recorded\ncompletions" };
            var values = new[] { recap.TrackedTime, recap.GameCount, recap.SessionCount, recap.CompletionCount };
            for (var index = 0; index < metrics.Length; index++)
            {
                var x = 62 + index * 243;
                var tile = new Rect(x, 216, 225, 148);
                Frame(drawing, tile, Plate);
                if (grain != null) Fill(drawing, grain, new Rect(x + 10, 226, 205, 128));
                Text(drawing, metrics[index], title, Brass, 17, new Rect(x + 13, 228, 199, 51), TextAlignment.Center);
                var well = new Rect(x + 15, 282, 195, 58);
                Fill(drawing, Shadow, well);
                Text(drawing, values[index], title, Ivory, 31, well, TextAlignment.Center);
            }

            var banner = new Rect(62, 389, 956, 52);
            Fill(drawing, Plate, banner);
            if (grain != null) Fill(drawing, grain, banner);
            Text(drawing, "Most Played", title, Brass, 25, banner, TextAlignment.Center);
            if (recap.Ranking.Length == 0)
                Text(drawing, "No recorded sessions in this period.", title, Muted, 25,
                    new Rect(65, 467, 950, 500), TextAlignment.Center);
            if (recap.Ranking.Length > 0)
            {
                var featuredHeight = card.Artwork == PostArtwork.None ? 135 :
                    recap.Ranking.Length < 4 ? 275 : 150;
                var rowHeight = Math.Min(108, (522 - featuredHeight) / Math.Max(1, recap.Ranking.Length - 1) - 8);
                var top = 455;
                for (var index = 0; index < recap.Ranking.Length; index++)
                {
                    var game = recap.Ranking[index];
                    var height = index == 0 ? featuredHeight : rowHeight;
                    var row = new Rect(62, top, 956, height);
                    Frame(drawing, row, Plate);
                    var artX = 72.0;
                    if (card.Artwork != PostArtwork.None)
                    {
                        var artHeight = height - 18.0;
                        var artWidth = Math.Min(index == 0 ? 350 : 105, artHeight * Aspect(card.Artwork));
                        artHeight = Math.Min(artHeight, artWidth / Aspect(card.Artwork));
                        var art = new Rect(artX, top + (height - artHeight) / 2, artWidth, artHeight);
                        Artwork(drawing, game.Game, art, card.Artwork);
                        artX = art.Right + 12;
                    }
                    var number = new Rect(artX, top + 10, 67, height - 20);
                    Text(drawing, (index + 1).ToString("00"), title, Brass, 24, number, TextAlignment.Center);
                    var duration = new Rect(804, top + 10, 190, height - 20);
                    Text(drawing, game.Duration, title, Ivory, index == 0 ? 25 : 20, duration, TextAlignment.Right);
                    Text(drawing, game.Name, title, Ivory, index == 0 ? 32 : 21,
                        new Rect(number.Right + 7, top + 9, duration.Left - number.Right - 16, height - 18), TextAlignment.Left);
                    top += height + 8;
                }
            }

            Fill(drawing, DarkBrass, new Rect(62, 983, 956, 2));
            Text(drawing, recap.Coverage, title, Muted, 16, new Rect(62, 988, 956, 45), TextAlignment.Center);
        }

        private static void Divider(DrawingContext drawing, double y)
        {
            var center = Size / 2.0;
            Fill(drawing, DarkBrass, new Rect(center - 93, y, 186, 2));
            Fill(drawing, Brass, new Rect(center - 11, y - 2, 22, 6));
            Fill(drawing, Brass, new Rect(center - 4, y - 6, 8, 14));
        }

        private void Single(DrawingContext drawing, PostCard card)
        {
            var game = card.Games[0];
            var titleBox = new Rect(64, 644, 952, 132);
            var dataOffset = 0;
            if (card.Artwork == PostArtwork.None)
            {
                titleBox.Y -= 270;
                dataOffset = -225;
                Divider(drawing, 326);
                Divider(drawing, 925);
            }
            else
            {
                var art = new Rect(61, 153, 958, 481);
                if (card.Artwork == PostArtwork.Cover)
                {
                    art = new Rect(61, 231, 410, 615);
                    titleBox = new Rect(498, 282, 509, 225);
                    dataOffset = -218;
                }
                if (card.Artwork == PostArtwork.Icon)
                    art = new Rect(361, 211, 358, 358);
                Frame(drawing, art, Plate);
                art.Inflate(-8, -8);
                Artwork(drawing, game, art, card.Artwork);
            }

            Text(drawing, game.Name, body, Ivory, card.Artwork == PostArtwork.Cover ? 47 : 53, titleBox, TextAlignment.Center);
            var textWidth = titleBox.Width;
            var textLeft = titleBox.Left;
            if (card.Template == PostTemplate.Rating)
            {
                Text(drawing, $"{card.Score}/100", title, Brass, 74,
                    new Rect(textLeft, 770 + dataOffset, textWidth, 124), TextAlignment.Center);
                Stars(drawing, card.Score, 906 + dataOffset, 40, textLeft + textWidth / 2);
            }
            else
            {
                Text(drawing, card.Status, title, Brass, 43,
                    new Rect(textLeft, 784 + dataOffset, textWidth, 57), TextAlignment.Center);
                var details = new[]
                {
                    card.CompletionDate?.ToString("D", CultureInfo.CurrentCulture),
                    card.Playtime.HasValue ? card.TimeCaption + " · " + JournalUi.Duration(card.Playtime.Value) : null,
                    card.Score.HasValue ? $"Personal score · {card.Score}/100" : null
                }.Where(value => value != null).ToArray();
                for (var index = 0; index < details.Length; index++)
                {
                    Text(drawing, details[index], body, Muted, 29,
                        new Rect(textLeft, 846 + dataOffset + 48 * index, textWidth, 43), TextAlignment.Center);
                }
            }
        }

        private static double Aspect(PostArtwork kind) => kind == PostArtwork.Cover ? 2.0 / 3 :
            kind == PostArtwork.Background ? 16.0 / 9 : 1;

        private void Artwork(DrawingContext drawing, Game game, Rect area, PostArtwork kind, CollageFit? placement = null)
        {
            Fill(drawing, Shadow, area);
            if (grain != null) Fill(drawing, grain, area);
            var path = kind == PostArtwork.Background ? game?.BackgroundImage :
                kind == PostArtwork.Cover ? game?.CoverImage : game?.Icon;
            var image = LocalArtwork.Read(api, path, Math.Min(1200, (int)Math.Ceiling(Math.Max(area.Width, area.Height))),
                fitLongestEdge: true);
            if (image != null)
            {
                var fit = placement ?? (kind == PostArtwork.Background ? CollageFit.Fill : CollageFit.Fit);
                var scale = fit == CollageFit.Fill ?
                    Math.Max(area.Width / image.Width, area.Height / image.Height) :
                    Math.Min(area.Width / image.Width, area.Height / image.Height);
                if (fit == CollageFit.Original) scale = Math.Min(1, scale);
                var width = fit == CollageFit.Stretch ? area.Width : image.Width * scale;
                var height = fit == CollageFit.Stretch ? area.Height : image.Height * scale;
                drawing.PushClip(new RectangleGeometry(area));
                drawing.DrawImage(image, new Rect(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
                drawing.Pop();
                return;
            }

            var size = Math.Min(area.Width, area.Height) / 3;
            var crest = Application.Current?.TryFindResource("ReliquaryDefaultBackground") as ImageSource;
            if (game != null && crest != null && kind == PostArtwork.Background)
            {
                drawing.DrawImage(crest, area);
            }
            else
            {
                // Draw a stepped gate at the center of the empty frame.
                var point = new Point(area.X + (area.Width - size) / 2, area.Y + (area.Height - size) / 2);
                Fill(drawing, DarkBrass, new Rect(point.X, point.Y + size * .35, size, size * .65));
                Fill(drawing, Brass, new Rect(point.X + size * .2, point.Y + size * .16, size * .6, size * .84));
                Fill(drawing, Brass, new Rect(point.X + size * .37, point.Y, size * .26, size * .2));
                Fill(drawing, Shadow, new Rect(point.X + size * .32, point.Y + size * .42, size * .36, size * .58));
            }
        }

        internal static void Frame(DrawingContext drawing, Rect area, Brush fill)
        {
            drawing.DrawRectangle(fill, new Pen(DarkBrass, 5), area);
            area.Inflate(-7, -7);
            drawing.DrawRectangle(null, new Pen(Brass, 1.5), area);
            foreach (var dot in new[] { area.TopLeft, area.TopRight, area.BottomLeft, area.BottomRight })
            {
                Fill(drawing, Brass, new Rect(dot.X - 4, dot.Y - 4, 8, 8));
            }
        }

        private static void Stars(DrawingContext drawing, int? score, double y, double size, double center)
        {
            var selected = Math.Max(0, Math.Min(100, score.GetValueOrDefault())) / 20.0;
            var star = Geometry.Parse("M10,0 L13,7 20,8 15,13 16,20 10,17 4,20 5,13 0,8 7,7 Z");
            for (var index = 0; index < 5; index++)
            {
                drawing.PushTransform(new TranslateTransform(center - size * 3 + size * 1.25 * index, y));
                drawing.PushTransform(new ScaleTransform(size / 20, size / 20));
                drawing.DrawGeometry(Plate, new Pen(Brass, 1), star);
                var fill = Math.Max(0, Math.Min(1, selected - index));
                if (fill > 0)
                {
                    drawing.PushClip(new RectangleGeometry(new Rect(0, 0, 20 * fill, 20)));
                    drawing.DrawGeometry(Brass, null, star);
                    drawing.Pop();
                }
                drawing.Pop();
                drawing.Pop();
            }
        }

        internal static void Text(DrawingContext drawing, string text, Typeface type, Brush color, double size,
            Rect box, TextAlignment alignment)
        {
            var label = new FormattedText(text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                type, size, color, 1)
            {
                MaxTextWidth = box.Width,
                MaxTextHeight = box.Height,
                Trimming = TextTrimming.CharacterEllipsis,
                TextAlignment = alignment
            };
            drawing.PushClip(new RectangleGeometry(box));
            drawing.DrawText(label, new Point(box.X, box.Y + Math.Max(0, (box.Height - label.Height) / 2)));
            drawing.Pop();
        }

        internal static void Fill(DrawingContext drawing, Brush fill, Rect area) => drawing.DrawRectangle(fill, null, area);

        private static Brush Paint(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static void EncodePng(BitmapSource bitmap, Stream output)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            encoder.Save(output);
        }

        internal static DataObject ClipboardImage(BitmapSource bitmap, MemoryStream png)
        {
            EncodePng(bitmap, png);
            png.Position = 0;
            var data = new DataObject();
            data.SetData("PNG", png, false);
            data.SetImage(bitmap);
            return data;
        }

        public static void Save(BitmapSource bitmap, string destination) => WritePng(bitmap, destination, replaceExisting: true);

        internal static void WritePng(BitmapSource bitmap, string destination, bool replaceExisting)
        {
            var fullPath = Path.GetFullPath(destination);
            var stage = Path.Combine(Path.GetDirectoryName(fullPath), "." + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                using (var file = new FileStream(stage, FileMode.CreateNew))
                {
                    EncodePng(bitmap, file);
                }

                if (replaceExisting && File.Exists(fullPath)) File.Replace(stage, fullPath, null);
                else File.Move(stage, fullPath);
            }
            finally
            {
                if (File.Exists(stage)) File.Delete(stage);
            }
        }
    }
}
