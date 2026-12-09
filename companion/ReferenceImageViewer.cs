using Playnite.SDK;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal static class ReferenceImageViewer
    {
        private static readonly double[] Scales = { 0, 0.5, 1, 2, 4 };

        public static void Show(IPlayniteAPI api, Window owner, string name, string path, Action openOriginal)
        {
            var window = JournalUi.Window(api, "Reference image", owner, 850, 650);
            window.MinWidth = 335;
            window.MinHeight = 245;
            var layout = JournalUi.LoadLayout("ReferenceImageViewer");
            window.Content = layout;
            ((TextBlock)layout.FindName("ImageTitle")).Text = name;
            var status = (TextBlock)layout.FindName("ImageStatus");
            var image = (Image)layout.FindName("ReferenceImage");
            var viewport = (ScrollViewer)layout.FindName("ImageViewport");
            var zoom = (ComboBox)layout.FindName("ImageZoom");
            zoom.ItemsSource = new[] { "Fit", "50%", "100%", "200%", "400%" };
            zoom.SelectedIndex = 0;
            zoom.IsEnabled = false;
            zoom.SelectionChanged += (_, __) => ApplyZoom();
            ((Button)layout.FindName("OpenOriginal")).Click += (_, __) => openOriginal();
            window.Loaded += async (_, __) =>
            {
                var bitmap = await Task.Run(() => LocalArtwork.Read(api, path, 4096, fitLongestEdge: true));
                if (!window.IsVisible) return;
                if (bitmap == null)
                {
                    status.Text = "This image is missing or couldn’t be decoded.";
                    return;
                }
                image.Source = bitmap;
                zoom.IsEnabled = true;
                status.Visibility = Visibility.Collapsed;
                ApplyZoom();
            };
            window.ShowDialog();

            void ApplyZoom()
            {
                if (!(image.Source is BitmapSource bitmap)) return;
                var scale = Scales[Math.Max(0, zoom.SelectedIndex)];
                viewport.HorizontalScrollBarVisibility = viewport.VerticalScrollBarVisibility = scale == 0
                    ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
                if (scale == 0)
                {
                    image.ClearValue(FrameworkElement.WidthProperty);
                    image.ClearValue(FrameworkElement.HeightProperty);
                    viewport.ScrollToHome();
                }
                else
                {
                    image.Width = bitmap.PixelWidth * scale;
                    image.Height = bitmap.PixelHeight * scale;
                }
            }
        }
    }
}
