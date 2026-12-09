using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal sealed class AdvancedCollage
    {
        private readonly IPlayniteAPI api;
        private readonly PostCardRenderer renderer;
        private readonly Window window;
        private readonly ObservableCollection<Game> games;
        private readonly Game[] initialGames;
        private readonly ComboBox artwork, placement, order, sizing, background, coverFrame, canvasFrame, titles, titlePlate, alignment, font;
        private readonly TextBox width, height, columns, gap, margin, titleSize, color, fileName, folder;
        private readonly CheckBox center;
        private readonly ListBox entries;
        private readonly ScrollViewer previewArea;
        private readonly Image preview;
        private readonly TextBlock message, dimensions, zoomLabel;
        private readonly Slider zoom;
        private readonly Button copy, save;
        private BitmapSource rendered;

        public AdvancedCollage(IPlayniteAPI api, PostCardRenderer renderer, Window owner, Guid[] ids, PostArtwork source,
            bool portrait, bool showTitles)
        {
            this.api = api;
            this.renderer = renderer;
            initialGames = ids.Select(id => api.Database.Games[id]).Where(game => game?.Hidden == false).ToArray();
            games = new ObservableCollection<Game>(initialGames);
            var work = SystemParameters.WorkArea;
            window = JournalUi.Window(api, "Advanced Game Collage", owner,
                Math.Min(1280, work.Width - 32), Math.Min(860, work.Height - 32));
            window.MinWidth = Math.Min(700, window.Width);
            window.MinHeight = Math.Min(480, window.Height);

            var frame = new Border { Padding = new Thickness(12) };
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryStoneBrush");
            var root = new DockPanel();
            frame.Child = root;
            window.Content = frame;

            var destination = new Grid();
            destination.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
            destination.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            destination.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var names = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            fileName = Field(names, "Filename", "Game Collage.png");
            destination.Children.Add(names);
            var folders = new StackPanel();
            Grid.SetColumn(folders, 1);
            folder = Field(folders, "Export directory", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            destination.Children.Add(folders);
            var browse = Action("Browse", () =>
            {
                var path = Directory.Exists(folder.Text) ? api.Dialogs.SelectFolder(folder.Text) : api.Dialogs.SelectFolder();
                if (!string.IsNullOrEmpty(path)) folder.Text = path;
            }, "ReliquaryPixelSearch");
            browse.VerticalAlignment = VerticalAlignment.Bottom;
            browse.Margin = new Thickness(6, 0, 0, 5);
            Grid.SetColumn(browse, 2);
            destination.Children.Add(browse);
            destination.Margin = new Thickness(0, 0, 0, 8);
            var exportPlate = new Border { Child = destination, Padding = new Thickness(8, 4, 8, 0),
                Margin = new Thickness(0, 0, 0, 8), BorderThickness = new Thickness(1) };
            exportPlate.SetResourceReference(Border.BackgroundProperty, "ReliquaryWellBrush");
            exportPlate.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassFrameBrush");
            DockPanel.SetDock(exportPlate, Dock.Top);
            root.Children.Add(exportPlate);

            var left = new StackPanel { Margin = new Thickness(6, 6, 6, 0) };
            var settings = new ScrollViewer { Content = left, Width = 324, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var settingsFrame = Well(settings);
            settingsFrame.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(settingsFrame, Dock.Left);
            root.Children.Add(settingsFrame);
            var preset = PostComposer.Section(left, "Presets", "ReliquaryPixelBookmark");
            var presets = Choice(preset, "Preset", "Custom", "Cobblestone Grid", "Brass Portrait", "Slate Contact Sheet");
            var images = PostComposer.Section(left, "Images", "ReliquaryPixelGallery");
            artwork = Choice(images, "Image source", "Game covers", "Game icons", "Background artwork");
            placement = Choice(images, "Image placement", "Fit", "Fill", "Stretch", "Original size");
            order = Choice(images, "Image order", "Selected order", "Title A–Z", "Title Z–A");
            entries = new ListBox { ItemsSource = games, DisplayMemberPath = "Name", Height = 105 };
            AutomationProperties.SetName(entries, "Games in this collage");
            PostComposer.StyleInput(entries);
            images.Children.Add(entries);
            var gameButtons = new WrapPanel();
            gameButtons.Children.Add(Action("Up", () => Move(-1), "ReliquaryPixelSort"));
            gameButtons.Children.Add(Action("Down", () => Move(1), "ReliquaryPixelList"));
            gameButtons.Children.Add(Action("Remove", Remove, "ReliquaryPixelClose"));
            gameButtons.Children.Add(Action("Restore", Restore, "ReliquaryPixelSync"));
            images.Children.Add(gameButtons);
            var grid = PostComposer.Section(left, "Layout", "ReliquaryPixelGrid");
            sizing = Choice(grid, "Size by", "Final size", "Cell width", "Cell height");
            var sizeFields = TwoColumns(grid);
            width = Field(sizeFields.Item1, "Width (px)", "1080");
            height = Field(sizeFields.Item2, "Height (px)", portrait ? "1350" : "1080");
            var gridFields = TwoColumns(grid);
            columns = Field(gridFields.Item1, "Columns", "3");
            gap = Field(gridFields.Item2, "Spacing (px)", "14");
            margin = Field(grid, "Margin (px)", "24");
            center = new CheckBox { Content = "Center the last row", IsChecked = true, Margin = new Thickness(0, 3, 0, 5) };
            grid.Children.Add(center);
            var canvas = PostComposer.Section(left, "Canvas and Frames", "ReliquaryPixelDetails");
            background = Choice(canvas, "Background", "Cobblestone", "Slate stone", "Aged brass", "Solid color", "Transparent");
            color = Field(canvas, "Solid color (#RRGGBB)", "#23262B");
            coverFrame = Choice(canvas, "Cover frame", "None", "Brass", "Pewter");
            canvasFrame = Choice(canvas, "Whole image frame", "None", "Brass", "Pewter");
            var text = PostComposer.Section(left, "Text", "ReliquaryPixelScroll");
            titles = Choice(text, "Game titles", "Below images", "Over images", "Hidden");
            titlePlate = Choice(text, "Text background", "None", "Dark slate", "Aged brass");
            alignment = Choice(text, "Text alignment", "Center", "Left", "Right");
            font = Choice(text, "Font", "Pixel art", "Standard");
            titleSize = Field(text, "Font size (px)", "22");

            var right = new DockPanel();
            root.Children.Add(Well(right));
            var controls = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(4) };
            DockPanel.SetDock(controls, Dock.Top);
            right.Children.Add(controls);
            dimensions = JournalUi.Label("");
            zoomLabel = JournalUi.Label("");
            foreach (var label in new[] { dimensions, zoomLabel })
            {
                label.Margin = new Thickness(6);
                label.SetResourceReference(TextBlock.FontFamilyProperty, "ReliquaryActionFont");
                label.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            }
            controls.Children.Add(dimensions);
            controls.Children.Add(zoomLabel);
            zoom = new Slider { Minimum = .25, Maximum = 3, Value = 1, Width = 124, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(zoom, "Preview zoom relative to fit");
            controls.Children.Add(zoom);
            controls.Children.Add(Action("Reset Zoom", () => zoom.Value = 1, "ReliquaryPixelSync"));
            var footer = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(6) };
            DockPanel.SetDock(footer, Dock.Bottom);
            right.Children.Add(footer);
            footer.Children.Add(Action("Generate Preview", Generate, "ReliquaryPixelGallery"));
            copy = Action("Copy Image", Copy, "ReliquaryPixelDetails");
            save = Action("Export PNG", Save, "ReliquaryPixelInstall");
            footer.Children.Add(copy);
            footer.Children.Add(save);
            var close = Action("Close", () => window.Close(), "ReliquaryPixelClose");
            close.IsCancel = true;
            footer.Children.Add(close);
            message = JournalUi.Label("");
            message.Margin = new Thickness(9, 5, 9, 0);
            message.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
            DockPanel.SetDock(message, Dock.Bottom);
            right.Children.Add(message);
            preview = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
            AutomationProperties.SetName(preview, "Advanced collage preview");
            previewArea = new ScrollViewer { Content = preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center };
            right.Children.Add(previewArea);

            artwork.SelectedIndex = source == PostArtwork.None ? 0 : (int)source;
            placement.SelectedIndex = 0;
            sizing.SelectedIndex = 0;
            coverFrame.SelectedIndex = 1;
            canvasFrame.SelectedIndex = 1;
            titlePlate.SelectedIndex = 1;
            titles.SelectedIndex = showTitles ? 0 : 2;
            foreach (var combo in new[] { artwork, placement, order, sizing, background, coverFrame, canvasFrame, titles, titlePlate, alignment, font })
                combo.SelectionChanged += (_, __) => { presets.SelectedIndex = 0; InvalidatePreview(); };
            foreach (var field in new[] { width, height, columns, gap, margin, titleSize, color })
                field.TextChanged += (_, __) => { presets.SelectedIndex = 0; InvalidatePreview(); };
            sizing.SelectionChanged += (_, __) => UpdateFields();
            background.SelectionChanged += (_, __) => UpdateFields();
            center.Click += (_, __) => InvalidatePreview();
            games.CollectionChanged += (_, __) => InvalidatePreview();
            var applyingPreset = false;
            presets.SelectionChanged += (_, __) =>
            {
                var presetIndex = presets.SelectedIndex;
                if (applyingPreset || presetIndex == 0) return;
                applyingPreset = true;
                ApplyPreset(presetIndex);
                presets.SelectedIndex = presetIndex;
                applyingPreset = false;
                Generate();
            };
            zoom.ValueChanged += (_, __) => ResizePreview();
            previewArea.SizeChanged += (_, __) => ResizePreview();
            UpdateFields();
            Generate();
        }

        public void Show() => window.ShowDialog();

        private void ApplyPreset(int preset)
        {
            var portrait = preset == 2;
            var contactSheet = preset == 3;
            artwork.SelectedIndex = 0;
            placement.SelectedIndex = 0;
            order.SelectedIndex = 0;
            sizing.SelectedIndex = 0;
            width.Text = contactSheet ? "1600" : "1080";
            height.Text = portrait ? "1350" : "1080";
            columns.Text = portrait && games.Count <= 6 ? "2" : contactSheet ? "4" : "3";
            gap.Text = contactSheet ? "8" : "14";
            margin.Text = "24";
            background.SelectedIndex = portrait ? 2 : contactSheet ? 1 : 0;
            coverFrame.SelectedIndex = contactSheet ? 2 : 1;
            canvasFrame.SelectedIndex = contactSheet ? 2 : 1;
            titles.SelectedIndex = 0;
            titlePlate.SelectedIndex = portrait ? 2 : 1;
            font.SelectedIndex = contactSheet ? 1 : 0;
            titleSize.Text = "22";
            alignment.SelectedIndex = 0;
            center.IsChecked = true;
        }

        private void UpdateFields()
        {
            width.IsEnabled = sizing.SelectedIndex != (int)CollageSizing.CellHeight;
            height.IsEnabled = sizing.SelectedIndex != (int)CollageSizing.CellWidth;
            color.IsEnabled = background.SelectedIndex == (int)CollageSurface.Solid;
        }

        private void InvalidatePreview()
        {
            rendered = null;
            copy.IsEnabled = false;
            save.IsEnabled = false;
            message.Text = "Generate a preview to apply your changes.";
        }

        private void Generate()
        {
            InvalidatePreview();
            try
            {
                var active = games.Select(game => api.Database.Games[game.Id]).Where(game => game?.Hidden == false);
                if (order.SelectedIndex == 1) active = active.OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase);
                if (order.SelectedIndex == 2) active = active.OrderByDescending(game => game.Name, StringComparer.CurrentCultureIgnoreCase);
                var paint = Colors.Transparent;
                if (color.IsEnabled)
                {
                    var hex = color.Text.Trim();
                    if (hex.Length != 7 || hex[0] != '#' ||
                        !int.TryParse(hex.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                        throw new ArgumentException("Enter a solid color in #RRGGBB format.");
                    paint = Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
                }
                var options = new CollageOptions
                {
                    Artwork = (PostArtwork)artwork.SelectedIndex, Fit = (CollageFit)placement.SelectedIndex,
                    Sizing = (CollageSizing)sizing.SelectedIndex, Surface = (CollageSurface)background.SelectedIndex,
                    TileFrame = (CollageFrame)coverFrame.SelectedIndex, CanvasFrame = (CollageFrame)canvasFrame.SelectedIndex,
                    Titles = (CollageTitles)titles.SelectedIndex, TextPlate = (CollageTextPlate)titlePlate.SelectedIndex,
                    TextAlignment = alignment.SelectedIndex == 1 ? TextAlignment.Left :
                        alignment.SelectedIndex == 2 ? TextAlignment.Right : TextAlignment.Center,
                    PixelText = font.SelectedIndex == 0, CenterLastRow = center.IsChecked == true, Color = paint,
                    Width = width.IsEnabled ? Number(width, 24, CollageLayout.MaximumSide) : 0,
                    Height = height.IsEnabled ? Number(height, 24, CollageLayout.MaximumSide) : 0,
                    Columns = Number(columns, 1, 32), Gap = Number(gap, 0, 256), Margin = Number(margin, 0, 256),
                    TextSize = Number(titleSize, 8, 100)
                };
                var snapshot = active.ToArray();
                rendered = renderer.DrawCollage(snapshot, options);
                preview.Source = rendered;
                dimensions.Text = $"{rendered.PixelWidth} × {rendered.PixelHeight} PNG";
                ResizePreview();
                copy.IsEnabled = true;
                save.IsEnabled = true;
                message.Text = options.Surface == CollageSurface.Transparent &&
                    (options.TileFrame != CollageFrame.None || options.CanvasFrame != CollageFrame.None)
                    ? "Framed images use a slate background when Transparent is selected." : "";
            }
            catch (ArgumentException error)
            {
                message.Text = error.Message;
            }
        }

        private void ResizePreview()
        {
            zoomLabel.Text = $"Zoom {zoom.Value:P0}";
            if (rendered == null || previewArea.ActualWidth <= 22 || previewArea.ActualHeight <= 22) return;
            var fit = Math.Min((previewArea.ActualWidth - 22) / rendered.PixelWidth,
                (previewArea.ActualHeight - 22) / rendered.PixelHeight);
            preview.Width = rendered.PixelWidth * fit * zoom.Value;
            preview.Height = rendered.PixelHeight * fit * zoom.Value;
        }

        private void Copy()
        {
            if (rendered == null) return;
            try
            {
                using (var png = new MemoryStream())
                    Clipboard.SetDataObject(PostCardRenderer.ClipboardImage(rendered, png), true);
                message.Text = "Image copied.";
            }
            catch (ExternalException) { message.Text = "The clipboard is busy. Try again or export the PNG."; }
        }

        private void Save()
        {
            if (rendered == null) return;
            var name = fileName.Text.Trim();
            var directory = folder.Text.Trim();
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name == "." || name == "..")
            {
                message.Text = "Enter a valid filename.";
                fileName.Focus();
                return;
            }
            if (!Directory.Exists(directory) || !Path.IsPathRooted(directory))
            {
                message.Text = "Select an existing export directory.";
                folder.Focus();
                return;
            }
            if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name += ".png";
            try
            {
                var path = Path.Combine(directory, name);
                var exists = File.Exists(path);
                if (exists && api.Dialogs.ShowMessage($"Replace {name}?", "Export collage", MessageBoxButton.YesNo)
                    != MessageBoxResult.Yes) return;
                PostCardRenderer.WritePng(rendered, path, replaceExisting: exists);
                message.Text = $"Saved {name}.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                message.Text = "Couldn’t save the collage to that location.";
            }
        }

        private void Move(int direction)
        {
            var index = entries.SelectedIndex;
            var next = index + direction;
            if (index < 0 || next < 0 || next >= games.Count) return;
            order.SelectedIndex = 0;
            games.Move(index, next);
            entries.SelectedIndex = next;
        }

        private void Remove()
        {
            if (entries.SelectedItem is Game game) games.Remove(game);
        }

        private void Restore()
        {
            games.Clear();
            foreach (var game in initialGames) games.Add(game);
        }

        private static int Number(TextBox field, int min, int max)
        {
            var label = AutomationProperties.GetName(field);
            if (int.TryParse(field.Text, out var value) && value >= min && value <= max) return value;
            throw new ArgumentException($"{label} must be between {min} and {max}.");
        }

        private static ComboBox Choice(Panel parent, string label, params string[] choices)
        {
            parent.Children.Add(JournalUi.Label(label));
            var combo = PostComposer.StyledCombo(label);
            combo.ItemsSource = choices;
            combo.SelectedIndex = 0;
            parent.Children.Add(combo);
            return combo;
        }

        private static TextBox Field(Panel parent, string label, string value)
        {
            parent.Children.Add(JournalUi.Label(label));
            var field = new TextBox { Text = value, Height = 31, Margin = new Thickness(0, 3, 0, 5),
                VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(5, 0, 5, 0) };
            PostComposer.StyleInput(field);
            AutomationProperties.SetName(field, label);
            parent.Children.Add(field);
            return field;
        }

        private static Tuple<StackPanel, StackPanel> TwoColumns(Panel parent)
        {
            var columns = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
            var left = new StackPanel { Margin = new Thickness(0, 0, 4, 0) };
            var right = new StackPanel { Margin = new Thickness(4, 0, 0, 0) };
            columns.Children.Add(left);
            columns.Children.Add(right);
            parent.Children.Add(columns);
            return Tuple.Create(left, right);
        }

        private static Border Well(UIElement content)
        {
            var border = new Border { BorderThickness = new Thickness(1), Child = content };
            border.SetResourceReference(Border.BackgroundProperty, "ReliquaryWellBrush");
            border.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassFrameBrush");
            return border;
        }

        private static Button Action(string label, Action callback, string glyph)
        {
            var button = JournalUi.Button(label, callback);
            button.Height = 31;
            button.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassAction");
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var icon = new System.Windows.Shapes.Path { Width = 12, Height = 12, Margin = new Thickness(0, 0, 4, 0) };
            icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, glyph);
            icon.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryPanelIcon");
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = label });
            button.Content = row;
            AutomationProperties.SetName(button, label);
            return button;
        }
    }
}
