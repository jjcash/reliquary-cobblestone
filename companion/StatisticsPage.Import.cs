using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage
    {
        internal Action<Guid> SessionChanged { get; set; }

        private async Task PreviewActivityImport()
        {
            var folder = api.Dialogs.SelectFolder();
            if (string.IsNullOrEmpty(folder)) return;
            var button = Get<Button>("ImportHistory");
            var status = Get<TextBlock>("ImportStatus");
            button.IsEnabled = false;
            status.Text = "Reading GameActivity JSON…";
            try
            {
                var libraries = api.Database.Games.ToDictionary(game => game.Id, game => game.PluginId);
                var nested = Path.Combine(folder, "GameActivity");
                var path = Directory.Exists(nested) ? nested : folder;
                var now = DateTimeOffset.UtcNow;
                var import = await Task.Run(() => ActivityImport.Read(path, libraries, now)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => ReviewActivityImport(import, status));
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                await Dispatcher.InvokeAsync(() => status.Text = "The selected folder couldn’t be read.");
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => button.IsEnabled = true);
            }
        }

        private void ReviewActivityImport(ActivityImport import, TextBlock status)
        {
            if (!open)
            {
                status.Text = "";
                return;
            }

            var review = new ActivityImportReview(history.ReadSessions(), import.Candidates);
            if (!review.HistoryAvailable)
            {
                status.Text = "The Companion couldn’t read its session history.";
                return;
            }

            var panel = JournalUi.LoadLayout("ActivityImportPreview");
            ((TextBlock)panel.FindName("Counts")).Text =
                $"Sessions ready · {review.Ready.Count:N0}    Matched games · {review.Ready.Select(item => item.GameId).Distinct().Count():N0}\n" +
                $"Skipped sessions · {review.Duplicates:N0} duplicate, {review.Overlaps:N0} overlapping, {import.InvalidSessions:N0} invalid\n" +
                $"Skipped game files · {import.UnmatchedFiles:N0} unmatched, {import.UnreadableFiles:N0} unreadable";
            ((TextBlock)panel.FindName("DateRange")).Text = review.Ready.Count > 0
                ? $"Session dates · {review.Ready.Min(item => item.AtUtc).ToLocalTime():d} – {review.Ready.Max(item => item.AtUtc).ToLocalTime():d}"
                : import.Candidates.Count > 0 ? "The matching sessions are already recorded or overlap with existing history." :
                    "Choose a folder containing GameActivity’s per-game JSON files to find more history.";
            var window = JournalUi.Window(api, "Import activity history", Window.GetWindow(this), 555, 310);
            window.Content = panel;
            var apply = (Button)panel.FindName("ApplyImport");
            apply.IsEnabled = review.Ready.Count > 0;
            apply.Click += (_, __) => window.DialogResult = true;
            status.Text = "";
            if (window.ShowDialog() != true) return;

            // The library or the log may have changed while the preview was open.
            var result = history.ImportSessions(review.Ready.Where(item => api.Database.Games[item.GameId] != null));
            if (result?.HistoryAvailable != true)
            {
                status.Text = "The import couldn’t be saved. You can retry from the same folder.";
                return;
            }
            status.Text = result.Ready.Count == 1 ? "Imported one session." : $"Imported {result.Ready.Count:N0} sessions.";
            if (result.Ready.Count != review.Ready.Count)
                status.Text += " Records that changed during the preview were skipped.";
            foreach (var id in result.Ready.Select(item => item.GameId).Distinct()) SessionChanged?.Invoke(id);
            ActivityChanged();
        }
    }
}
