using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class SearchEntry
    {
        public string Name { get; }
        public string Detail { get; }
        public Geometry Glyph { get; }
        public Guid? GameId { get; }
        public bool QueuesGame { get; }
        public Action Run { get; }

        private SearchEntry(string name, string detail, string glyph, Guid? id, bool queuesGame, Action run)
        {
            Name = name;
            Detail = detail;
            Glyph = Application.Current.TryFindResource(glyph) as Geometry;
            GameId = id;
            QueuesGame = queuesGame;
            Run = run;
        }

        public static SearchEntry Tool(string name, string detail, string glyph, Action run) =>
            new SearchEntry(name, detail, glyph, null, false, run);

        public static SearchEntry GameAction(string name, string detail, Guid id) =>
            new SearchEntry(name, detail, "ReliquaryPixelNext", id, true, null);

        public static SearchEntry FromGame(Game game, string library) =>
            new SearchEntry(game.Name, string.Join(" · ", library, game.IsInstalled ? "Installed" : "Not installed"),
                game.Favorite ? "ReliquaryPixelStar" : "ReliquaryPixelLibrary", game.Id, false, null);

    }

    internal sealed class QuickSearch
    {
        private const int ResultLimit = 36;
        private const CompareOptions MatchOptions = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        private readonly IPlayniteAPI api;
        private readonly UpNextQueue queue;
        private readonly Action<Game> reveal;
        private readonly SearchEntry[] games;
        private readonly SearchEntry[] recent;
        private readonly SearchEntry[] tools;
        private readonly CompareInfo match = CultureInfo.CurrentCulture.CompareInfo;
        private readonly Window window;
        private readonly TextBox query;
        private readonly ListBox results;
        private readonly TextBlock status;
        private readonly Button primary;
        private readonly Button add;
        private readonly Button play;
        private readonly DispatcherTimer debounce;
        private Action chosen;

        public QuickSearch(IPlayniteAPI api, UpNextQueue queue, SearchEntry[] tools, Action<Game> reveal)
        {
            this.api = api;
            this.queue = queue;
            this.tools = tools;
            this.reveal = reveal;
            var libraries = api.Addons.Plugins.OfType<LibraryPlugin>().GroupBy(plugin => plugin.Id)
                .ToDictionary(group => group.Key, group => group.First().Name);
            var available = api.Database.Games.Where(game => !game.Hidden && !string.IsNullOrWhiteSpace(game.Name))
                .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(game => new
                {
                    Entry = SearchEntry.FromGame(game, libraries.TryGetValue(game.PluginId, out var name) ? name :
                        game.Source?.Name ?? (game.PluginId == Guid.Empty ? "Playnite" : "Unknown library")),
                    game.LastActivity,
                    game.Favorite
                }).ToArray();
            games = available.Select(game => game.Entry).ToArray();
            recent = available.OrderByDescending(game => game.LastActivity).ThenByDescending(game => game.Favorite)
                .Take(6).Select(game => game.Entry).ToArray();

            var area = SystemParameters.WorkArea;
            window = JournalUi.Window(api, "Quick Search", null, Math.Min(740, area.Width - 30), Math.Min(660, area.Height - 32));
            window.MinWidth = Math.Min(420, window.Width);
            window.MinHeight = Math.Min(370, window.Height);
            var layout = JournalUi.LoadLayout("QuickSearch");
            window.Content = layout;
            query = (TextBox)layout.FindName("Query");
            results = (ListBox)layout.FindName("Results");
            status = (TextBlock)layout.FindName("Status");
            primary = (Button)layout.FindName("OpenResult");
            add = (Button)layout.FindName("QueueResult");
            play = (Button)layout.FindName("PlayResult");
            debounce = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(85) };
            debounce.Tick += (_, __) => Refresh();
            query.TextChanged += (_, __) => { debounce.Stop(); debounce.Start(); };
            results.SelectionChanged += (_, __) => UpdateActions();
            results.MouseDoubleClick += (_, args) =>
            {
                if (args.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(results, source) is ListBoxItem)
                    Execute();
            };
            primary.Click += (_, __) => Execute();
            add.Click += (_, __) => Queue();
            play.Click += (_, __) => Play();
            ((Button)layout.FindName("CloseSearch")).Click += (_, __) => window.Close();
            window.Loaded += (_, __) => { query.Focus(); };
            window.Closed += (_, __) => debounce.Stop();
            window.PreviewKeyDown += KeyPressed;
            Refresh();
        }

        public Action Show()
        {
            window.ShowDialog();
            return chosen;
        }

        private void Refresh()
        {
            debounce.Stop();
            var text = query.Text.Trim();
            var terms = text.Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
            var entries = terms.Length == 0 ? tools.Concat(recent).ToArray() :
                tools.Concat(games).Select(entry => new { Entry = entry, Rank = Rank(entry, text, terms) })
                    .Where(item => item.Rank >= 0).OrderBy(item => item.Rank).Take(ResultLimit + 1).Select(item => item.Entry).ToArray();
            results.ItemsSource = entries.Take(ResultLimit).ToArray();
            results.SelectedIndex = entries.Length == 0 ? -1 : 0;
            if (results.SelectedItem != null) results.ScrollIntoView(results.SelectedItem);
            status.Text = entries.Length == 0 ? "No games or commands match." :
                entries.Length > ResultLimit ? "Showing the first 36 matches. Add another word to narrow the results." : "";
            UpdateActions();
        }

        private int Rank(SearchEntry entry, string text, IEnumerable<string> terms)
        {
            if (match.Compare(entry.Name, text, MatchOptions) == 0) return 0;
            if (match.IsPrefix(entry.Name, text, MatchOptions)) return 1;
            if (match.IndexOf(entry.Name, text, MatchOptions) >= 0) return 2;
            return terms.All(term => match.IndexOf(entry.Name, term, MatchOptions) >= 0) ? 3 : -1;
        }

        private void UpdateActions()
        {
            var entry = results.SelectedItem as SearchEntry;
            var game = entry?.GameId is Guid id && !entry.QueuesGame ? api.Database.Games[id] : null;
            var visible = game != null && !game.Hidden;
            primary.Content = visible ? "Open Details" : "Run Command";
            primary.IsEnabled = entry != null;
            add.IsEnabled = visible;
            play.IsEnabled = visible && CanPlay(game);
        }

        private static bool CanPlay(Game game) => game.IsInstalled && !game.IsRunning && !game.IsLaunching && !game.IsInstalling && !game.IsUninstalling;

        private void KeyPressed(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Escape) window.Close();
            else if (args.Key == Key.Up || args.Key == Key.Down)
            {
                FlushQuery();
                if (results.HasItems)
                {
                    results.SelectedIndex = Math.Max(0, Math.Min(results.Items.Count - 1, results.SelectedIndex + (args.Key == Key.Up ? -1 : 1)));
                    results.ScrollIntoView(results.SelectedItem);
                }
            }
            else if (args.Key == Key.Enter && (query.IsKeyboardFocusWithin || results.IsKeyboardFocusWithin))
            {
                if (Keyboard.Modifiers == ModifierKeys.Control) Play();
                else if (Keyboard.Modifiers == ModifierKeys.Shift) Queue();
                else if (Keyboard.Modifiers == ModifierKeys.None) Execute();
                else return;
            }
            else return;
            args.Handled = true;
        }

        private void FlushQuery()
        {
            if (debounce.IsEnabled) Refresh();
        }

        private void Execute()
        {
            FlushQuery();
            if (!(results.SelectedItem is SearchEntry entry)) return;
            if (entry.QueuesGame) Queue();
            else if (entry.GameId.HasValue)
            {
                if (CurrentGame(entry) != null)
                    Finish(() => { var latest = CurrentGame(entry); if (latest != null) reveal(latest); });
            }
            else Finish(entry.Run);
        }

        private void Play()
        {
            FlushQuery();
            if (!(results.SelectedItem is SearchEntry entry) || entry.QueuesGame || !entry.GameId.HasValue) return;
            var game = CurrentGame(entry);
            if (game == null) return;
            if (!CanPlay(game))
            {
                status.Text = "This game must be installed and idle to play from Quick Search.";
                return;
            }
            Finish(() =>
            {
                var latest = CurrentGame(entry);
                if (latest != null && CanPlay(latest)) api.StartGame(latest.Id);
            });
        }

        private void Queue()
        {
            FlushQuery();
            if (!(results.SelectedItem is SearchEntry entry) || !entry.GameId.HasValue) return;
            var game = CurrentGame(entry);
            if (game != null) status.Text = queue.Add(game.Id) ?? (game.Name + " is in Up Next.");
        }

        private Game CurrentGame(SearchEntry entry)
        {
            var game = api.Database.Games[entry.GameId.Value];
            if (game != null && !game.Hidden) return game;
            status.Text = "This game is no longer available.";
            UpdateActions();
            return null;
        }

        private void Finish(Action action)
        {
            chosen = action;
            window.Close();
        }
    }
}
