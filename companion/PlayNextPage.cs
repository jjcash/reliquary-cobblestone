using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using EstimateRow = ReliquaryCobblestone.HowLongToBeatEstimates.EstimateRow;

namespace ReliquaryCobblestone
{
    internal sealed class PlayNextPage : UserControl, IDisposable
    {
        private readonly IPlayniteAPI api;
        private readonly UpNextQueue queue;
        private readonly Action<Game> reveal;
        private readonly Grid layout;
        private readonly CheckBox installed;
        private readonly CheckBox unplayed;
        private readonly ComboBox length;
        private readonly ComboBox lengthMethod;
        private readonly ComboBox budgetGoal;
        private readonly TextBox budgetMinutes;
        private readonly ComboBox genre;
        private readonly HowLongToBeatEstimates estimateStore;
        private readonly Dictionary<string, List<KeyValuePair<Guid, Button>>> queueButtons =
            new Dictionary<string, List<KeyValuePair<Guid, Button>>>();
        private Dictionary<Guid, EstimateRow> knownEstimates = new Dictionary<Guid, EstimateRow>();
        private bool estimatesUnavailable;
        private Game[] games = Array.Empty<Game>();
        private bool refreshing;
        private bool open;

        public PlayNextPage(IPlayniteAPI api, UpNextQueue queue, Action<Game> reveal, HowLongToBeatEstimates estimateStore)
        {
            this.api = api;
            this.queue = queue;
            this.reveal = reveal;
            this.estimateStore = estimateStore;
            layout = JournalUi.LoadLayout("PlayNext");
            Content = layout;
            installed = Get<CheckBox>("InstalledOnly");
            unplayed = Get<CheckBox>("UnplayedOnly");
            length = Get<ComboBox>("Length");
            lengthMethod = Get<ComboBox>("LengthMethod");
            budgetGoal = Get<ComboBox>("BudgetGoal");
            budgetMinutes = Get<TextBox>("BudgetMinutes");
            genre = Get<ComboBox>("Genre");
            lengthMethod.ItemsSource = new[] { "Duration tags", "Time budget" };
            lengthMethod.SelectedIndex = 0;
            budgetGoal.ItemsSource = EstimateRow.Labels;
            budgetGoal.SelectedIndex = 0;
            installed.Click += (_, __) => Render();
            unplayed.Click += (_, __) => Render();
            length.SelectionChanged += (_, __) => RefreshLength();
            lengthMethod.SelectionChanged += (_, __) =>
            {
                if (open && lengthMethod.SelectedIndex == 1) ReadEstimates();
                RefreshLength();
            };
            budgetGoal.SelectionChanged += (_, __) => RefreshLength();
            budgetMinutes.TextChanged += (_, __) => RefreshLength();
            genre.SelectionChanged += (_, __) => Render();
            Get<Button>("Refresh").Click += (_, __) => Refresh();
            SizeChanged += (_, args) => Get<UniformGrid>("Shelves").Columns = args.NewSize.Width >= 760 ? 2 : 1;
        }

        public void Open()
        {
            if (!open) queue.Changed += UpdateQueueButtons;
            open = true;
            Refresh();
        }

        public void Close()
        {
            queue.Changed -= UpdateQueueButtons;
            open = false;
        }

        public void Dispose() => Close();

        private void Refresh()
        {
            games = api.Database.Games.Where(game => !game.Hidden).ToArray();
            if (lengthMethod.SelectedIndex == 1) ReadEstimates();
            var genreIds = new HashSet<Guid>(games.SelectMany(game => game.GenreIds ?? Enumerable.Empty<Guid>()));
            var tagIds = new HashSet<Guid>(games.SelectMany(game => game.TagIds ?? Enumerable.Empty<Guid>()));
            var genres = (api.Database.Genres?.AsEnumerable() ?? Enumerable.Empty<Genre>())
                .Where(item => genreIds.Contains(item.Id) && !string.IsNullOrWhiteSpace(item.Name))
                .OrderBy(item => item.Name).Select(item => new Choice(item.Id, item.Name));
            var ranges = (api.Database.Tags?.AsEnumerable() ?? Enumerable.Empty<Tag>())
                .Where(item => tagIds.Contains(item.Id) && HowLongToBeatEstimates.IsDurationTag(item.Name))
                .Select(item => new Choice(item.Id, item.Name.Substring(HowLongToBeatEstimates.DurationTagPrefix.Length)))
                .OrderBy(item => item.Label, StringComparer.CurrentCultureIgnoreCase);
            refreshing = true;
            try
            {
                SetChoices(genre, new[] { new Choice(Guid.Empty, "All genres") }.Concat(genres).ToArray());
                SetChoices(length, ranges.ToArray());
            }
            finally { refreshing = false; }
            Message("");
            Render();
        }

        private static void SetChoices(ComboBox picker, Choice[] choices)
        {
            var selected = picker.SelectedValue as Guid?;
            picker.ItemsSource = choices;
            picker.IsEnabled = choices.Length > 0;
            if (selected.HasValue && choices.Any(choice => choice.Id == selected))
                picker.SelectedValue = selected.Value;
            else
                picker.SelectedIndex = choices.Length > 0 ? 0 : -1;
        }

        private void Render()
        {
            if (!open || refreshing) return;
            var pool = EligibleGames().ToArray();
            var chosenGenre = (genre.SelectedItem as Choice)?.Id ?? Guid.Empty;
            var thisYear = DateTime.Today.Year;
            RenderLength(pool);
            Draw("GenreResults", pool.Where(game => chosenGenre == Guid.Empty || game.GenreIds?.Contains(chosenGenre) == true)
                .OrderByDescending(game => game.UserScore).ThenByDescending(game => game.ReleaseDate?.Date).ThenBy(game => game.Name),
                game => chosenGenre == Guid.Empty ? "Library pick" : ((Choice)genre.SelectedItem).Label,
                "No games match this genre and the current filters.");
            Draw("RecentResults", pool.Where(game => game.ReleaseDate?.Year >= thisYear - 3 && game.ReleaseDate.Value.Date <= DateTime.Today)
                .OrderByDescending(game => game.ReleaseDate.Value.Date).ThenBy(game => game.Name),
                game => "Released " + game.ReleaseDate.Value.Year, "No games from the last four release years match.");
            Draw("OlderResults", pool.Where(game => game.ReleaseDate?.Year > 0 && game.ReleaseDate.Value.Year <= thisYear - 10)
                .OrderBy(game => game.ReleaseDate.Value.Date).ThenBy(game => game.Name),
                game => "Released " + game.ReleaseDate.Value.Year, "No games released at least ten calendar years ago match.");
            UpdateQueueButtons();
        }

        private IEnumerable<Game> EligibleGames() => games.Where(game =>
            !game.Hidden && (installed.IsChecked != true || game.IsInstalled) &&
            (unplayed.IsChecked != true || (game.PlayCount == 0 && game.Playtime == 0 && !game.LastActivity.HasValue)));

        private void ReadEstimates()
        {
            try
            {
                knownEstimates = estimateStore.Load().Estimates.ToDictionary(row => row.GameId);
                estimatesUnavailable = false;
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                knownEstimates.Clear();
                estimatesUnavailable = true;
                LogManager.GetLogger().Error(error, "Could not read time estimates for Play Next.");
            }
        }

        private void RefreshLength()
        {
            if (!open || refreshing) return;
            RenderLength(EligibleGames());
            UpdateQueueButtons();
        }

        private void RenderLength(IEnumerable<Game> pool)
        {
            var useBudget = lengthMethod.SelectedIndex == 1;
            length.Visibility = useBudget ? Visibility.Collapsed : Visibility.Visible;
            Get<WrapPanel>("BudgetControls").Visibility = useBudget ? Visibility.Visible : Visibility.Collapsed;
            var note = Get<TextBlock>("BudgetNote");
            note.Visibility = useBudget ? Visibility.Visible : Visibility.Collapsed;
            if (!useBudget)
            {
                var chosenRange = length.SelectedItem as Choice;
                Draw("LengthResults", chosenRange == null ? Enumerable.Empty<Game>() : pool
                    .Where(game => game.TagIds?.Contains(chosenRange.Id) == true).OrderBy(game => game.Name),
                    _ => "HowLongToBeat · " + chosenRange.Label,
                    chosenRange == null ? "Add HowLongToBeat duration tags to see picks by length." :
                    "No games match this time range and the current filters.");
                return;
            }

            note.Text = "Uses the full estimate for the selected goal.";
            if (!int.TryParse(budgetMinutes.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var minutes) || minutes <= 0)
            {
                Draw("LengthResults", Enumerable.Empty<Game>(), null, "Enter a whole number of minutes greater than zero.");
                return;
            }
            if (estimatesUnavailable)
            {
                Draw("LengthResults", Enumerable.Empty<Game>(), null,
                    "The saved estimates couldn’t be read. Import a fresh export in Statistics → HowLongToBeat.");
                return;
            }
            if (knownEstimates.Count == 0)
            {
                Draw("LengthResults", Enumerable.Empty<Game>(), null,
                    "Import estimates in Statistics → HowLongToBeat to find games that fit your budget.");
                return;
            }

            var goal = Math.Max(0, budgetGoal.SelectedIndex);
            var budget = (long)minutes * 60;
            var matches = pool.Where(game => knownEstimates.ContainsKey(game.Id))
                .Select(game => new { Game = game, Seconds = knownEstimates[game.Id].Seconds(goal) })
                .Where(row => row.Seconds > 0 && row.Seconds <= budget)
                .OrderByDescending(row => row.Seconds).ThenBy(row => row.Game.Name).ThenBy(row => row.Game.Id)
                .Select(row => row.Game);
            Draw("LengthResults", matches, game => EstimateRow.Labels[goal] + " · " +
                JournalUi.Duration((ulong)knownEstimates[game.Id].Seconds(goal)),
                "No games fit this time budget, goal, and the current filters.");
        }

        private void Draw(string section, IEnumerable<Game> matches, Func<Game, string> reason, string empty)
        {
            var panel = Get<StackPanel>(section);
            panel.Children.Clear();
            var buttons = new List<KeyValuePair<Guid, Button>>();
            queueButtons[section] = buttons;
            foreach (var game in matches.Take(4))
                panel.Children.Add(Row(game, reason(game), buttons));
            if (panel.Children.Count == 0) panel.Children.Add(JournalUi.Label(empty));
        }

        private Border Row(Game game, string reason, List<KeyValuePair<Guid, Button>> buttons)
        {
            var row = new DockPanel { Margin = new Thickness(5) };
            var art = new Image { Width = 42, Height = 50, Stretch = Stretch.Uniform,
                Margin = new Thickness(0, 0, 8, 0), Source = LocalArtwork.Read(api, game.CoverImage, 96, true) ??
                    layout.TryFindResource("DefaultGameCover") as ImageSource };
            row.Children.Add(art);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);
            row.Children.Add(actions);
            actions.Children.Add(ActionButton("Details", "Details for " + game.Name, () =>
            {
                var current = api.Database.Games[game.Id];
                if (current == null || current.Hidden) return;
                api.MainView.SwitchToLibraryView();
                api.MainView.ActiveDesktopView = DesktopView.Details;
                reveal(current);
            }));
            var add = ActionButton("Queue", "Add " + game.Name + " to Up Next", () =>
            {
                var current = api.Database.Games[game.Id];
                if (current == null || current.Hidden)
                {
                    Refresh();
                    Message("This game is no longer available.");
                    return;
                }
                Message(queue.Add(game.Id) ?? $"Added “{current.Name}” to Up Next.");
            });
            actions.Children.Add(add);
            buttons.Add(new KeyValuePair<Guid, Button>(game.Id, add));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = JournalUi.Label(game.Name);
            title.FontWeight = FontWeights.SemiBold;
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = game.Name;
            text.Children.Add(title);
            var caption = JournalUi.Label(reason + (game.IsInstalled ? " · Installed" : ""));
            caption.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            text.Children.Add(caption);
            row.Children.Add(text);
            var frame = new Border { Child = row, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 5) };
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryMeterWellBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            return frame;
        }

        private static Button ActionButton(string label, string description, Action click)
        {
            var button = JournalUi.Button(label, click);
            button.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
            button.Padding = new Thickness(6, 3, 6, 3);
            button.Margin = new Thickness(4, 0, 0, 0);
            button.ToolTip = description;
            AutomationProperties.SetName(button, description);
            return button;
        }

        private void UpdateQueueButtons()
        {
            if (!open) return;
            HashSet<Guid> queued;
            try { queued = new HashSet<Guid>(queue.Read()); }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                foreach (var pair in queueButtons.Values.SelectMany(group => group)) pair.Value.IsEnabled = false;
                Message("The saved Up Next queue couldn’t be read.");
                return;
            }
            foreach (var pair in queueButtons.Values.SelectMany(group => group))
            {
                var inQueue = queued.Contains(pair.Key);
                pair.Value.Content = inQueue ? "Queued" : "Queue";
                pair.Value.IsEnabled = !inQueue;
            }
        }

        private void Message(string message)
        {
            var feedback = Get<TextBlock>("Feedback");
            feedback.Text = message;
            feedback.Visibility = message.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private T Get<T>(string name) where T : class => (T)layout.FindName(name);

        private sealed class Choice
        {
            public Choice(Guid id, string label) { Id = id; Label = label; }
            public Guid Id { get; }
            public string Label { get; }
        }
    }
}
