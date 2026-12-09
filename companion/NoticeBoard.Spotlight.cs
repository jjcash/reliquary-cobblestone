using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Playnite.SDK.Models;

namespace ReliquaryCobblestone
{
    internal sealed partial class NoticeBoard
    {
        private const string SpotlightShelf = "Spotlight";
        private const int SpotlightLimit = 6;
        private static readonly Geometry AddToQueue = Geometry.Parse("M4,0 H7 V4 H11 V7 H7 V11 H4 V7 H0 V4 H4 Z");
        private readonly PlaylistStore playlistStore;
        private PlaylistFile spotlightData;
        private bool settingSpotlight;

        private void OnPlaylistsChanged()
        {
            if (!Dispatcher.CheckAccess())
            {
                if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(OnPlaylistsChanged));
                return;
            }

            if (!open || settingSpotlight) return;
            ReadSpotlight();
            RenderSpotlightGames();
        }

        private void ReadSpotlight()
        {
            var error = playlistStore.Read(out spotlightData);
            var section = Find<ContentControl>("SpotlightSection");
            var picker = Find<ComboBox>("SpotlightChoice");
            var lists = spotlightData?.Lists.OrderBy(list => list.Name, StringComparer.CurrentCultureIgnoreCase).ToArray()
                ?? Array.Empty<GamePlaylist>();
            var unpinned = new GamePlaylist { Id = Guid.Empty, Name = "No playlist pinned" };
            settingSpotlight = true;
            try
            {
                picker.ItemsSource = new[] { unpinned }.Concat(lists).ToArray();
                picker.SelectedItem = lists.FirstOrDefault(list => list.Id == spotlightData?.SpotlightId) ?? unpinned;
            }
            finally { settingSpotlight = false; }

            picker.Visibility = lists.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            section.Visibility = PanelVisibility(NoticePanel.Spotlight, lists.Length > 0 || error != null);
            ArrangeQueueSections(ActualWidth);
            SpotlightMessage(error);
        }

        private void OnSpotlightSelected(object sender, SelectionChangedEventArgs args)
        {
            if (!open || settingSpotlight || spotlightData == null ||
                !(((ComboBox)sender).SelectedItem is GamePlaylist choice)) return;

            Guid? id = choice.Id == Guid.Empty ? (Guid?)null : choice.Id;
            if (spotlightData.SpotlightId == id) return;
            UpdateSpotlight(spotlightData.Revision, data =>
            {
                data.SpotlightId = id;
                return null;
            });
        }

        private void UpdateSpotlight(long revision, Func<PlaylistFile, string> edit)
        {
            string error;
            settingSpotlight = true;
            try
            {
                error = playlistStore.Update(revision, edit, out spotlightData);
            }
            finally { settingSpotlight = false; }

            if (error != null) ReadSpotlight();
            RenderSpotlightGames();
            SpotlightMessage(error);
        }

        private void RenderSpotlightGames()
        {
            foreach (var key in detailsButtons.Keys.Where(key => key.Item1 == SpotlightShelf).ToArray())
                detailsButtons.Remove(key);

            var cards = Find<WrapPanel>("SpotlightCards");
            cards.Children.Clear();
            var summary = Find<TextBlock>("SpotlightSummary");
            var playlist = spotlightData?.Lists.FirstOrDefault(list => list.Id == spotlightData.SpotlightId);
            var games = playlist?.Games.Select(SpotlightGame).Where(game => game != null)
                .Take(SpotlightLimit + 1).ToArray() ?? Array.Empty<Game>();
            summary.Text = playlist == null ? "Choose a playlist to pin it here." :
                games.Length == 0 ? "This playlist has no available games." :
                games.Length > SpotlightLimit ? $"Showing the first {SpotlightLimit} available games." : "";
            summary.Visibility = spotlightData != null && summary.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (playlist == null) return;
            var revision = spotlightData.Revision;
            for (var index = 0; index < Math.Min(games.Length, SpotlightLimit); index++)
            {
                var id = games[index].Id;
                Action earlier = index > 0 ? MoveBetween(id, games[index - 1].Id) : null;
                Action later = index < games.Length - 1 ? MoveBetween(id, games[index + 1].Id) : null;
                cards.Children.Add(ShelfCard(id, SpotlightShelf, index + 1, earlier, later,
                    name => ShelfIcon("Add to Up Next", name, () => QueueSpotlightGame(id), geometry: AddToQueue)));
            }

            Action MoveBetween(Guid id, Guid neighbor) => () => MoveSpotlight(playlist.Id, revision, id, neighbor);
        }

        private void MoveSpotlight(Guid playlistId, long revision, Guid id, Guid neighbor)
        {
            UpdateSpotlight(revision, data =>
            {
                if (data.SpotlightId != playlistId || SpotlightGame(id) == null || SpotlightGame(neighbor) == null)
                    return "The playlist changed. The latest order is shown.";

                var games = data.Lists.FirstOrDefault(list => list.Id == playlistId)?.Games;
                var from = games?.IndexOf(id) ?? -1;
                var to = games?.IndexOf(neighbor) ?? -1;
                if (from < 0 || to < 0) return "The playlist changed. The latest order is shown.";
                games[from] = neighbor;
                games[to] = id;
                return null;
            });
            if (detailsButtons.TryGetValue(Tuple.Create(SpotlightShelf, id), out var details) ||
                detailsButtons.TryGetValue(Tuple.Create(SpotlightShelf, neighbor), out details)) Keyboard.Focus(details);
        }

        private Game SpotlightGame(Guid id)
        {
            var game = api.Database.Games[id];
            return game != null && !game.Hidden ? game : null;
        }

        private void QueueSpotlightGame(Guid id)
        {
            var game = SpotlightGame(id);
            SpotlightMessage(game == null ? "This game is no longer available in the library." :
                upNext.Add(id) ?? $"{game.Name} is in Up Next.");
        }

        private void SpotlightMessage(string message)
        {
            var status = Find<TextBlock>("SpotlightMessage");
            status.Text = message;
            status.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
