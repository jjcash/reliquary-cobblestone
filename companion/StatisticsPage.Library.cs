using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage
    {
        private Grid overview;
        private StatisticsSection section;
        private enum StatisticsSection { Activity, Overview, Calendar, HowLongToBeat, InstallHistory, Progress }

        private void SelectStatisticsPage(StatisticsSection value)
        {
            section = value;
            Get<StackPanel>("ActivityPane").Visibility = value == StatisticsSection.Activity ? Visibility.Visible : Visibility.Collapsed;
            Get<ContentControl>("OverviewHost").Visibility = value == StatisticsSection.Overview ? Visibility.Visible : Visibility.Collapsed;
            Get<ContentControl>("CalendarHost").Visibility = value == StatisticsSection.Calendar ? Visibility.Visible : Visibility.Collapsed;
            Get<ContentControl>("HowLongToBeatHost").Visibility = value == StatisticsSection.HowLongToBeat ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("InstallHistoryPane").Visibility = value == StatisticsSection.InstallHistory ? Visibility.Visible : Visibility.Collapsed;
            Get<StackPanel>("ProgressPane").Visibility = value == StatisticsSection.Progress ? Visibility.Visible : Visibility.Collapsed;
            if (value != StatisticsSection.HowLongToBeat) estimates?.Close();
            Get<ScrollViewer>("StatisticsScroll").ScrollToTop();
            RefreshSection();
        }

        private void RefreshSection()
        {
            if (!open) return;
            switch (section)
            {
                case StatisticsSection.Activity: Refresh(false); break;
                case StatisticsSection.Overview: RefreshLibraryOverview(); break;
                case StatisticsSection.Calendar: RefreshCalendar(); break;
                case StatisticsSection.InstallHistory: RefreshInstallHistory(); break;
                case StatisticsSection.Progress:
                    progress.Capture();
                    RefreshLibraryProgress();
                    break;
                case StatisticsSection.HowLongToBeat:
                    if (estimates == null)
                    {
                        estimates = new HowLongToBeatPage(api, estimateStore, OpenDetails);
                        Get<ContentControl>("HowLongToBeatHost").Content = estimates;
                    }
                    estimates.Open();
                    break;
            }
        }

        private void CreateLibraryOverview()
        {
            overview = JournalUi.LoadLayout("LibraryOverview");
            var scope = OverviewControl<ComboBox>("Scope");
            scope.ItemsSource = new[] { "Whole library", "Current library filters" };
            scope.SelectedIndex = 0;
            scope.SelectionChanged += (_, __) => RefreshLibraryOverview();
            OverviewControl<CheckBox>("IncludeHidden").Click += (_, __) => RefreshLibraryOverview();
            OverviewControl<Button>("Refresh").Click += (_, __) => RefreshLibraryOverview();
            overview.SizeChanged += (_, args) => PositionOverviewPanels(args.NewSize.Width);
            Get<ContentControl>("OverviewHost").Content = overview;
        }

        private void PositionOverviewPanels(double width)
        {
            var panels = OverviewControl<Grid>("OverviewPanels");
            var columns = width >= 1500 ? 4 : width >= 740 ? 2 : 1;
            for (var index = 0; index < panels.Children.Count; index++)
            {
                panels.ColumnDefinitions[index].Width = new GridLength(index < columns ? 1 : 0, GridUnitType.Star);
                var panel = panels.Children[index];
                Grid.SetRow(panel, index / columns);
                Grid.SetColumn(panel, index % columns);
            }
        }

        private void RefreshLibraryOverview()
        {
            if (!open) return;
            if (overview == null) CreateLibraryOverview();

            var filtered = OverviewControl<ComboBox>("Scope").SelectedIndex == 1;
            var includeHidden = OverviewControl<CheckBox>("IncludeHidden").IsChecked == true;
            var results = filtered ? (IEnumerable<Game>)api.MainView.FilteredGames : api.Database.Games;
            var games = (results ?? Enumerable.Empty<Game>()).Where(game => includeHidden || !game.Hidden).ToArray();
            OverviewControl<TextBlock>("ScopeNote").Text = filtered
                ? "Lifetime Playnite totals for the current library results. Hidden games must also pass the active library filters."
                : "Lifetime totals from Playnite’s library. Open Activity for individual recorded sessions.";

            var installed = games.Where(game => game.IsInstalled).ToArray();
            var knownSizes = installed.Where(game => game.InstallSize.HasValue).ToArray();
            var played = games.Where(game => game.Playtime > 0).ToArray();
            var playtime = played.Sum(game => (decimal)game.Playtime);
            var totals = ClearOverviewList("LibraryTotals");
            AddOverviewRow(totals, "All games", games.Length.ToString("N0"));
            AddOverviewRow(totals, "Installed", CountAndShare(installed.Length, games.Length));
            AddOverviewRow(totals, "Not installed", CountAndShare(games.Length - installed.Length, games.Length));
            AddOverviewRow(totals, "Hidden", CountAndShare(games.Count(game => game.Hidden), games.Length));
            AddOverviewRow(totals, "Favorites", CountAndShare(games.Count(game => game.Favorite), games.Length));
            AddOverviewRow(totals, "Total playtime", LifetimeDuration(playtime));
            AddOverviewRow(totals, "Average per played game", played.Length > 0 ? LifetimeDuration(playtime / played.Length) : "—");
            AddOverviewRow(totals, "Total installed size", knownSizes.Length == 0 && installed.Length > 0
                ? "Unknown" : AuditGame.FormatSize(knownSizes.Sum(game => (decimal)game.InstallSize.Value)));
            if (knownSizes.Length < installed.Length)
                AddOverviewRow(totals, "Installed games with unknown size", (installed.Length - knownSizes.Length).ToString("N0"));

            var statuses = api.Database.CompletionStatuses;
            ShowBreakdown("StatusTotals", games, game => game.CompletionStatusId,
                id => statuses?[id]?.Name ?? "No status");

            var libraries = api.Addons?.Plugins?.OfType<LibraryPlugin>()
                .GroupBy(plugin => plugin.Id).ToDictionary(group => group.Key, group => group.First().Name)
                ?? new Dictionary<Guid, string>();
            ShowBreakdown("LibraryBreakdown", games, game => game.PluginId, id => id == Guid.Empty ? "Playnite" :
                libraries.TryGetValue(id, out var name) ? name : "Unavailable library");

            var ranking = ClearOverviewList("LifetimeRanking");
            foreach (var game in played.OrderByDescending(game => game.Playtime).ThenBy(game => game.Name).Take(20))
                ranking.Children.Add(GameRow(game.Id, $"{LifetimeDuration(game.Playtime)}  ·  {Share(game.Playtime, playtime)}", includeHidden));
            if (played.Length == 0) ranking.Children.Add(JournalUi.Label("No games with playtime in this scope."));
            else if (played.Length > 20) ranking.Children.Add(JournalUi.Label("Top 20 games by lifetime playtime."));
        }

        private void ShowBreakdown(string control, Game[] games, Func<Game, Guid> getId, Func<Guid, string> getName)
        {
            var list = ClearOverviewList(control);
            var groups = games.GroupBy(getId).Select(group => new { Name = getName(group.Key), Count = group.Count() })
                .GroupBy(group => group.Name).Select(group => new { Name = group.Key, Count = group.Sum(item => item.Count) })
                .OrderByDescending(group => group.Count).ThenBy(group => group.Name);
            foreach (var group in groups) AddOverviewRow(list, group.Name, CountAndShare(group.Count, games.Length));
            if (games.Length == 0) list.Children.Add(JournalUi.Label("No games in this scope."));
        }

        private static void AddOverviewRow(Panel list, string name, string value)
        {
            var row = new Grid { Margin = new Thickness(6, 5, 6, 5) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = JournalUi.Label(name);
            label.Margin = new Thickness(0, 0, 10, 0);
            row.Children.Add(label);
            var metric = JournalUi.Label(value);
            metric.FontWeight = FontWeights.SemiBold;
            metric.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            Grid.SetColumn(metric, 1);
            row.Children.Add(metric);
            var frame = new Border { Child = row, BorderThickness = new Thickness(0, 0, 0, 1) };
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            list.Children.Add(frame);
        }

        private StackPanel ClearOverviewList(string name)
        {
            var list = OverviewControl<StackPanel>(name);
            list.Children.Clear();
            return list;
        }

        private static string CountAndShare(int count, int total) => total == 0 ? "0" : $"{count:N0}  ·  {Share(count, total)}";

        private static string Share(decimal count, decimal total)
        {
            var share = count / total;
            return share > 0 && share < 0.005m ? "<1%" : share.ToString("P0");
        }

        private static string LifetimeDuration(decimal seconds)
        {
            var hours = Math.Floor(seconds / 3600);
            var minutes = Math.Floor(seconds % 3600 / 60);
            return hours > 0 ? $"{hours:N0}h {minutes:0}m" :
                minutes > 0 || seconds == 0 ? $"{minutes:0}m" : $"{Math.Floor(seconds):0}s";
        }

        private T OverviewControl<T>(string name) where T : class => (T)overview.FindName(name);
    }
}
