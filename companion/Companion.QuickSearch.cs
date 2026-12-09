using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ReliquaryCobblestone
{
    public sealed partial class Companion
    {
        private Window searchShortcutHost;
        private KeyBinding searchShortcut;
        private bool searchOpen;

        private void BindQuickSearch()
        {
            if (searchShortcut != null) return;
            searchShortcutHost = Application.Current?.MainWindow ?? PlayniteApi.Dialogs.GetCurrentAppWindow();
            if (searchShortcutHost == null) return;
            searchShortcut = new KeyBinding(Filters.QuickSearchCommand, Key.K, ModifierKeys.Control | ModifierKeys.Shift);
            searchShortcutHost.InputBindings.Add(searchShortcut);
        }

        private void UnbindQuickSearch()
        {
            if (searchShortcut == null || searchShortcutHost.Dispatcher.HasShutdownStarted) return;
            searchShortcutHost.Dispatcher.Invoke(() => searchShortcutHost.InputBindings.Remove(searchShortcut));
            searchShortcut = null;
            searchShortcutHost = null;
        }

        private void OpenQuickSearch()
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                if (searchOpen || !IsCobblestoneDesktop || !HasCobblestoneStyles) return;
                searchOpen = true;
                Action selected;
                try
                {
                    var current = PlayniteApi.MainView.SelectedGames?.Take(2).ToArray();
                    var commands = new[]
                    {
                        SearchEntry.Tool("Notice Board", "Open the Companion home and Up Next queue", "ReliquaryPixelHome", OpenSearchNoticeBoard),
                        SearchEntry.Tool("Companion Settings", "Configure the Notice Board and completion tracking", "ReliquaryPixelChecklist", () => OpenCompanionSettings()),
                        SearchEntry.Tool("Library Check", "Review missing artwork, descriptions and manuals", "ReliquaryPixelSearch", () => OpenSearchLibraryCheck()),
                        SearchEntry.Tool("Storage", "Review installed sizes and available drive space", "ReliquaryPixelDrive", () => OpenSearchLibraryCheck(storage: true)),
                        HasPlaylistsStyle ? SearchEntry.Tool("Playlists", "Create and manage ordered game lists", "ReliquaryPixelPlaylist", () => OpenPlaylistsWindow()) : null,
                        SearchEntry.Tool("Create Post", "Make a rating or completion post for the selected game", "ReliquaryPixelScroll", CreateSelectedPost),
                        SearchEntry.Tool("Create Game Collage", "Make a collage from games selected in the library", "ReliquaryPixelGallery",
                            () => OpenCollage(PlayniteApi.MainView.SelectedGames)),
                        SearchEntry.Tool("Create Favorite Games Post", "Share favorite games", "ReliquaryPixelStar",
                            () => OpenPost(null, PostTemplate.Favorites)),
                        SearchEntry.Tool("Create Recap", "Make a post from Companion activity history", "ReliquaryPixelLedger", CreateRecentRecap),
                        current?.Length == 1 && !current[0].Hidden
                            ? SearchEntry.GameAction("Queue Selected Game", current[0].Name, current[0].Id)
                            : null
                    }.Where(command => command != null).ToArray();
                    selected = new QuickSearch(PlayniteApi, upNext, commands, OpenSearchGame).Show();
                }
                finally { searchOpen = false; }
                selected?.Invoke();
            });
        }

        private void OpenSearchGame(Game game)
        {
            PlayniteApi.MainView.SwitchToLibraryView();
            PlayniteApi.MainView.ActiveDesktopView = DesktopView.Details;
            Filters.Reveal(game);
        }

        private void OpenSearchNoticeBoard()
        {
            if (noticeBoard?.IsVisible == true) return;
            var window = SearchToolWindow("Notice Board");
            using (var view = new NoticeBoard(PlayniteApi, game => { Filters.Reveal(game); window.Close(); },
                journal, upNext, playlistStore, routines, estimates, preferences, OpenCompanionSettings,
                game => OpenPost(game, PostTemplate.Completion),
                () => { PlayniteApi.MainView.SwitchToLibraryView(); window.Close(); }))
            {
                window.Content = view;
                view.Open();
                window.ShowDialog();
            }
        }

        private void OpenSearchLibraryCheck(bool storage = false)
        {
            if (libraryCheck?.IsVisible == true)
            {
                if (storage) libraryCheck.ShowStorage();
                return;
            }
            var window = SearchToolWindow(storage ? "Storage" : "Library Check");
            using (var view = new LibraryCheck(PlayniteApi, game => { Filters.Reveal(game); window.Close(); },
                GetPluginUserDataPath, imports, libraryMedia))
            {
                window.Content = view;
                if (storage) view.ShowStorage();
                view.Open();
                window.ShowDialog();
            }
        }

        private Window SearchToolWindow(string title)
        {
            var area = SystemParameters.WorkArea;
            var window = JournalUi.Window(PlayniteApi, title, null, Math.Min(1440, area.Width - 34), Math.Min(910, area.Height - 40));
            window.InputBindings.Add(new KeyBinding(new RelayCommand(window.Close), Key.Escape, ModifierKeys.None));
            return window;
        }
    }
}
