using Playnite.SDK;
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class ArtworkEditor
    {
        private readonly Window window;
        private readonly Grid layout;
        private readonly BitmapSource source;
        private readonly LibraryField field;
        private readonly DispatcherTimer redraw;
        private BitmapSource output;

        public ArtworkEditor(IPlayniteAPI api, Window owner, string game, LibraryField field, BitmapSource source)
        {
            this.source = source;
            this.field = field;
            var screen = SystemParameters.WorkArea;
            window = JournalUi.Window(api, "Edit artwork", owner, Math.Min(1100, screen.Width - 36), Math.Min(790, screen.Height - 36));
            window.MinWidth = Math.Min(610, window.Width);
            window.MinHeight = Math.Min(430, window.Height);
            layout = JournalUi.LoadLayout("ArtworkEditor");
            window.Content = layout;
            Get<TextBlock>("Title").Text = game + " · " + field;
            FillChoice("Sizing", "Cropped size", "Custom size", "Standard " + field.ToString().ToLowerInvariant() + " size");
            FillChoice("Fit", "Fit inside", "Fill canvas", "Stretch");
            FillChoice("Background", "Transparent", "Slate", "Cobblestone");
            FillChoice("Frame", "None", "Brass", "Pewter");
            redraw = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(165) };
            redraw.Tick += (_, __) =>
            {
                redraw.Stop();
                Refresh();
            };
            foreach (var control in new[] { "Sizing", "Fit", "Background", "Frame" })
                Get<ComboBox>(control).SelectionChanged += (_, __) => Queue();
            foreach (var control in new[] { "Left", "Top", "Right", "Bottom", "CustomWidth", "CustomHeight" })
                Get<TextBox>(control).TextChanged += (_, __) => Queue();
            Get<CheckBox>("Original").Checked += (_, __) => ShowImage();
            Get<CheckBox>("Original").Unchecked += (_, __) => ShowImage();
            Get<Button>("Reset").Click += (_, __) => Reset();
            Get<Button>("UseEdit").Click += (_, __) => { if (output != null) window.DialogResult = true; };
            Get<Button>("Cancel").Click += (_, __) => window.DialogResult = false;
            window.Closed += (_, __) => redraw.Stop();
            Reset();
        }

        public BitmapSource Show() => window.ShowDialog() == true ? output : null;

        private void Reset()
        {
            foreach (var control in new[] { "Left", "Top", "Right", "Bottom" }) Get<TextBox>(control).Text = "0";
            Get<TextBox>("CustomWidth").Text = source.PixelWidth.ToString();
            Get<TextBox>("CustomHeight").Text = source.PixelHeight.ToString();
            foreach (var control in new[] { "Sizing", "Fit", "Background", "Frame" }) Get<ComboBox>(control).SelectedIndex = 0;
            Get<CheckBox>("Original").IsChecked = false;
            redraw.Stop();
            Refresh();
        }

        private void FillChoice(string name, params string[] choices)
        {
            var list = Get<ComboBox>(name);
            list.ItemsSource = choices;
            list.SelectedIndex = 0;
        }

        private void Queue()
        {
            output = null;
            Get<Button>("UseEdit").IsEnabled = false;
            redraw.Stop();
            redraw.Start();
        }

        private void Refresh()
        {
            var mode = Get<ComboBox>("Sizing").SelectedIndex;
            Get<FrameworkElement>("CustomSize").Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
            var message = Get<TextBlock>("Feedback");
            output = null;
            try
            {
                var left = Pixels("Left", 0, source.PixelWidth - 1);
                var top = Pixels("Top", 0, source.PixelHeight - 1);
                var right = Pixels("Right", 0, source.PixelWidth - 1);
                var bottom = Pixels("Bottom", 0, source.PixelHeight - 1);
                var cropWidth = source.PixelWidth - left - right;
                var cropHeight = source.PixelHeight - top - bottom;
                if (cropWidth <= 0 || cropHeight <= 0) throw new ArgumentException("Leave at least one pixel after cropping each axis.");
                var width = cropWidth;
                var height = cropHeight;
                if (mode == 1)
                {
                    width = Pixels("CustomWidth", 1, CollageLayout.MaximumSide);
                    height = Pixels("CustomHeight", 1, CollageLayout.MaximumSide);
                }
                else if (mode == 2)
                {
                    var size = LibraryMediaTemplate.Dimensions(field);
                    width = (int)size.Width;
                    height = (int)size.Height;
                }
                var background = Get<ComboBox>("Background").SelectedIndex;
                var brush = background == 1 ? window.TryFindResource("ReliquaryMeterWellBrush") as Brush ?? Brushes.DarkSlateGray :
                    background == 2 ? window.TryFindResource("ReliquaryStoneBrush") as Brush ?? Brushes.DarkSlateGray : null;
                output = Render(source, new Int32Rect(left, top, cropWidth, cropHeight), width, height,
                    (CollageFit)Get<ComboBox>("Fit").SelectedIndex, (CollageFrame)Get<ComboBox>("Frame").SelectedIndex, brush);
                message.Text = "";
            }
            catch (ArgumentException error)
            {
                message.Text = error.Message;
            }
            ShowImage();
            Get<Button>("UseEdit").IsEnabled = output != null;
        }

        private void ShowImage()
        {
            var original = Get<CheckBox>("Original").IsChecked == true;
            var image = original ? source : output;
            Get<Image>("Preview").Source = image;
            Get<TextBlock>("Dimensions").Text = image == null ? "" :
                $"{(original ? "Original" : "Edited")} · {image.PixelWidth:N0} × {image.PixelHeight:N0} px";
        }

        private int Pixels(string name, int minimum, int maximum)
        {
            var input = Get<TextBox>(name);
            if (int.TryParse(input.Text, out var value) && value >= minimum && value <= maximum) return value;
            throw new ArgumentException($"{System.Windows.Automation.AutomationProperties.GetName(input)} must be between {minimum:N0} and {maximum:N0} pixels.");
        }

        private T Get<T>(string name) where T : class => (T)layout.FindName(name);

        internal static BitmapSource Render(BitmapSource source, Int32Rect crop, int width, int height,
            CollageFit mode, CollageFrame frame, Brush background)
        {
            if (width <= 0 || height <= 0 || width > CollageLayout.MaximumSide || height > CollageLayout.MaximumSide)
                throw new ArgumentException("Choose an output size up to 4,096 pixels on each side.");
            if (frame != CollageFrame.None && Math.Min(width, height) < 24)
                throw new ArgumentException("Choose a size of at least 24 × 24 to add a frame.");

            var cropped = new CroppedBitmap(source, crop);
            if (width == crop.Width && height == crop.Height && frame == CollageFrame.None && background == null)
            {
                cropped.Freeze();
                return cropped;
            }
            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var drawing = visual.RenderOpen())
            {
                var canvas = new Rect(0, 0, width, height);
                if (background != null) PostCardRenderer.Fill(drawing, background, canvas);
                var art = canvas;
                if (frame != CollageFrame.None) art.Inflate(-7, -7);
                var scale = mode == CollageFit.Fill ? Math.Max(art.Width / crop.Width, art.Height / crop.Height) :
                    Math.Min(art.Width / crop.Width, art.Height / crop.Height);
                var displayWidth = mode == CollageFit.Stretch ? art.Width : crop.Width * scale;
                var displayHeight = mode == CollageFit.Stretch ? art.Height : crop.Height * scale;
                drawing.PushClip(new RectangleGeometry(art));
                drawing.DrawImage(cropped, new Rect(art.X + (art.Width - displayWidth) / 2,
                    art.Y + (art.Height - displayHeight) / 2, displayWidth, displayHeight));
                drawing.Pop();
                if (frame != CollageFrame.None)
                {
                    canvas.Inflate(-3, -3);
                    PostCardRenderer.DrawMediaFrame(drawing, canvas, frame);
                }
            }
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
    }
}
