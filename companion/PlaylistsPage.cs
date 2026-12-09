using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class PlaylistsPage : UserControl, IDisposable
    {
        private const int SearchLimit = 80;
        private readonly IPlayniteAPI api;
        private readonly PlaylistStore store;
        private readonly UpNextQueue upNext;
        private readonly Action<Game> openDetails;
        private readonly Guid[] librarySelection;
        private readonly Grid layout;
        private readonly ComboBox choices;
        private readonly ListBox entries;
        private readonly ListBox candidates;
        private readonly TextBox query;
        private readonly DispatcherTimer refreshGames;
        private PlaylistFile file;
        private GameRow[] library = Array.Empty<GameRow>();
        private bool open;
        private bool rendering;
        private bool saving;
        private bool libraryDirty;

        public PlaylistsPage(IPlayniteAPI api, PlaylistStore store, UpNextQueue upNext, Action<Game> openDetails,
            Guid[] librarySelection = null)
        {
            this.api = api;
            this.store = store;
            this.upNext = upNext;
            this.openDetails = openDetails;
            this.librarySelection = librarySelection ?? Array.Empty<Guid>();
            layout = JournalUi.LoadLayout("Playlists");
            Content = layout;
            choices = Part<ComboBox>("PlaylistsChoice");
            entries = Part<ListBox>("PlaylistGames");
            candidates = Part<ListBox>("GameChoices");
            query = Part<TextBox>("FindGame");
            refreshGames = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
            refreshGames.Tick += (_, __) =>
            {
                refreshGames.Stop();
                if (!open) return;
                if (libraryDirty) LoadLibrary();
                else SearchLibrary();
            };
            choices.SelectionChanged += (_, __) => { if (!rendering) RenderGames(null); };
            entries.SelectionChanged += (_, __) => { if (!rendering) SetActions(); };
            candidates.SelectionChanged += (_, __) => SetActions();
            query.TextChanged += (_, __) => ScheduleRefresh();
            Button("NewPlaylist").Click += (_, __) => EditName(create: true);
            Button("RenamePlaylist").Click += (_, __) => EditName(create: false);
            Button("DeletePlaylist").Click += (_, __) => Delete();
            Button("AddGames").Click += (_, __) => Add(candidates.SelectedItems.Cast<GameRow>().Select(game => game.Id));
            Button("AddLibrarySelection").Click += (_, __) => Add(this.librarySelection);
            Button("MoveEarlier").Click += (_, __) => Move(-1);
            Button("MoveLater").Click += (_, __) => Move(1);
            Button("RemoveGame").Click += (_, __) =>
            {
                var game = Selected;
                if (game != null) ChangeGames(list => list.Remove(game.Id), null, "Game removed from the playlist.");
            };
            Button("OpenDetails").Click += (_, __) => WithGame(openDetails);
            Button("PlayGame").Click += (_, __) => WithGame(game =>
            {
                if (CanPlay(game)) api.StartGame(game.Id);
                else Status("This game must be installed and idle to play.");
            });
            Button("QueueGame").Click += (_, __) => WithGame(game => Status(upNext.Add(game.Id) ?? "Game is in Up Next."));
            Button("AddLibrarySelection").Visibility = this.librarySelection.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Button("AddLibrarySelection").Content = $"Add Library Selection ({this.librarySelection.Length:N0})";
            SizeChanged += (_, args) => ArrangeLists(args.NewSize.Width);
        }

        private GamePlaylist Active => choices.SelectedItem as GamePlaylist;
        private GameRow Selected => entries.SelectedItem as GameRow;

        public void Open()
        {
            if (open) return;
            open = true;
            store.Changed += StoreChanged;
            api.Database.Games.ItemCollectionChanged += GamesChanged;
            api.Database.Games.ItemUpdated += GamesUpdated;
            Read(Active?.Id, Selected?.Id);
            LoadLibrary();
        }

        public void Close()
        {
            if (!open) return;
            open = false;
            refreshGames.Stop();
            store.Changed -= StoreChanged;
            api.Database.Games.ItemCollectionChanged -= GamesChanged;
            api.Database.Games.ItemUpdated -= GamesUpdated;
        }

        public void Dispose() => Close();

        private void GamesChanged(object sender, ItemCollectionChangedEventArgs<Game> args) => InvalidateLibrary();

        private void GamesUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            if (args.UpdatedItems.Any(item =>
            {
                var old = item.OldData;
                var current = item.NewData;
                return old == null || current == null || old.Name != current.Name || old.Hidden != current.Hidden ||
                    old.IsInstalled != current.IsInstalled || old.IsRunning != current.IsRunning ||
                    old.IsLaunching != current.IsLaunching || old.IsInstalling != current.IsInstalling ||
                    old.IsUninstalling != current.IsUninstalling;
            })) InvalidateLibrary();
        }

        private void InvalidateLibrary()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                libraryDirty = true;
                if (open) ScheduleRefresh();
            }));
        }

        private void ScheduleRefresh()
        {
            refreshGames.Stop();
            refreshGames.Start();
        }

        private void LoadLibrary()
        {
            libraryDirty = false;
            library = api.Database.Games.Where(game => !game.Hidden && !string.IsNullOrWhiteSpace(game.Name))
                .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
                .Select(game => new GameRow(game.Id, game.Name, game.IsInstalled ? "Installed" : "Not installed")).ToArray();
            SearchLibrary();
            RenderGames(Selected?.Id);
        }

        private void SearchLibrary()
        {
            var term = query.Text.Trim();
            var compare = CultureInfo.CurrentCulture.CompareInfo;
            var selection = new HashSet<Guid>(candidates.SelectedItems.Cast<GameRow>().Select(game => game.Id));
            var matches = library.Where(game => term.Length == 0 ||
                compare.IndexOf(game.Name, term, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0)
                .Take(SearchLimit + 1).ToArray();
            var visible = matches.Take(SearchLimit).ToArray();
            candidates.ItemsSource = visible;
            foreach (var result in visible.Where(game => selection.Contains(game.Id))) candidates.SelectedItems.Add(result);
            Part<TextBlock>("SearchStatus").Text = matches.Length == 0 ? "No matching games." :
                matches.Length > SearchLimit ? $"Showing the first {SearchLimit} games. Type a title to narrow the list." : $"{visible.Length:N0} shown";
            SetActions();
        }

        private void StoreChanged()
        {
            if (Dispatcher.CheckAccess())
            {
                if (open && !saving) Read(Active?.Id, Selected?.Id);
            }
            else if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(StoreChanged));
        }

        private void Read(Guid? listId, Guid? gameId)
        {
            var error = store.Read(out file);
            Render(listId, gameId);
            Status(error);
        }

        private void Render(Guid? listId, Guid? gameId)
        {
            rendering = true;
            try
            {
                var lists = file?.Lists.OrderBy(list => list.Name, StringComparer.CurrentCultureIgnoreCase).ToArray() ?? Array.Empty<GamePlaylist>();
                choices.ItemsSource = lists;
                choices.SelectedItem = lists.FirstOrDefault(list => list.Id == listId) ?? lists.FirstOrDefault();
            }
            finally { rendering = false; }
            RenderGames(gameId);
        }

        private void RenderGames(Guid? gameId)
        {
            var rows = Active?.Games.Select((id, index) =>
            {
                var game = VisibleGame(id);
                return new GameRow(id, game?.Name ?? "Unavailable game",
                    game == null ? "Hidden or removed from the library" : game.IsInstalled ? "Installed" : "Not installed",
                    (index + 1).ToString("00", CultureInfo.CurrentCulture));
            }).ToArray() ?? Array.Empty<GameRow>();
            rendering = true;
            try
            {
                entries.ItemsSource = rows;
                entries.SelectedItem = rows.FirstOrDefault(row => row.Id == gameId) ?? rows.FirstOrDefault();
            }
            finally { rendering = false; }
            Part<TextBlock>("ListTitle").Text = Active?.Name ?? "Playlist games";
            Part<TextBlock>("ListCount").Text = rows.Length == 1 ? "1 game" : $"{rows.Length:N0} games";
            var empty = Part<TextBlock>("ListEmpty");
            empty.Text = Active == null ? "Create a playlist to get started." : "Add games from the library to start this playlist.";
            empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            SetActions();
        }

        private void SetActions()
        {
            var list = Active;
            var index = entries.SelectedIndex;
            var game = Selected == null ? null : VisibleGame(Selected.Id);
            Button("NewPlaylist").IsEnabled = file != null;
            Button("RenamePlaylist").IsEnabled = Button("DeletePlaylist").IsEnabled = list != null;
            Button("AddGames").IsEnabled = list != null && candidates.SelectedItems.Count > 0;
            Button("AddLibrarySelection").IsEnabled = list != null && librarySelection.Length > 0;
            Button("MoveEarlier").IsEnabled = index > 0;
            Button("MoveLater").IsEnabled = list != null && index >= 0 && index + 1 < list.Games.Count;
            Button("RemoveGame").IsEnabled = index >= 0;
            Button("OpenDetails").IsEnabled = Button("QueueGame").IsEnabled = game != null;
            Button("PlayGame").IsEnabled = CanPlay(game);
        }

        private void EditName(bool create)
        {
            var original = Active;
            if (file == null || (!create && original == null)) return;
            var id = create ? Guid.NewGuid() : original.Id;
            var revision = file.Revision;
            var window = JournalUi.Window(api, create ? "New playlist" : "Rename playlist", Window.GetWindow(this), 460, 225);
            var fields = JournalUi.LoadLayout("RoutineEditor");
            var entry = (TextBox)fields.FindName("Entry");
            entry.MaxLength = PlaylistStore.NameLimit;
            entry.Text = create ? "" : original.Name;
            AutomationProperties.SetName(entry, "Playlist name");
            ((TextBlock)fields.FindName("FieldLabel")).Text = "Playlist name";
            var validation = (TextBlock)fields.FindName("Validation");
            ((Button)fields.FindName("SaveEntry")).Click += (_, __) =>
            {
                var name = entry.Text.Trim();
                if (name.Length == 0)
                {
                    validation.Text = "Enter a playlist name.";
                    return;
                }
                if (name.Length > PlaylistStore.NameLimit)
                {
                    validation.Text = $"Use a name of {PlaylistStore.NameLimit} characters or fewer.";
                    return;
                }
                var success = Save(revision, data =>
                {
                    if (data.Lists.Any(list => list.Id != id && StringComparer.OrdinalIgnoreCase.Equals(list.Name, name)))
                        return "A playlist already uses that name.";
                    if (create) data.Lists.Add(new GamePlaylist { Id = id, Name = name });
                    else data.Lists.Single(list => list.Id == id).Name = name;
                    return null;
                }, id, Selected?.Id, create ? "Playlist created." : "Playlist renamed.");
                if (success == null) window.DialogResult = true;
                else validation.Text = success;
            };
            window.Loaded += (_, __) => { entry.Focus(); entry.SelectAll(); };
            window.Content = fields;
            window.ShowDialog();
        }

        private void Delete()
        {
            var list = Active;
            if (list == null) return;
            var revision = file.Revision;
            var window = JournalUi.Window(api, "Delete playlist", Window.GetWindow(this), 460, 215);
            var fields = JournalUi.LoadLayout("RoutineDelete");
            ((TextBlock)fields.FindName("ConfirmHeading")).Text = "Delete Playlist";
            ((TextBlock)fields.FindName("DeleteMessage")).Text = $"Delete “{list.Name}” from Playlists? The games will stay in your library.";
            var cancel = (Button)fields.FindName("CancelDelete");
            cancel.Click += (_, __) => window.DialogResult = false;
            var confirm = (Button)fields.FindName("ConfirmDelete");
            confirm.Content = "Delete Playlist";
            confirm.Click += (_, __) => window.DialogResult = true;
            window.Loaded += (_, __) => { cancel.Focus(); };
            window.Content = fields;
            if (window.ShowDialog() == true)
                Save(revision, data => { data.Lists.RemoveAll(item => item.Id == list.Id); return null; },
                    null, null, "Playlist deleted.");
        }

        private void Add(IEnumerable<Guid> selection)
        {
            var list = Active;
            if (list == null) return;
            var present = new HashSet<Guid>(list.Games);
            var additions = selection.Where(id => VisibleGame(id) != null && present.Add(id)).ToArray();
            if (additions.Length == 0)
            {
                Status("No new available games to add.");
                return;
            }
            ChangeGames(games => games.AddRange(additions), additions[0],
                additions.Length == 1 ? "Added 1 game." : $"Added {additions.Length:N0} games.");
        }

        private void Move(int delta)
        {
            var index = entries.SelectedIndex;
            if (Active == null || index < 0 || index + delta < 0 || index + delta >= Active.Games.Count) return;
            ChangeGames(games =>
            {
                var id = games[index];
                games.RemoveAt(index);
                games.Insert(index + delta, id);
            }, Selected.Id, "Playlist order saved.");
            if (entries.SelectedItem != null) entries.ScrollIntoView(entries.SelectedItem);
        }

        private void ChangeGames(Action<List<Guid>> change, Guid? selection, string message)
        {
            var list = Active;
            if (list == null) return;
            Save(file.Revision, data =>
            {
                change(data.Lists.Single(item => item.Id == list.Id).Games);
                return null;
            }, list.Id, selection, message);
        }

        private string Save(long revision, Func<PlaylistFile, string> change, Guid? listId, Guid? gameId, string message)
        {
            string error;
            PlaylistFile updated;
            saving = true;
            try { error = store.Update(revision, change, out updated); }
            finally { saving = false; }
            if (updated == null) Read(listId, gameId);
            else
            {
                file = updated;
                Render(listId, gameId);
            }
            Status(error ?? message);
            return error;
        }

        private void WithGame(Action<Game> action)
        {
            var game = Selected == null ? null : VisibleGame(Selected.Id);
            if (game != null) action(game);
            else
            {
                RenderGames(Selected?.Id);
                Status("This entry is no longer available in the library.");
            }
        }

        private Game VisibleGame(Guid id)
        {
            var game = api.Database.Games[id];
            return game != null && !game.Hidden ? game : null;
        }

        private static bool CanPlay(Game game) => game != null && game.IsInstalled && !game.IsRunning &&
            !game.IsLaunching && !game.IsInstalling && !game.IsUninstalling;

        private void ArrangeLists(double width)
        {
            var stacked = width < 780;
            var side = Part<Border>("BrowsePane");
            Part<ColumnDefinition>("BrowseColumn").Width = stacked ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
            Part<RowDefinition>("BrowseRow").Height = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(side, stacked ? 0 : 1);
            Grid.SetRow(side, stacked ? 1 : 0);
            side.Margin = stacked ? new Thickness(0, 6, 0, 0) : new Thickness(9, 0, 0, 0);
        }

        private void Status(string message) => Part<TextBlock>("Status").Text = message ?? "";
        private Button Button(string name) => Part<Button>(name);
        private T Part<T>(string name) where T : class => (T)layout.FindName(name);

        private sealed class GameRow
        {
            public Guid Id { get; }
            public string Name { get; }
            public string Detail { get; }
            public string Position { get; }

            public GameRow(Guid id, string name, string detail, string position = null)
            {
                Id = id;
                Name = name;
                Detail = detail;
                Position = position;
            }
        }
    }
}
