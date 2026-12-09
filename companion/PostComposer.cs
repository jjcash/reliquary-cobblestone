using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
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
    internal sealed class PostComposer
    {
        private const int GameLimit = 6;
        private readonly IPlayniteAPI api;
        private readonly GameJournal journal;
        private readonly PostCardRenderer renderer;
        private readonly Guid? singleGameId;
        private readonly Window window;
        private readonly Image preview;
        private readonly TextBlock message;
        private readonly TextBox caption;
        private readonly Button save;
        private readonly Button copy;
        private readonly Button copyImage;
        private readonly ComboBox artwork;
        private readonly CheckBox includeTitles;
        private readonly ComboBox format;
        private readonly TextBlock dimensions;
        private readonly Func<StatisticsPeriod, PostRecap> recap;
        private readonly Dictionary<StatisticsPeriod, PostRecap> recaps = new Dictionary<StatisticsPeriod, PostRecap>();
        private readonly TextBlock recapSummary;
        private readonly PostTemplate initialTemplate;
        private readonly ComboBox templates;
        private readonly StackPanel completionOptions = new StackPanel();
        private readonly CheckBox includeScore;
        private readonly CheckBox includeTime;
        private readonly CheckBox includeDate;
        private readonly DatePicker completionDate = new DatePicker();
        private readonly List<Game> candidates = new List<Game>();
        private readonly List<Guid> chosen = new List<Guid>();
        private readonly ListBox chosenList = new ListBox { DisplayMemberPath = "Name", MinHeight = 100, MaxHeight = 150 };
        private ComboBox available;
        private Button addGame;
        private BitmapSource rendered;
        private string lastCaption = "";
        private PostTemplate? lastTemplate;
        private bool initializing = true;
        private bool queued;
        private bool closed;

        public PostComposer(IPlayniteAPI api, GameJournal journal, Game game, PostTemplate initial, Window owner,
            Guid[] selection, Func<StatisticsPeriod, PostRecap> recap, StatisticsPeriod period)
        {
            this.api = api;
            this.journal = journal;
            this.recap = recap;
            initialTemplate = initial;
            renderer = new PostCardRenderer(api);
            singleGameId = game?.Id;
            var workArea = SystemParameters.WorkArea;
            window = JournalUi.Window(api, "Create Post", owner,
                Math.Min(970, workArea.Width - 38), Math.Min(720, workArea.Height - 38));
            window.MinWidth = 600;
            window.MinHeight = 440;
            window.Closed += (_, __) => closed = true;
            var layout = new Grid { Margin = new Thickness(10) };
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(295) });
            layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var left = new StackPanel { Margin = new Thickness(8, 6, 8, 0) };
            var options = new ScrollViewer { Content = left, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var sidebar = new Border { Child = options, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) };
            sidebar.SetResourceReference(Border.BackgroundProperty, "ReliquaryWellBrush");
            sidebar.SetResourceReference(Border.BorderBrushProperty, "ReliquaryRimBrush");
            layout.Children.Add(sidebar);
            var right = new DockPanel { Margin = new Thickness(2, 0, 0, 0) };
            Grid.SetColumn(right, 1);
            layout.Children.Add(right);

            var setup = Section(left, "Post Setup", "ReliquaryPixelSliders");
            templates = StyledCombo("Social post template");
            if (singleGameId.HasValue)
            {
                templates.Items.Add(new ComboBoxItem { Content = "Personal Rating", Tag = PostTemplate.Rating });
                templates.Items.Add(new ComboBoxItem { Content = "Game Completed", Tag = PostTemplate.Completion });
                templates.SelectedIndex = initial == PostTemplate.Completion ? 1 : 0;
                if (game != null)
                {
                    setup.Children.Add(JournalUi.Label(game.Name));
                }
            }
            else if (initial == PostTemplate.Recap)
            {
                foreach (var value in new[] { StatisticsPeriod.Day, StatisticsPeriod.Week, StatisticsPeriod.Month, StatisticsPeriod.Year })
                    templates.Items.Add(new ComboBoxItem { Content = PostRecap.TitleFor(value), Tag = value });
                templates.SelectedItem = templates.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, period));
                recapSummary = JournalUi.Label("");
                recapSummary.Margin = new Thickness(0, 3, 0, 8);
                setup.Children.Add(recapSummary);
            }
            else
            {
                var label = JournalUi.Label(initial == PostTemplate.Collage ? "Game Collage" : "Favorite Games");
                label.FontWeight = FontWeights.SemiBold;
                setup.Children.Add(label);
            }
            templates.SelectionChanged += (_, __) => QueuePreview();
            if (templates.HasItems) setup.Children.Insert(0, templates);
            setup.Children.Add(JournalUi.Label("Image source"));
            artwork = StyledCombo("Post image source");
            artwork.Items.Add(new ComboBoxItem { Content = "Game icon", Tag = PostArtwork.Icon });
            artwork.Items.Add(new ComboBoxItem { Content = "Game cover", Tag = PostArtwork.Cover });
            artwork.Items.Add(new ComboBoxItem { Content = "Background artwork", Tag = PostArtwork.Background });
            artwork.Items.Add(new ComboBoxItem { Content = "No image", Tag = PostArtwork.None });
            artwork.SelectedIndex = initial == PostTemplate.Collage || initial == PostTemplate.Favorites ? 1 : 2;
            artwork.SelectionChanged += (_, __) => QueuePreview();
            setup.Children.Add(artwork);
            if (initial == PostTemplate.Collage)
            {
                includeTitles = Option("Show game titles on the image", true);
                setup.Children.Add(includeTitles);
                setup.Children.Add(JournalUi.Label("Format"));
                format = StyledCombo("Collage image format");
                format.ItemsSource = new[] { "Square · 1080 × 1080", "Portrait · 1080 × 1350" };
                format.SelectedIndex = 0;
                format.SelectionChanged += (_, __) => QueuePreview();
                setup.Children.Add(format);
                var advanced = JournalUi.Button("Advanced Collage", OpenAdvanced);
                advanced.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassAction");
                setup.Children.Add(advanced);
            }
            if (initial == PostTemplate.Favorites || initial == PostTemplate.Collage)
                PopulateGames(Section(left, "Games", "ReliquaryPixelLibrary"), selection);

            includeTime = Option("Include playtime", true);
            includeScore = Option("Include personal score", game?.UserScore.HasValue == true);
            includeDate = Option("Include completion date", true);
            completionOptions.Children.Add(includeTime);
            completionOptions.Children.Add(includeScore);
            completionOptions.Children.Add(includeDate);
            completionDate.Margin = new Thickness(0, 4, 0, 4);
            StyleInput(completionDate);
            AutomationProperties.SetName(completionDate, "Completion date for this post");
            completionDate.SelectedDate = game == null ? null : journal.CompletionFor(game)?.AtUtc.ToLocalTime().Date;
            completionDate.SelectedDateChanged += (_, __) => QueuePreview();
            completionOptions.Children.Add(completionDate);
            setup.Children.Add(completionOptions);

            message = JournalUi.Label("");
            message.Margin = new Thickness(8, 5, 8, 0);
            message.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
            completionDate.DateValidationError += (_, args) =>
            {
                args.ThrowException = false;
                message.Text = "Choose a date from the calendar or clear the date field.";
            };
            var captionSection = Section(left, "Caption", "ReliquaryPixelScroll");
            caption = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MinHeight = 70, MaxHeight = 138,
                Margin = new Thickness(0, 4, 0, 6), Padding = new Thickness(5) };
            AutomationProperties.SetName(caption, "Editable caption to copy");
            StyleInput(caption);
            captionSection.Children.Add(caption);

            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            save = JournalUi.Button("Save PNG", Save);
            copy = JournalUi.Button("Copy caption", CopyCaption);
            copyImage = JournalUi.Button("Copy image", CopyImage);
            copyImage.SetResourceReference(Control.BackgroundProperty, "ReliquarySelectionBrush");
            buttons.Children.Add(copy);
            buttons.Children.Add(copyImage);
            buttons.Children.Add(save);
            var close = JournalUi.Button("Close", () => window.Close());
            close.IsCancel = true;
            buttons.Children.Add(close);
            foreach (Button button in buttons.Children)
                button.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassAction");
            DockPanel.SetDock(buttons, Dock.Bottom);
            right.Children.Add(buttons);
            DockPanel.SetDock(message, Dock.Bottom);
            right.Children.Add(message);
            dimensions = JournalUi.Label("");
            dimensions.SetResourceReference(TextBlock.FontFamilyProperty, "ReliquaryActionFont");
            dimensions.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            dimensions.HorizontalAlignment = HorizontalAlignment.Center;
            dimensions.Margin = new Thickness(0, 4, 0, 0);
            DockPanel.SetDock(dimensions, Dock.Bottom);
            right.Children.Add(dimensions);
            preview = new Image { Stretch = Stretch.Uniform };
            AutomationProperties.SetName(preview, "Post image preview");
            var frame = new Border { Child = preview, BorderThickness = new Thickness(1), Padding = new Thickness(6) };
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryWellBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassFrameBrush");
            right.Children.Add(frame);
            window.Content = layout;
            initializing = false;
            RefreshPreview();
        }

        public void Show() => window.ShowDialog();

        private void OpenAdvanced()
        {
            var ids = chosen.Concat(candidates.Select(game => game.Id)).Distinct().ToArray();
            var source = (PostArtwork)((ComboBoxItem)artwork.SelectedItem).Tag;
            new AdvancedCollage(api, renderer, window, ids, source, format?.SelectedIndex == 1,
                includeTitles?.IsChecked != false).Show();
        }

        internal static StackPanel Section(Panel parent, string heading, string glyph)
        {
            var section = new DockPanel { LastChildFill = true };
            var frame = new Border { Child = section, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8) };
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryPlateBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            parent.Children.Add(frame);

            var header = new Grid();
            DockPanel.SetDock(header, Dock.Top);
            section.Children.Add(header);
            var texture = new Border { IsHitTestVisible = false, BorderThickness = new Thickness(0, 0, 0, 1) };
            texture.SetResourceReference(Border.BackgroundProperty, "ReliquarySlateGrainBrush");
            texture.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            header.Children.Add(texture);
            var titleRow = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
            var icon = new System.Windows.Shapes.Path { Width = 13, Height = 13, Margin = new Thickness(0, 0, 6, 0) };
            icon.SetResourceReference(System.Windows.Shapes.Path.DataProperty, glyph);
            icon.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryPanelIcon");
            DockPanel.SetDock(icon, Dock.Left);
            titleRow.Children.Add(icon);
            var title = JournalUi.Label(heading);
            title.SetResourceReference(TextBlock.FontFamilyProperty, "ReliquaryActionFont");
            title.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            titleRow.Children.Add(title);
            header.Children.Add(titleRow);

            var body = new StackPanel { Margin = new Thickness(8, 5, 8, 6) };
            section.Children.Add(body);
            return body;
        }

        internal static ComboBox StyledCombo(string name)
        {
            var combo = new ComboBox { MinHeight = 30, Margin = new Thickness(0, 3, 0, 7) };
            combo.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassCombo");
            AutomationProperties.SetName(combo, name);
            return combo;
        }

        internal static void StyleInput(Control input)
        {
            input.BorderThickness = new Thickness(1);
            input.SetResourceReference(Control.BackgroundProperty, "ReliquaryMeterWellBrush");
            input.SetResourceReference(Control.BorderBrushProperty, "ReliquaryBrassFrameBrush");
            input.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        }

        private void PopulateGames(StackPanel left, Guid[] selection)
        {
            var favorites = selection == null;
            if (favorites)
                candidates.AddRange(api.Database.Games.Where(game => game.Favorite && !game.Hidden)
                    .OrderByDescending(game => game.LastActivity).ThenBy(game => game.Name));
            else
                candidates.AddRange(selection.Select(journal.Find).Where(game => game?.Hidden == false));
            chosen.AddRange(candidates.Take(GameLimit).Select(game => game.Id));

            left.Children.Add(JournalUi.Label(favorites ? "Choose up to six favorites" : "Choose up to six games from your selection"));
            var search = new TextBox { Margin = new Thickness(0, 4, 0, 3), Padding = new Thickness(4) };
            StyleInput(search);
            AutomationProperties.SetName(search, favorites ? "Search your favorite games" : "Search selected games");
            left.Children.Add(search);
            available = StyledCombo("Games available to add");
            available.DisplayMemberPath = "Name";
            available.MaxDropDownHeight = 250;
            left.Children.Add(available);
            addGame = JournalUi.Button(favorites ? "Add favorite" : "Add game", () =>
            {
                if (available.SelectedItem is Game game && chosen.Count < GameLimit && !chosen.Contains(game.Id))
                {
                    chosen.Add(game.Id);
                    UpdateChoices(search.Text, game.Id);
                }
            });
            left.Children.Add(addGame);
            AutomationProperties.SetName(chosenList, "Games on the post in display order");
            StyleInput(chosenList);
            left.Children.Add(chosenList);
            var order = new WrapPanel();
            order.Children.Add(JournalUi.Button("Move up", () => MoveGame(-1, search.Text)));
            order.Children.Add(JournalUi.Button("Move down", () => MoveGame(1, search.Text)));
            order.Children.Add(JournalUi.Button("Remove", () =>
            {
                if (chosenList.SelectedItem is Game game && chosen.Remove(game.Id))
                {
                    UpdateChoices(search.Text, null);
                }
            }));
            addGame.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassAction");
            foreach (Button button in order.Children)
                button.SetResourceReference(FrameworkElement.StyleProperty, "ReliquaryBrassAction");
            left.Children.Add(order);
            search.TextChanged += (_, __) => UpdateAvailable(search.Text);
            UpdateChoices("", chosen.Count > 0 ? (Guid?)chosen[0] : null);
        }

        private void MoveGame(int direction, string term)
        {
            if (!(chosenList.SelectedItem is Game game)) return;
            var index = chosen.IndexOf(game.Id);
            var target = index + direction;
            if (index >= 0 && target >= 0 && target < chosen.Count)
            {
                chosen.RemoveAt(index);
                chosen.Insert(target, game.Id);
                UpdateChoices(term, game.Id);
            }
        }

        private void UpdateChoices(string term, Guid? selection)
        {
            var ordered = chosen.Select(journal.Find).Where(game => game != null).ToList();
            chosenList.ItemsSource = ordered;
            chosenList.SelectedItem = ordered.Find(game => game.Id == selection);
            UpdateAvailable(term);
            QueuePreview();
        }

        private void UpdateAvailable(string term)
        {
            var remaining = candidates.Where(game => !chosen.Contains(game.Id) &&
                (game.Name ?? "").IndexOf(term.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0).ToList();
            available.ItemsSource = remaining;
            available.SelectedIndex = remaining.Count > 0 ? 0 : -1;
            addGame.IsEnabled = chosen.Count < GameLimit && remaining.Count > 0;
        }

        private CheckBox Option(string label, bool value)
        {
            var option = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(0, 3, 0, 3) };
            option.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            option.SetResourceReference(Control.BorderBrushProperty, "ReliquaryBrassFrameBrush");
            option.Checked += (_, __) => QueuePreview();
            option.Unchecked += (_, __) => QueuePreview();
            return option;
        }

        private void QueuePreview()
        {
            if (initializing || queued || closed) return;
            queued = true;
            window.Dispatcher.BeginInvoke(new Action(() =>
            {
                queued = false;
                if (!closed) RefreshPreview();
            }));
        }

        private void RefreshPreview()
        {
            var template = ((ComboBoxItem)templates.SelectedItem)?.Tag is PostTemplate selected ? selected : initialTemplate;
            var completion = template == PostTemplate.Completion;
            completionOptions.Visibility = completion ? Visibility.Visible : Visibility.Collapsed;
            completionDate.IsEnabled = includeDate.IsChecked == true;
            var card = CreateCard(template);
            rendered = card == null ? null : renderer.Draw(card);
            dimensions.Text = rendered == null ? "" : $"{rendered.PixelWidth} × {rendered.PixelHeight} PNG";
            preview.Source = rendered;
            save.IsEnabled = rendered != null;
            copy.IsEnabled = rendered != null;
            copyImage.IsEnabled = rendered != null;
            var generated = card?.Caption() ?? "";
            if (template != lastTemplate || caption.Text == lastCaption) caption.Text = generated;
            lastTemplate = template;
            lastCaption = generated;
        }

        private PostCard CreateCard(PostTemplate template)
        {
            message.Text = "";
            var card = new PostCard { Template = template, Artwork = (PostArtwork)((ComboBoxItem)artwork.SelectedItem).Tag };
            if (template == PostTemplate.Recap)
            {
                var period = (StatisticsPeriod)((ComboBoxItem)templates.SelectedItem).Tag;
                if (!recaps.TryGetValue(period, out var data))
                {
                    data = recap(period);
                    recaps.Add(period, data);
                }
                card.Recap = data;
                recapSummary.Text = data.DateRange + Environment.NewLine + data.Coverage;
                return card;
            }
            if (template == PostTemplate.Favorites || template == PostTemplate.Collage)
            {
                var favorites = template == PostTemplate.Favorites;
                card.Games = chosen.Select(journal.Find).Where(game => game?.Hidden == false && (!favorites || game.Favorite)).ToArray();
                card.Portrait = format?.SelectedIndex == 1;
                card.IncludeTitles = includeTitles?.IsChecked != false;
                if (!card.IncludeTitles && card.Artwork == PostArtwork.None)
                {
                    message.Text = "Choose an image source or turn on game titles.";
                    return null;
                }
                if (card.Games.Length > 0) return card;
                message.Text = favorites ? "Add a game to your Playnite Favorites, then select it here." :
                    "Add at least one game from your selection to the collage.";
                return null;
            }

            var selected = journal.Find(singleGameId.Value);
            if (selected == null)
            {
                message.Text = "This game is no longer in your library.";
                return null;
            }

            card.Games = new[] { selected };
            var rating = selected.UserScore >= 0 && selected.UserScore <= 100 ? selected.UserScore : null;
            if (template == PostTemplate.Rating)
            {
                card.Score = rating;
                if (card.Score.HasValue) return card;
                message.Text = "Set a personal score in the game journal to create this card.";
                return null;
            }

            var snapshot = journal.CompletionFor(selected);
            if (snapshot == null && !journal.Tracks(selected.CompletionStatusId))
            {
                message.Text = "Set the game to Beaten or Completed in Playnite. You can choose other completion statuses under Extensions → Cobblestone → Completion tracking.";
                return null;
            }

            card.Status = journal.StatusName(selected.CompletionStatusId);
            if (includeScore.IsChecked == true) card.Score = rating;
            if (includeDate.IsChecked == true) card.CompletionDate = completionDate.SelectedDate;
            if (includeTime.IsChecked == true)
            {
                card.Playtime = snapshot?.ElapsedSeconds ?? selected.Playtime;
                card.AtCompletion = snapshot?.ElapsedSeconds.HasValue == true;
            }
            return card;
        }

        private void Save()
        {
            if (rendered == null) return;
            var file = api.Dialogs.SaveFile("PNG image (*.png)|*.png", true);
            if (string.IsNullOrWhiteSpace(file)) return;
            try
            {
                PostCardRenderer.Save(rendered, file);
                message.Text = "Saved your image.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                api.Dialogs.ShowErrorMessage("Cobblestone couldn’t save the PNG to that location.");
            }
        }

        private void CopyCaption()
        {
            try
            {
                Clipboard.SetText(caption.Text);
                message.Text = "Copied the caption.";
            }
            catch (ExternalException)
            {
                api.Dialogs.ShowErrorMessage("The clipboard is busy. You can select and copy the caption directly.");
            }
        }

        private void CopyImage()
        {
            if (rendered == null) return;
            using (var png = new MemoryStream())
            {
                var data = PostCardRenderer.ClipboardImage(rendered, png);
                try
                {
                    Clipboard.SetDataObject(data, true);
                    message.Text = "Image copied. Paste it into your post.";
                }
                catch (ExternalException)
                {
                    message.Text = "The clipboard is busy. Try Copy Image again or save the PNG.";
                }
            }
        }
    }
}
