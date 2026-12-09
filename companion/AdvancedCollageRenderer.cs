using Playnite.SDK.Models;
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal enum CollageFit { Fit, Fill, Stretch, Original }
    internal enum CollageSizing { FinalSize, CellWidth, CellHeight }
    internal enum CollageSurface { Cobblestone, Slate, Brass, Solid, Transparent }
    internal enum CollageFrame { None, Brass, Pewter }
    internal enum CollageTitles { Below, Overlay, Hidden }
    internal enum CollageTextPlate { None, Slate, Brass }

    internal sealed class CollageOptions
    {
        public PostArtwork Artwork { get; set; }
        public CollageFit Fit { get; set; }
        public CollageSizing Sizing { get; set; }
        public CollageSurface Surface { get; set; }
        public CollageFrame TileFrame { get; set; }
        public CollageFrame CanvasFrame { get; set; }
        public CollageTitles Titles { get; set; }
        public CollageTextPlate TextPlate { get; set; }
        public TextAlignment TextAlignment { get; set; }
        public bool PixelText { get; set; }
        public bool CenterLastRow { get; set; }
        public Color Color { get; set; }
        public int Columns { get; set; }
        public int Gap { get; set; }
        public int Margin { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int TextSize { get; set; }
    }

    internal sealed class CollageLayout
    {
        internal const int MaximumSide = 4096;
        private readonly int count;
        private readonly CollageOptions options;
        private readonly int columns;
        private readonly double cellWidth;
        private readonly double cellHeight;
        private readonly double left;
        private readonly double top;

        public CollageLayout(int count, CollageOptions options)
        {
            this.count = count;
            this.options = options;
            if (count == 0) throw new ArgumentException("Keep at least one game in the collage.");
            columns = Math.Min(count, options.Columns);
            var rows = (count + columns - 1) / columns;
            var frameInset = options.CanvasFrame == CollageFrame.None ? 0 : 12;
            var padding = options.Margin + frameInset;
            var xSpacing = 2 * padding + options.Gap * (columns - 1);
            var ySpacing = 2 * padding + options.Gap * (rows - 1);
            var aspect = options.Artwork == PostArtwork.Cover ? 2.0 / 3 :
                options.Artwork == PostArtwork.Background ? 16.0 / 9 : 1;
            var captionHeight = options.Titles == CollageTitles.Below ? Math.Ceiling(options.TextSize * 2.6) : 0;
            var desiredWidth = (options.Width - xSpacing) / (double)columns;
            var desiredHeight = (options.Height - ySpacing) / (double)rows;
            if (options.Sizing == CollageSizing.CellWidth)
            {
                desiredWidth = options.Width;
                desiredHeight = Math.Ceiling(desiredWidth / aspect + captionHeight);
            }
            if (options.Sizing == CollageSizing.CellHeight)
            {
                desiredHeight = options.Height;
                desiredWidth = Math.Ceiling((desiredHeight - captionHeight) * aspect);
            }
            Width = options.Sizing == CollageSizing.FinalSize ? options.Width : (int)(desiredWidth * columns + xSpacing);
            Height = options.Sizing == CollageSizing.FinalSize ? options.Height : (int)(desiredHeight * rows + ySpacing);
            var overlayHeight = options.Titles == CollageTitles.Overlay ? options.TextSize * 2.6 : 0;
            if (Width > MaximumSide || Height > MaximumSide)
                throw new ArgumentException("The collage exceeds 4096 pixels on a side. Reduce the cell size or change the column count.");
            if (desiredWidth < 24 || desiredHeight - Math.Max(captionHeight, overlayHeight) < 24)
                throw new ArgumentException("There is too little room for each game. Increase the output size, reduce spacing or text size, or select fewer games.");
            cellWidth = Math.Floor(desiredWidth);
            cellHeight = Math.Floor(desiredHeight);
            left = (Width - (cellWidth * columns + options.Gap * (columns - 1))) / 2;
            top = (Height - (cellHeight * rows + options.Gap * (rows - 1))) / 2;
        }

        public int Width { get; }
        public int Height { get; }

        public Rect Cell(int index)
        {
            var column = index % columns;
            var offset = options.CenterLastRow ? (columns - Math.Min(columns, count - index + column)) / 2.0 : 0;
            return new Rect(Math.Floor(left + (column + offset) * (cellWidth + options.Gap)),
                Math.Floor(top + (index / columns) * (cellHeight + options.Gap)), cellWidth, cellHeight);
        }
    }

    internal sealed partial class PostCardRenderer
    {
        private static readonly Brush Pewter = Paint(149, 157, 160);
        private static readonly Brush BrassTextPlate = Paint(77, 54, 33);
        private static readonly Brush OverlayTextPlate = new SolidColorBrush(Color.FromArgb(230, 18, 20, 23));
        private static readonly Brush BrassSurface = new LinearGradientBrush(
            new GradientStopCollection
            {
                new GradientStop(Color.FromRgb(77, 56, 35), 0),
                new GradientStop(Color.FromRgb(139, 107, 61), .47),
                new GradientStop(Color.FromRgb(58, 45, 32), 1)
            }, new Point(0, 0), new Point(0, 1));

        public BitmapSource DrawCollage(Game[] games, CollageOptions options)
        {
            var layout = new CollageLayout(games.Length, options);
            var surface = options.Surface;
            if (surface == CollageSurface.Transparent &&
                (options.CanvasFrame != CollageFrame.None || options.TileFrame != CollageFrame.None))
                surface = CollageSurface.Slate;
            var background = surface == CollageSurface.Cobblestone ? stone :
                surface == CollageSurface.Brass ? BrassSurface :
                surface == CollageSurface.Solid ? new SolidColorBrush(options.Color) :
                surface == CollageSurface.Slate ? Plate : Brushes.Transparent;
            var output = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(output, BitmapScalingMode.HighQuality);
            using (var drawing = output.RenderOpen())
            {
                var canvas = new Rect(0, 0, layout.Width, layout.Height);
                Fill(drawing, background, canvas);
                if (grain != null && (surface == CollageSurface.Slate || surface == CollageSurface.Brass))
                    Fill(drawing, grain, canvas);
                canvas.Inflate(-4, -4);
                DrawMediaFrame(drawing, canvas, options.CanvasFrame);
                for (var index = 0; index < games.Length; index++)
                {
                    var cell = layout.Cell(index);
                    DrawMediaFrame(drawing, cell, options.TileFrame);
                    if (options.TileFrame != CollageFrame.None) cell.Inflate(-5, -5);
                    var textHeight = options.Titles == CollageTitles.Hidden ? 0 :
                        Math.Min(Math.Ceiling(options.TextSize * 2.4) + 4, cell.Height - 12);
                    var art = cell;
                    if (options.Titles == CollageTitles.Below) art.Height -= textHeight;
                    Artwork(drawing, games[index], art, options.Artwork, options.Fit);
                    if (textHeight > 0)
                    {
                        var label = new Rect(cell.X, cell.Bottom - textHeight, cell.Width, textHeight);
                        if (options.TextPlate != CollageTextPlate.None)
                        {
                            Fill(drawing, options.TextPlate == CollageTextPlate.Brass ? BrassTextPlate : OverlayTextPlate, label);
                            if (grain != null) Fill(drawing, grain, label);
                        }
                        label.Inflate(-5, 0);
                        Text(drawing, games[index].Name, options.PixelText ? title : body, Ivory, options.TextSize,
                            label, options.TextAlignment);
                    }
                }
            }
            var bitmap = new RenderTargetBitmap(layout.Width, layout.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(output);
            bitmap.Freeze();
            return bitmap;
        }

        internal static void DrawMediaFrame(DrawingContext drawing, Rect area, CollageFrame frame)
        {
            if (frame == CollageFrame.None) return;
            drawing.DrawRectangle(null, new Pen(Shadow, 5), area);
            drawing.DrawRectangle(null, new Pen(frame == CollageFrame.Brass ? Brass : Pewter, 2), area);
            foreach (var point in new[] { area.TopLeft, area.TopRight, area.BottomLeft, area.BottomRight })
                Fill(drawing, frame == CollageFrame.Brass ? Brass : Pewter, new Rect(point.X - 2, point.Y - 2, 4, 4));
        }
    }
}
