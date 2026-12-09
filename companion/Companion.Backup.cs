using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    public sealed partial class Companion
    {
        private const string CompanionVersion = "1.0.0";
        private const string BackupFilter = "Cobblestone settings backup (*.json)|*.json";
        private bool backupOpen;

        private bool OpenBackupDiagnostics(Window owner = null) => PlayniteApi.MainView.UIDispatcher.Invoke(() =>
        {
            if (backupOpen || PlayniteApi.ApplicationInfo.Mode != ApplicationMode.Desktop) return false;
            backupOpen = true;
            try { return ShowBackupDiagnostics(owner); }
            finally { backupOpen = false; }
        });

        private bool ShowBackupDiagnostics(Window owner)
        {
            var layout = JournalUi.LoadLayout("BackupDiagnostics");
            var area = SystemParameters.WorkArea;
            var window = JournalUi.Window(PlayniteApi, "Backup and Diagnostics", owner, Math.Min(690, area.Width - 28),
                Math.Min(545, area.Height - 40));
            window.Content = layout;
            var summary = Part<TextBox>("DiagnosticsSummary");
            var feedback = Part<TextBlock>("BackupFeedback");
            var recoveryButton = Part<Button>("RecoveryBackup");
            CompanionPreferences pending = null;
            var restored = false;

            RefreshOverview();
            Part<Button>("CloseBackup").Click += (_, __) => window.Close();
            Part<Button>("ExportBackup").Click += (_, __) => RunFileAction(() =>
            {
                var path = PlayniteApi.Dialogs.SaveFile(BackupFilter, true);
                if (string.IsNullOrEmpty(path)) return;
                preferences.Export(path, journal.CompletionSelection.ToArray());
                feedback.Text = "Settings backup saved.";
            }, "Cobblestone couldn’t save the backup. Choose a writable location and try again.");
            Part<Button>("ImportBackup").Click += (_, __) => RunFileAction(() =>
            {
                var path = PlayniteApi.Dialogs.SelectFile(BackupFilter);
                if (!string.IsNullOrEmpty(path)) Review(path, "Review settings backup");
            }, "Cobblestone couldn’t read the backup file.");
            recoveryButton.Click += (_, __) => RunFileAction(() =>
            {
                var path = preferences.LatestRecovery();
                if (path == null) { RefreshOverview(); feedback.Text = "No recovery copy is available."; return; }
                Review(path, "Review last recovery copy");
            }, "Cobblestone couldn’t read the recovery copy.");
            Part<Button>("CancelPreview").Click += (_, __) => RefreshOverview();
            Part<Button>("ApplyRestore").Click += (_, __) => RunFileAction(() =>
            {
                if (pending == null) return;
                preferences.Restore(pending, journal.CompletionSelection.ToArray());
                journal.SetCompletionStatuses(pending.CompletionStatuses);
                restored = true;
                RefreshOverview();
                feedback.Text = "Settings restored. The previous preferences are available in Review Last Recovery.";
            }, "Cobblestone couldn’t restore the settings. Check that the Companion data folder is writable and try again.");
            Part<Button>("CopyDiagnostics").Click += (_, __) =>
            {
                try
                {
                    Clipboard.SetText(summary.Text, TextDataFormat.UnicodeText);
                    feedback.Text = "Diagnostics copied.";
                }
                catch (ExternalException)
                {
                    feedback.Text = "The clipboard is busy. Try again.";
                }
            };
            window.ShowDialog();
            return restored;

            T Part<T>(string name) where T : class => (T)layout.FindName(name);

            void RefreshOverview()
            {
                pending = null;
                feedback.Text = "";
                Part<StackPanel>("RestorePreview").Visibility = Visibility.Collapsed;
                Part<StackPanel>("BackupOverview").Visibility = Visibility.Visible;
                Part<Button>("ExportBackup").IsEnabled = preferences.Error == null;
                string recovery;
                try
                {
                    recoveryButton.IsEnabled = preferences.LatestRecovery() != null;
                    recovery = recoveryButton.IsEnabled ? "Available" : "None yet";
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    recoveryButton.IsEnabled = false;
                    recovery = "Unavailable";
                }
                summary.Text = DiagnosticsSummary(recovery);
            }

            void Review(string path, string title)
            {
                pending = CompanionPreferenceBackup.Read(path);
                Part<TextBlock>("PreviewTitle").Text = title;
                Part<TextBlock>("PreviewChanges").Text = DescribeRestore(pending);
                Part<StackPanel>("BackupOverview").Visibility = Visibility.Collapsed;
                Part<StackPanel>("RestorePreview").Visibility = Visibility.Visible;
                Part<Button>("CancelPreview").Focus();
            }

            void RunFileAction(Action action, string errorMessage)
            {
                feedback.Text = "";
                try { action(); }
                catch (InvalidDataException error) { feedback.Text = error.Message; }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    LogManager.GetLogger().Error(error, errorMessage);
                    feedback.Text = errorMessage;
                }
            }
        }

        private string DescribeRestore(CompanionPreferences incoming)
        {
            var current = preferences.Current;
            var shown = BoardOptions.Where(option => incoming.Shows(option.Panel) && !current.Shows(option.Panel))
                .Select(option => option.Name).ToArray();
            var hidden = BoardOptions.Where(option => !incoming.Shows(option.Panel) && current.Shows(option.Panel))
                .Select(option => option.Name).ToArray();
            var statuses = (journal.Statuses ?? Enumerable.Empty<CompletionStatus>()).ToArray();
            return $"Layout density · {current.Density} → {incoming.Density}\n" +
                $"Panels to show · {ListOrNone(shown)}\nPanels to hide · {ListOrNone(hidden)}\n\n" +
                $"Tracked now · {DescribeStatuses(journal.CompletionSelection.ToArray())}\n" +
                $"Tracked after restore · {DescribeStatuses(incoming.CompletionStatuses)}";

            string DescribeStatuses(Guid[] selection)
            {
                var names = statuses.Where(status => selection.Contains(status.Id)).Select(status => status.Name).OrderBy(name => name).ToArray();
                var missing = selection.Except(statuses.Select(status => status.Id)).Count();
                return missing == 0 ? ListOrNone(names) :
                    string.Join(", ", names.Concat(new[] { $"{missing} unavailable in this library" }));
            }
        }

        private static string ListOrNone(string[] labels) => labels.Length == 0 ? "None" : string.Join(", ", labels);

        private string DiagnosticsSummary(string recovery)
        {
            var playnite = PlayniteApi.ApplicationInfo.ApplicationVersion;
            var versionMarker = Application.Current?.TryFindResource("ReliquaryCobblestoneVersion") as string;
            var theme = IsCobblestoneDesktop && HasCobblestoneStyles
                ? "Cobblestone " + (Version.TryParse(versionMarker, out var version) ? version.ToString() : "(version unavailable)")
                : IsCobblestoneDesktop ? "Cobblestone selected · theme resources unavailable" : "Another Desktop theme is active";
            var compatibility = IsCobblestoneDesktop && HasCobblestoneStyles && versionMarker == CompanionVersion
                ? "Matching Cobblestone packages" : "Use matching Cobblestone Desktop theme and Companion packages";
            return $"Playnite Desktop · {playnite?.ToString() ?? "Version unavailable"}\n" +
                $"Desktop theme · {theme}\nCompanion · {CompanionVersion}\nCompatibility · {compatibility}\n" +
                $"Saved settings · {(preferences.Error == null ? "Ready" : "Couldn’t be read")}\nLast recovery copy · {recovery}";
        }
    }
}
