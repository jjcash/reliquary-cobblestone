using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using PixelGlyph = System.Windows.Shapes.Path;

namespace ReliquaryCobblestone
{
    internal sealed partial class NoticeBoard : UserControl, IDisposable
    {
        private const int RecentLimit = 7;
        private readonly IPlayniteAPI api;
        private readonly Action<Game> reveal;
        private readonly GameJournal journal;
        private readonly Action<Game> createPost;
        private readonly CompanionPreferenceStore preferences;
        private readonly Grid layout;
        private readonly Button shuffle;
        private readonly Random random = new Random();
        private readonly List<Guid> picks = new List<Guid>();
        private readonly Dictionary<Tuple<string, Guid>, Button> detailsButtons = new Dictionary<Tuple<string, Guid>, Button>();
        private List<Game> pool = new List<Game>();
        private Tuple<string, Guid> returnTo;
        private int pendingUpdate;
        private bool dirty = true;
        private bool open;
        private bool? narrow;

        public NoticeBoard(IPlayniteAPI api, Action<Game> reveal, GameJournal journal, UpNextQueue upNext,
            PlaylistStore playlistStore, RoutineStore routineStore, HowLongToBeatEstimates estimates,
            CompanionPreferenceStore preferences, Action<Window> openSettings, Action<Game> createPost, Action returnToLibrary = null)
        {
            this.api = api;
            this.reveal = reveal;
            this.journal = journal;
            this.upNext = upNext;
            this.playlistStore = playlistStore;
            this.routineStore = routineStore;
            this.estimates = estimates;
            this.preferences = preferences;
            this.createPost = createPost;
            layout = JournalUi.LoadLayout("NoticeBoard");

            Content = layout;
            shuffle = Find<Button>("Shuffle");
            shuffle.Click += (_, __) => RenderPicks(true);
            Find<Button>("OpenSettings").Click += (_, __) => openSettings(Window.GetWindow(this));
            Find<Button>("OpenLibrary").Click += (_, __) => (returnToLibrary ?? api.MainView.SwitchToLibraryView)();
            Find<RadioButton>("InstalledPool").Checked += OnPoolChanged;
            Find<RadioButton>("UnplayedPool").Checked += OnPoolChanged;
            Find<RadioButton>("AddedPool").Checked += OnPoolChanged;
            SizeChanged += (_, args) => ApplyWidth(args.NewSize.Width);
            api.Database.Games.ItemCollectionChanged += OnCollectionChanged;
            api.Database.Games.ItemUpdated += OnGamesUpdated;
            upNext.Changed += RefreshUpNext;
            playlistStore.Changed += OnPlaylistsChanged;
            Find<ComboBox>("SpotlightChoice").SelectionChanged += OnSpotlightSelected;
            routineStore.Changed += InvalidateRoutineReminders;
            preferences.Changed += BoardPreferencesChanged;
            routineRollover = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
            routineRollover.Tick += (_, __) => { if (lastRoutineDate != routineStore.Today) ReadRoutineReminders(); };
            Find<Button>("ToggleRoutineReminders").Click += (_, __) =>
            {
                showAllReminders = !showAllReminders;
                RenderRoutineReminders();
            };
        }

        public void Open()
        {
            open = true;
            ApplyBoardPreferences();
            LoadPickEstimates();
            ReadRoutineReminders();
            routineRollover.Start();
            ReadSpotlight();
            if (dirty)
            {
                UpdateShelves();
            }
            else
            {
                RenderPicks(false);
                RenderUpNext();
                RenderSpotlightGames();
            }

            if (returnTo != null)
            {
                var target = returnTo;
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
                {
                    if (open && detailsButtons.TryGetValue(target, out var button))
                    {
                        button.BringIntoView();
                        Keyboard.Focus(button);
                    }
                }));
            }
        }

        public void Close()
        {
            open = false;
            routineRollover.Stop();
        }

        public void Dispose()
        {
            Close();
            api.Database.Games.ItemCollectionChanged -= OnCollectionChanged;
            api.Database.Games.ItemUpdated -= OnGamesUpdated;
            upNext.Changed -= RefreshUpNext;
            playlistStore.Changed -= OnPlaylistsChanged;
            routineStore.Changed -= InvalidateRoutineReminders;
            preferences.Changed -= BoardPreferencesChanged;
        }

        private void OnCollectionChanged(object sender, ItemCollectionChangedEventArgs<Game> args)
        {
            InvalidateShelves();
            InvalidateRoutineReminders();
        }

        private void OnGamesUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            if (args.UpdatedItems.Any(item => item.OldData == null || item.NewData == null ||
                item.OldData.Hidden != item.NewData.Hidden || item.OldData.Name != item.NewData.Name))
                InvalidateRoutineReminders();
            if (args.UpdatedItems.Any(update =>
            {
                var before = update.OldData;
                var after = update.NewData;
                return before == null || after == null || before.Hidden != after.Hidden ||
                    before.IsInstalled != after.IsInstalled || before.Name != after.Name ||
                    before.IsLaunching != after.IsLaunching || before.IsRunning != after.IsRunning ||
                    before.IsInstalling != after.IsInstalling || before.IsUninstalling != after.IsUninstalling ||
                    before.LastActivity != after.LastActivity || before.Added != after.Added ||
                    before.PluginId != after.PluginId || before.SourceId != after.SourceId ||
                    before.Playtime != after.Playtime || before.PlayCount != after.PlayCount ||
                    before.CompletionStatusId != after.CompletionStatusId || before.Notes != after.Notes ||
                    !Equals(before.ReleaseDate, after.ReleaseDate) ||
                    !(before.GenreIds ?? Enumerable.Empty<Guid>()).SequenceEqual(after.GenreIds ?? Enumerable.Empty<Guid>()) ||
                    !(before.PlatformIds ?? Enumerable.Empty<Guid>()).SequenceEqual(after.PlatformIds ?? Enumerable.Empty<Guid>()) ||
                    before.Icon != after.Icon || before.CoverImage != after.CoverImage ||
                    before.BackgroundImage != after.BackgroundImage;
            }))
            {
                InvalidateShelves();
            }
        }

        private void InvalidateShelves()
        {
            if (Interlocked.Exchange(ref pendingUpdate, 1) == 0 && !Dispatcher.HasShutdownStarted)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    Interlocked.Exchange(ref pendingUpdate, 0);
                    dirty = true;
                    if (open)
                    {
                        UpdateShelves();
                    }
                }));
            }
        }

        private void OnPoolChanged(object sender, RoutedEventArgs args)
        {
            picks.Clear();
            UpdateShelves();
        }

        private void UpdateShelves()
        {
            var games = api.Database.Games.Where(game => !game.Hidden).ToList();
            var played = games.Where(game => game.LastActivity.HasValue)
                .OrderByDescending(game => game.LastActivity).ThenBy(game => game.Id).ToList();
            var added = games.Where(game => game.Added.HasValue)
                .OrderByDescending(game => game.Added).ThenBy(game => game.Id).ToList();

            if (Find<RadioButton>("UnplayedPool").IsChecked == true)
            {
                pool = games.Where(game => game.Playtime == 0 && game.PlayCount == 0 && !game.LastActivity.HasValue).ToList();
            }
            else if (Find<RadioButton>("AddedPool").IsChecked == true)
            {
                pool = added.Take(24).ToList();
            }
            else
            {
                pool = games.Where(game => game.IsInstalled).ToList();
            }

            var focused = detailsButtons.FirstOrDefault(entry => entry.Value.IsKeyboardFocused).Key;
            detailsButtons.Clear();
            RenderPicks(false);
            RenderContinue(played.FirstOrDefault(game => game.IsInstalled));
            RenderMilestone();
            RenderUpNext();
            RenderSpotlightGames();
            RenderRecent("Played", played.Take(RecentLimit), game => game.LastActivity,
                "Games will appear here after you play them.", true);
            RenderRecent("Added", added.Take(RecentLimit), game => game.Added,
                "Games will appear here when you add them to Playnite.");
            if (focused != null && detailsButtons.TryGetValue(focused, out var button))
            {
                Keyboard.Focus(button);
            }

            dirty = false;
        }

        private void RenderPicks(bool shufflePicks)
        {
            var content = Find<StackPanel>("PicksContent");
            var shuffleCount = Math.Min(3, pool.Count);
            var byId = pool.ToDictionary(game => game.Id);
            picks.RemoveAll(id => !byId.ContainsKey(id));
            var previous = new HashSet<Guid>(picks);
            if (shufflePicks)
            {
                picks.Clear();
            }

            var candidates = pool.Where(game => !previous.Contains(game.Id)).ToList();
            while (picks.Count < shuffleCount && candidates.Count > 0)
            {
                var index = random.Next(candidates.Count);
                picks.Add(candidates[index].Id);
                candidates[index] = candidates[candidates.Count - 1];
                candidates.RemoveAt(candidates.Count - 1);
            }

            picks.AddRange(previous.Take(shuffleCount - picks.Count));
            foreach (var key in detailsButtons.Keys.Where(key => key.Item1 == "Picks").ToArray())
            {
                detailsButtons.Remove(key);
            }

            content.Children.Clear();
            shuffle.IsEnabled = pool.Count > 3;
            if (picks.Count == 0)
            {
                content.Children.Add(Body("No games in this selection. Choose another group or open the Library."));
                return;
            }

            var grid = new UniformGrid { Columns = PickColumns(content.ActualWidth) };
            grid.SizeChanged += (_, args) =>
            {
                if (args.WidthChanged) grid.Columns = PickColumns(args.NewSize.Width);
            };
            foreach (var id in picks) grid.Children.Add(PickCard(byId[id]));

            content.Children.Add(grid);
        }

        private int PickColumns(double width) => Math.Min(picks.Count, width > 0 && width < 340 ? 1 : width > 0 && width < 460 ? 2 : 3);

        private void RenderContinue(Game game)
        {
            var content = Find<StackPanel>("ContinueContent");
            content.Children.Clear();
            if (game == null)
            {
                content.Children.Add(Body("Play an installed game and you’ll be able to resume it here."));
                return;
            }

            var art = string.IsNullOrWhiteSpace(game.BackgroundImage) ? game.CoverImage : game.BackgroundImage;
            content.Children.Add(Artwork(art, "ReliquaryDefaultBackground", CompactBoard ? 140 : 180, 720));
            var title = Heading(game.Name, 20);
            title.Margin = new Thickness(0, 8, 0, 3);
            content.Children.Add(title);
            content.Children.Add(ContinueStats(game));
            var excerpt = JournalUi.Excerpt(game.Notes).Replace("\r", " ").Replace("\n", " ");
            if (excerpt.Length > 0)
            {
                var resumeNote = Body("Where I left off · " + excerpt);
                resumeNote.TextWrapping = TextWrapping.NoWrap;
                resumeNote.TextTrimming = TextTrimming.CharacterEllipsis;
                resumeNote.ToolTip = resumeNote.Text;
                resumeNote.Margin = new Thickness(2, 6, 2, 1);
                content.Children.Add(resumeNote);
            }

            var actions = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
            var play = ActionButton("Play", "Play " + game.Name, () =>
            {
                var latest = api.Database.Games[game.Id];
                if (latest?.IsInstalled == true && !latest.Hidden)
                {
                    api.StartGame(latest.Id);
                }
            }, true);
            play.SetResourceReference(Control.BackgroundProperty, "ReliquarySelectionBrush");
            play.SetResourceReference(Control.BorderBrushProperty, "ReliquaryBrassLightBrush");
            play.Margin = new Thickness(2, 0, 2, 0);
            actions.Children.Add(play);
            var details = Details(game, "Continue", true);
            details.Margin = play.Margin;
            actions.Children.Add(details);
            content.Children.Add(actions);
        }

        private void RenderMilestone()
        {
            var panel = Find<Border>("Milestone");
            var content = Find<DockPanel>("MilestoneContent");
            content.Children.Clear();
            var record = journal.LatestMilestone();
            var game = record == null ? null : journal.Find(record.GameId);
            panel.Visibility = PanelVisibility(NoticePanel.Milestone, game != null);
            if (game == null) return;

            var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
            buttons.Children.Add(Details(game, "Milestone"));
            var share = ActionButton("Create Post", "Create a completion post for " + game.Name, () => createPost(game));
            share.Margin = new Thickness(5, 0, 0, 0);
            buttons.Children.Add(share);
            DockPanel.SetDock(buttons, Dock.Right);
            content.Children.Add(buttons);
            var summary = Body(journal.StatusName(record.StatusId) + " · " + game.Name + " · " + record.AtUtc.ToLocalTime().ToString("d"));
            summary.SetResourceReference(TextBlock.FontFamilyProperty, "ReliquaryActionFont");
            summary.VerticalAlignment = VerticalAlignment.Center;
            summary.Margin = new Thickness(0, 0, 8, 0);
            content.Children.Add(summary);
        }

        private UniformGrid ContinueStats(Game game)
        {
            var statuses = api.Database.CompletionStatuses;
            var status = statuses?[game.CompletionStatusId]?.Name;
            var platformIds = game.PlatformIds ?? Enumerable.Empty<Guid>();
            var platforms = string.Join(", ", platformIds.Select(id => api.Database.Platforms?[id]?.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name)));
            var stats = new UniformGrid { Columns = 3, Margin = new Thickness(0, 2, 0, 0) };
            stats.SizeChanged += (_, args) => stats.Columns = args.NewSize.Width < 340 ? 2 : 3;
            stats.Children.Add(Stat("Last played", DateLabel(game.LastActivity), "ReliquaryGlyphDate"));
            stats.Children.Add(Stat("Total playtime", TimeLabel(game.Playtime), "ReliquaryGlyphTime"));
            stats.Children.Add(Stat("Play count", game.PlayCount.ToString("N0", CultureInfo.CurrentCulture), "ReliquaryGlyphCount"));
            stats.Children.Add(Stat("Status", status, "ReliquaryGlyphStatus"));
            stats.Children.Add(Stat("Platform", platforms, "ReliquaryGlyphPlatform"));
            stats.Children.Add(Stat("Library", LibraryLabel(game), "ReliquaryGlyphLibrary"));
            return stats;
        }

        private static Border Stat(string label, string value, string icon)
        {
            var display = string.IsNullOrWhiteSpace(value) ? "—" : value;
            var glyph = new PixelGlyph
            {
                Width = 13, Height = 13, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0), StrokeThickness = 1.1
            };
            glyph.SetResourceReference(PixelGlyph.DataProperty, icon);
            glyph.SetResourceReference(PixelGlyph.StrokeProperty, "ReliquaryBrassLightBrush");
            DockPanel.SetDock(glyph, Dock.Left);

            var text = new StackPanel();
            var caption = Body(label);
            caption.FontSize = 11;
            caption.TextWrapping = TextWrapping.NoWrap;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(caption);
            var number = new TextBlock
            {
                Text = display, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis
            };
            number.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            text.Children.Add(number);
            var contents = new DockPanel { Margin = new Thickness(7, 4, 7, 4) };
            contents.Children.Add(glyph);
            contents.Children.Add(text);
            var layers = new Grid();
            var grain = new Border { IsHitTestVisible = false };
            grain.SetResourceReference(Border.BackgroundProperty, "ReliquarySlateGrainBrush");
            layers.Children.Add(grain);
            layers.Children.Add(contents);
            var frame = new Border
            {
                Margin = new Thickness(2, 2, 2, 1), BorderThickness = new Thickness(1), Child = layers,
                ToolTip = label + " · " + display
            };
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryPlateBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryRimBrush");
            return frame;
        }

        private void RenderRecent(string shelf, IEnumerable<Game> games, Func<Game, DateTime?> date, string empty,
            bool showTime = false)
        {
            var content = Find<StackPanel>(shelf + "Content");
            content.Children.Clear();
            foreach (var game in games)
            {
                var row = new Grid { Margin = new Thickness(4, 3, 4, 3) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5, GridUnitType.Star) });
                var iconSize = CompactBoard ? 32 : 38;
                var art = Artwork(game.Icon, "DefaultGameIcon", iconSize, 96);
                art.Width = iconSize;
                art.Margin = new Thickness(0, 0, 8, 0);
                row.Children.Add(art);

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = Heading(game.Name, 13);
                title.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.ToolTip = game.Name;
                text.Children.Add(title);
                var gameDate = DateLabel(date(game));
                var library = LibraryLabel(game);
                var playtime = TimeLabel(game.Playtime);
                var description = Body(gameDate + " · " + library + (showTime ? " · " + playtime + " total" : ""));
                description.TextWrapping = TextWrapping.NoWrap;
                description.TextTrimming = TextTrimming.CharacterEllipsis;
                description.ToolTip = description.Text;
                text.Children.Add(description);
                Grid.SetColumn(text, 1);
                row.Children.Add(text);

                var fields = new List<FrameworkElement>
                {
                    RecentField(showTime ? "Last played" : "Date added", gameDate, "ReliquaryGlyphDate"),
                    RecentField("Library", library, "ReliquaryGlyphLibrary")
                };
                if (showTime)
                {
                    fields.Insert(1, RecentField("Total playtime", playtime, "ReliquaryGlyphTime"));
                }

                foreach (var field in fields)
                {
                    Grid.SetColumn(field, row.ColumnDefinitions.Count);
                    row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
                    row.Children.Add(field);
                }

                var details = Details(game, shelf);
                details.Margin = new Thickness(8, 0, 0, 0);
                details.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(details, row.ColumnDefinitions.Count);
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(details);

                row.SizeChanged += (_, args) =>
                {
                    if (!args.WidthChanged)
                    {
                        return;
                    }

                    var showColumns = args.NewSize.Width >= (showTime ? 570 : 450);
                    description.Visibility = showColumns ? Visibility.Collapsed : Visibility.Visible;
                    foreach (var field in fields)
                    {
                        row.ColumnDefinitions[Grid.GetColumn(field)].Width = showColumns
                            ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
                        field.Visibility = showColumns ? Visibility.Visible : Visibility.Collapsed;
                    }
                };

                var strip = new Border { Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(1), Child = row };
                strip.SetResourceReference(Border.BackgroundProperty, "ReliquaryMeterWellBrush");
                strip.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
                content.Children.Add(strip);
            }

            if (content.Children.Count == 0)
            {
                content.Children.Add(Body(empty));
            }
        }

        private static FrameworkElement RecentField(string label, string value, string icon)
        {
            var glyph = new PixelGlyph
            {
                Width = 12, Height = 12, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0), StrokeThickness = 1
            };
            glyph.SetResourceReference(PixelGlyph.DataProperty, icon);
            glyph.SetResourceReference(PixelGlyph.StrokeProperty, "ReliquaryBrassLightBrush");
            DockPanel.SetDock(glyph, Dock.Left);
            var text = Body(value);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            AutomationProperties.SetName(text, label + " " + value);
            var field = new DockPanel
            {
                Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = label + " · " + value
            };
            field.Children.Add(glyph);
            field.Children.Add(text);
            return field;
        }

        private Button Details(Game game, string shelf, bool large = false)
        {
            var destination = Tuple.Create(shelf, game.Id);
            var button = ActionButton("Details", "Details for " + game.Name, () =>
            {
                var latest = api.Database.Games[game.Id];
                if (latest != null && !latest.Hidden)
                {
                    returnTo = destination;
                    api.MainView.SwitchToLibraryView();
                    api.MainView.ActiveDesktopView = DesktopView.Details;
                    reveal(latest);
                }
            }, large);
            detailsButtons[destination] = button;
            return button;
        }

        private Button ActionButton(string label, string accessibleName, Action action, bool large = false)
        {
            var button = new Button { Content = label, Style = (Style)layout.FindResource(large ? "NoticeLargeAction" : "NoticeAction") };
            if (large && CompactBoard) button.Height = 32;
            AutomationProperties.SetName(button, accessibleName);
            button.Click += (_, __) => action();
            return button;
        }

        private Border Artwork(string relativePath, string fallback, double height, int decodeWidth,
            Stretch stretch = Stretch.UniformToFill)
        {
            ImageSource source = LocalArtwork.Read(api, relativePath, decodeWidth, true);
            var frame = new Border { Height = height, BorderThickness = new Thickness(1), ClipToBounds = true };
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryRimBrush");
            if (source == null)
            {
                source = layout.TryFindResource(fallback) as ImageSource;
                RenderOptions.SetBitmapScalingMode(frame, BitmapScalingMode.NearestNeighbor);
            }

            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryWellBrush");
            if (source != null)
            {
                frame.Background = new ImageBrush(source) { Stretch = stretch };
            }

            return frame;
        }

        private void ApplyWidth(double width)
        {
            ArrangeQueueSections(width);
            var filters = Find<WrapPanel>("PickPools");
            Grid.SetRow(filters, width < 600 ? 1 : 0);
            Grid.SetColumnSpan(filters, width < 600 ? 2 : 1);
            var compact = width < 770;
            if (compact == narrow)
            {
                return;
            }

            narrow = compact;
            Find<ColumnDefinition>("BoardRight").Width = compact ? new GridLength(0) : new GridLength(3, GridUnitType.Star);
            Grid.SetRow(Find<Grid>("BoardQueues"), compact ? 2 : 1);
            var sections = new[] { "PicksSection", "ContinueSection", "PlayedSection", "AddedSection" };
            for (var index = 0; index < sections.Length; index++)
            {
                var section = Find<FrameworkElement>(sections[index]);
                var column = compact ? 0 : index % 2;
                var pairedIndex = index % 2 == 0 ? index + 1 : index - 1;
                var fullWidth = compact || Find<FrameworkElement>(sections[pairedIndex]).Visibility != Visibility.Visible;
                Grid.SetColumn(section, fullWidth ? 0 : column);
                Grid.SetColumnSpan(section, fullWidth ? 2 : 1);
                var row = compact ? index : index / 2;
                Grid.SetRow(section, index < 2 ? row : row + 1);
                section.Margin = new Thickness(fullWidth || column == 0 ? 0 : 6, 0,
                    fullWidth || column == 1 ? 0 : 6, (compact ? index < 3 : index < 2) ? PanelGap : 0);
            }
        }

        private void ArrangeQueueSections(double width)
        {
            var sections = new[] { Find<ContentControl>("SpotlightSection"), Find<ContentControl>("UpNextSection"),
                Find<ContentControl>("RoutineReminderSection") }.Where(section => section.Visibility == Visibility.Visible).ToArray();
            Find<Grid>("BoardQueues").Visibility = sections.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var capacity = width >= 1550 ? 3 : width >= 1050 ? 2 : 1;
            for (var index = 0; index < sections.Length; index++)
            {
                var row = index / capacity;
                var column = index % capacity;
                var columns = Math.Min(capacity, sections.Length - row * capacity);
                var span = 6 / columns;
                Grid.SetRow(sections[index], row);
                Grid.SetColumn(sections[index], column * span);
                Grid.SetColumnSpan(sections[index], span);
                sections[index].Margin = new Thickness(column > 0 ? 6 : 0, 0, column + 1 < columns ? 6 : 0,
                    (row + 1) * capacity < sections.Length ? PanelGap : 0);
            }
        }

        private TextBlock Heading(string value, double size) => new TextBlock
        {
            Text = value,
            Style = (Style)layout.FindResource("NoticeHeading"),
            FontSize = size
        };

        private static TextBlock Body(string value)
        {
            var text = new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            return text;
        }

        private string LibraryLabel(Game game) => game.PluginId == Guid.Empty
            ? "Playnite"
            : api.Addons.Plugins.OfType<LibraryPlugin>().FirstOrDefault(plugin => plugin.Id == game.PluginId)?.Name
              ?? game.Source?.Name ?? "Unknown library";

        private static string DateLabel(DateTime? date) => date?.ToString("d", CultureInfo.CurrentCulture) ?? "Unknown date";

        private static string TimeLabel(ulong seconds) => JournalUi.Duration(seconds);

        private T Find<T>(string key) where T : class => (T)layout.FindName(key);
    }
}
