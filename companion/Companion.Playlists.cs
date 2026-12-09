using System;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    public sealed partial class Companion
    {
        private static bool HasPlaylistsStyle => Application.Current?.TryFindResource("ReliquaryPlaylistsIcon") != null;

        private Control OpenPlaylists()
        {
            if (playlists == null) playlists = new PlaylistsPage(PlayniteApi, playlistStore, upNext, OpenSearchGame);
            playlists.Open();
            return playlists;
        }

        private void OpenPlaylistsWindow(Guid[] selection = null)
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                if (!IsCobblestoneDesktop || !HasCobblestoneStyles || !HasPlaylistsStyle) return;
                if (playlists?.IsVisible == true && (selection == null || selection.Length == 0)) return;
                var window = SearchToolWindow("Playlists");
                using (var view = new PlaylistsPage(PlayniteApi, playlistStore, upNext, game =>
                {
                    OpenSearchGame(game);
                    window.Close();
                }, selection))
                {
                    window.Content = view;
                    view.Open();
                    window.ShowDialog();
                }
            });
        }
    }
}
