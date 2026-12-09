using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    internal sealed partial class HowLongToBeatPage
    {
        private async Task ImportEstimates()
        {
            var path = api.Dialogs.SelectFile("HowLongToBeat JSON export|*.json");
            if (string.IsNullOrEmpty(path)) return;
            var button = Get<Button>("ImportEstimates");
            button.IsEnabled = false;
            Feedback("Reading the HowLongToBeat export…");
            try
            {
                var ids = new HashSet<Guid>(api.Database.Games.Select(game => game.Id));
                var import = await Task.Run(() => HowLongToBeatEstimates.ReadExport(path, ids)).ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() => PreviewEstimates(import));
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => Feedback(error is InvalidDataException ? error.Message :
                        "The estimate file could not be read or saved."));
            }
            finally
            {
                if (!Dispatcher.HasShutdownStarted)
                    await Dispatcher.InvokeAsync(() => button.IsEnabled = true);
            }
        }

        private void PreviewEstimates(HowLongToBeatEstimates.EstimateImport import)
        {
            Feedback("");
            if (!open) return;
            if (import.Rows.Length == 0)
            {
                Feedback("The export contains no usable estimates for games in this Playnite library.");
                return;
            }
            var panel = JournalUi.LoadLayout("EstimateImportPreview");
            var counts = (TextBlock)panel.FindName("ImportCounts");
            counts.Text = $"Library games matched · {import.Rows.Length:N0}\n" +
                $"Skipped export rows · {import.Unmatched:N0} unmatched, {import.Unusable:N0} without usable times, {import.Duplicates:N0} duplicate";
            if (snapshot?.ImportedAt != null)
                counts.Text += $"\n\nThis replaces the saved snapshot of {snapshot.Estimates.Length:N0} games.";

            var window = JournalUi.Window(api, "Import HowLongToBeat estimates", Window.GetWindow(this), 548, 283);
            window.Content = panel;
            ((Button)panel.FindName("ApplyEstimates")).Click += (_, __) => window.DialogResult = true;
            if (window.ShowDialog() != true) return;
            snapshot = store.Save(import.Rows);
            RefreshLibrary();
            Feedback($"Imported estimates for {import.Rows.Length:N0} {(import.Rows.Length == 1 ? "game" : "games")}.");
        }

        private void Feedback(string text)
        {
            var label = Get<TextBlock>("EstimateFeedback");
            label.Text = text;
            label.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
