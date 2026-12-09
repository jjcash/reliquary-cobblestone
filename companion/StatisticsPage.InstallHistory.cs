using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage
    {
        private const string InstalledEvent = "installed";
        private static readonly int[] InstallRangeDays = { 7, 30, 90, 0 };
        private ActivityHistory.ActivityRecord[] installChanges;
        private Dictionary<Guid, string> installLibraries;
        private int installPage;

        private void ConnectInstallHistory()
        {
            var range = Get<ComboBox>("InstallRange");
            range.ItemsSource = new[] { "Last 7 days", "Last 30 days", "Last 90 days", "All dates" };
            range.SelectedIndex = 1;
            var kind = Get<ComboBox>("InstallKind");
            kind.ItemsSource = new[] { "All changes", "Installs only", "Uninstalls only" };
            kind.SelectedIndex = 0;
            range.SelectionChanged += (_, __) => ResetInstallPage();
            kind.SelectionChanged += (_, __) => ResetInstallPage();
            Get<TextBox>("InstallSearch").TextChanged += (_, __) => ResetInstallPage();
            Get<Button>("InstallNewer").Click += (_, __) => { installPage--; RenderInstallTimeline(); };
            Get<Button>("InstallOlder").Click += (_, __) => { installPage++; RenderInstallTimeline(); };
            Get<RadioButton>("ShowInstallHistory").Checked += (_, __) => SelectStatisticsPage(StatisticsSection.InstallHistory);
        }

        public void InstallHistoryChanged()
        {
            if (Dispatcher.CheckAccess()) RefreshInstallHistory();
            else if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshInstallHistory));
        }

        private void RefreshInstallHistory()
        {
            if (!open || section != StatisticsSection.InstallHistory) return;
            installChanges = history.ReadInstallChanges()?.Reverse().OrderByDescending(record => record.AtUtc).ToArray();
            installLibraries = api.Addons?.Plugins?.OfType<LibraryPlugin>().GroupBy(plugin => plugin.Id)
                .ToDictionary(group => group.Key, group => group.First().Name) ?? new Dictionary<Guid, string>();
            RenderInstallTimeline();
        }

        private void ResetInstallPage()
        {
            installPage = 0;
            RenderInstallTimeline();
        }

        private void RenderInstallTimeline()
        {
            if (!open || section != StatisticsSection.InstallHistory) return;
            var days = InstallRangeDays[Math.Max(0, Get<ComboBox>("InstallRange").SelectedIndex)];
            var today = DateTime.Today;
            var first = days > 0 ? today.AddDays(1 - days) : DateTime.MinValue;
            var kind = Get<ComboBox>("InstallKind").SelectedIndex;
            var query = Get<TextBox>("InstallSearch").Text.Trim();
            var comparison = CultureInfo.CurrentCulture.CompareInfo;
            var matching = installChanges?.Where(record =>
            {
                var local = record.AtUtc.ToLocalTime().Date;
                var installed = record.Kind == InstalledEvent;
                return (days == 0 || (local >= first && local <= today)) &&
                    (kind != 1 || installed) && (kind != 2 || !installed) &&
                    (query.Length == 0 || comparison.IndexOf(ActivityStatistics.GameName(api.Database.Games[record.GameId]),
                        query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);
            }).ToArray() ?? Array.Empty<ActivityHistory.ActivityRecord>();

            Get<TextBlock>("InstallDateRange").Text = days > 0 ? $"{first:d} – {today:d}" : "";
            var installedCount = matching.Count(record => record.Kind == InstalledEvent);
            Get<TextBlock>("InstallTotal").Text = installChanges == null ? "—" : installedCount.ToString("N0");
            Get<TextBlock>("UninstallTotal").Text = installChanges == null ? "—" : (matching.Length - installedCount).ToString("N0");
            var earliest = installChanges?.LastOrDefault()?.AtUtc.ToLocalTime();
            Get<TextBlock>("InstallCoverage").Text = earliest.HasValue ?
                $"Recorded since {earliest.Value:D} · Earlier changes are outside this history." : "";

            var status = Get<TextBlock>("InstallStatus");
            status.Text = installChanges == null ? "The Companion couldn’t read its local install history." :
                installChanges.Length == 0 ? "Install history starts when Playnite reports an installation or uninstall to the Companion." :
                matching.Length == 0 ? "No install changes match these filters." : "";
            status.Visibility = status.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

            installPage = Math.Max(0, Math.Min(installPage, (matching.Length - 1) / PageSize));
            var offset = installPage * PageSize;
            var rows = Get<StackPanel>("InstallRows");
            rows.Children.Clear();
            foreach (var record in matching.Skip(offset).Take(PageSize))
            {
                var label = record.Kind == InstalledEvent ? "Installed" : "Uninstalled";
                var library = record.LibraryId == Guid.Empty ? "Playnite" :
                    installLibraries.TryGetValue(record.LibraryId, out var name) ? name : "Unavailable library";
                rows.Children.Add(GameRow(record.GameId, $"{label} · {record.AtUtc.ToLocalTime():g} · {library}"));
            }

            Get<WrapPanel>("InstallPaging").Visibility = matching.Length > PageSize ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("InstallNewer").IsEnabled = installPage > 0;
            Get<Button>("InstallOlder").IsEnabled = offset + PageSize < matching.Length;
            Get<TextBlock>("InstallPageRange").Text = matching.Length > PageSize ?
                $"{offset + 1:N0}–{Math.Min(offset + PageSize, matching.Length):N0} of {matching.Length:N0}" : "";
        }
    }
}
