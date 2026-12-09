using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage : UserControl
    {
        private const int PageSize = 10;
        private const int RankingSize = 6;
        private readonly IPlayniteAPI api;
        private readonly ActivityHistory history;
        private readonly HowLongToBeatEstimates estimateStore;
        private readonly LibraryProgressHistory progress;
        private readonly Action<Game> reveal;
        private readonly Action<StatisticsPeriod, Func<StatisticsPeriod, PostRecap>> createRecap;
        private readonly Grid layout;
        private readonly ComboBox period;
        private readonly DatePicker date;
        private readonly ScrollViewer chartScroll;
        private ActivityStatistics summary;
        private HowLongToBeatPage estimates;
        private StatisticsPeriod activePeriod;
        private int page;
        private bool open;

        public StatisticsPage(IPlayniteAPI api, ActivityHistory history, Action<Game> reveal,
            Action<StatisticsPeriod, Func<StatisticsPeriod, PostRecap>> createRecap, HowLongToBeatEstimates estimateStore,
            LibraryProgressHistory progress)
        {
            this.api = api;
            this.history = history;
            this.estimateStore = estimateStore;
            this.progress = progress;
            this.reveal = reveal;
            this.createRecap = createRecap;
            layout = JournalUi.LoadLayout("Statistics");
            Content = layout;
            period = Get<ComboBox>("Period");
            date = Get<DatePicker>("AnchorDate");
            chartScroll = Get<ScrollViewer>("ChartScroll");
            period.ItemsSource = new[] { "Week", "Month", "Year", "Day" };
            var breakdown = Get<ComboBox>("Breakdown");
            breakdown.ItemsSource = new[] { "Games", "Sources", "Genres", "Tags" };
            breakdown.SelectedIndex = 0;
            breakdown.SelectionChanged += (_, __) => { if (summary != null) RenderRanking(); };
            period.SelectedIndex = (int)StatisticsPeriod.Week;
            date.DisplayDateEnd = DateTime.Today;
            date.SelectedDate = DateTime.Today;
            period.SelectionChanged += (_, __) => Refresh(true);
            date.SelectedDateChanged += (_, __) => Refresh(true);
            Get<Button>("Today").Click += (_, __) => SelectToday();
            Get<Button>("CreateRecap").Click += (_, __) => OpenRecap();
            Get<Button>("ImportHistory").Click += async (_, __) => await PreviewActivityImport();
            Get<Button>("Newer").Click += (_, __) => MovePage(-1);
            Get<Button>("Older").Click += (_, __) => MovePage(1);
            chartScroll.ScrollChanged += (_, args) =>
            {
                if (args.ViewportWidthChange != 0) ResizeChart();
            };
            SizeChanged += (_, args) => PositionPanels(args.NewSize.Width);
            Get<RadioButton>("ShowActivity").Checked += (_, __) => SelectStatisticsPage(StatisticsSection.Activity);
            Get<RadioButton>("ShowOverview").Checked += (_, __) => SelectStatisticsPage(StatisticsSection.Overview);
            Get<RadioButton>("ShowCalendar").Checked += (_, __) => SelectStatisticsPage(StatisticsSection.Calendar);
            Get<RadioButton>("ShowHowLongToBeat").Checked += (_, __) => SelectStatisticsPage(StatisticsSection.HowLongToBeat);
            ConnectInstallHistory();
            ConnectLibraryProgress();
            ConnectSessionExclusions();
        }

        public void Open()
        {
            if (!open) progress.Changed += RefreshLibraryProgress;
            open = true;
            date.DisplayDateEnd = DateTime.Today;
            RefreshSection();
        }

        public void Close()
        {
            open = false;
            progress.Changed -= RefreshLibraryProgress;
            estimates?.Close();
        }

        public void ActivityChanged()
        {
            if (Dispatcher.CheckAccess()) RefreshSection();
            else if (!Dispatcher.HasShutdownStarted)
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RefreshSection));
        }

        private void SelectToday()
        {
            date.DisplayDateEnd = DateTime.Today;
            date.SelectedDate = DateTime.Today;
        }

        private void Refresh(bool resetPage)
        {
            if (!open || Get<RadioButton>("ShowActivity").IsChecked != true) return;
            var today = DateTime.Today;
            var weekStart = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            activePeriod = (StatisticsPeriod)Math.Max(0, period.SelectedIndex);
            recordedSessions = history.ReadSessions();
            summary = ActivityStatistics.Calculate(recordedSessions, activePeriod,
                date.SelectedDate ?? today, today, weekStart, TimeZoneInfo.Local);
            if (resetPage) page = 0;
            Get<TextBlock>("Range").Text = summary.DateRange;
            var recap = Get<Button>("CreateRecap");
            recap.IsEnabled = summary.HistoryAvailable;
            recap.ToolTip = summary.HistoryAvailable ? "Preview a local recap for this period." : "Session history is unavailable.";
            var earliest = summary.FirstRecordedDate;
            Get<TextBlock>("CoverageTitle").Text = earliest.HasValue ? "Earliest recorded session" : "Session history";
            Get<TextBlock>("Coverage").Text = !summary.HistoryAvailable ? "The Companion couldn’t read its local session history." :
                earliest?.ToString("D") ?? "History begins with the first finished play session.";
            var coverageNote = earliest.HasValue ? "Earlier playtime is outside this history." : "";
            var coverage = Get<Border>("CoveragePlate");
            coverage.ToolTip = earliest.HasValue ? coverageNote : null;
            AutomationProperties.SetHelpText(coverage, coverageNote);
            Get<TextBlock>("TimePlayed").Text = summary.HistoryAvailable ? ActivityStatistics.Duration(summary.TotalTicks) : "—";
            Get<TextBlock>("GamesPlayed").Text = summary.HistoryAvailable ? summary.Ranking.Count.ToString("N0") : "—";
            Get<TextBlock>("SessionCount").Text = summary.HistoryAvailable ? summary.Sessions.Count.ToString("N0") : "—";
            RenderChart();
            RenderRanking();
            RenderTimeline();
        }

        private void OpenRecap()
        {
            if (!open || summary?.HistoryAvailable != true) return;
            var originalPeriod = activePeriod;
            var originalSummary = summary;
            var today = DateTime.Today;
            var anchor = date.SelectedDate ?? today;
            var firstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;
            var zone = TimeZoneInfo.Local;
            var sessions = history.ReadSessions();
            var completions = history.RecentCompletions();
            createRecap(originalPeriod, requested =>
            {
                var totals = requested == originalPeriod ? originalSummary :
                    ActivityStatistics.Calculate(sessions, requested, anchor, today, firstDay, zone);
                return new PostRecap(requested, totals, completions, zone, id => api.Database.Games[id]);
            });
        }

        private void RenderChart()
        {
            var chart = Get<UniformGrid>("Chart");
            var values = summary.DailyTicks;
            var peak = values.Max();
            var spacing = values.Length > 62 ? 0.25 : values.Length > 12 ? 1 : 3;
            chart.Children.Clear();
            for (var index = 0; index < values.Length; index++)
            {
                var day = summary.FirstDate.AddDays(index);
                var ticks = values[index];
                var covered = summary.FirstRecordedDate.HasValue && day >= summary.FirstRecordedDate.Value;
                var caption = $"{day:D} · " + (!summary.HistoryAvailable ? "History unavailable" :
                    !summary.FirstRecordedDate.HasValue ? "No session history yet" :
                    covered ? ActivityStatistics.Duration(ticks) : "Before the first recorded session");
                var bar = new Border
                {
                    Height = ticks > 0 ? Math.Max(3, chart.Height * ticks / peak) : 2,
                    MaxWidth = 70,
                    Margin = new Thickness(spacing, 0, spacing, 0),
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Opacity = covered ? 1 : 0.35
                };
                bar.SetResourceReference(Border.BackgroundProperty, ticks == 0 ? "ReliquaryRimBrush" :
                    ticks == peak ? "StatisticsPeakBar" : "StatisticsStandardBar");
                if (ticks > 0 && values.Length <= 62)
                {
                    var bevel = new Grid { IsHitTestVisible = false };
                    var light = new Border { BorderThickness = new Thickness(1, 2, 0, 0) };
                    light.SetResourceReference(Border.BorderBrushProperty, "StatisticsBarLight");
                    var shadow = new Border { BorderThickness = new Thickness(0, 0, 2, 2) };
                    shadow.SetResourceReference(Border.BorderBrushProperty, "StatisticsBarShadow");
                    bevel.Children.Add(light);
                    bevel.Children.Add(shadow);
                    bar.Child = bevel;
                }
                var cell = new Grid { ToolTip = caption, Background = System.Windows.Media.Brushes.Transparent };
                AutomationProperties.SetName(cell, caption);
                cell.Children.Add(bar);
                chart.Children.Add(cell);
            }
            Get<TextBlock>("Peak").Text = !summary.HistoryAvailable ? "Session history unavailable." :
                peak > 0 ? $"Peak day: {ActivityStatistics.Duration(peak)} · {summary.FirstDate.AddDays(Array.IndexOf(values, peak)):ddd, MMM d}" :
                "No recorded playtime in this period.";
            Get<TextBlock>("ChartFirst").Text = summary.FirstDate.ToString("MMM d");
            Get<TextBlock>("ChartLast").Text = values.Length > 1 ? summary.LastDate.ToString("MMM d") : "";
            chartScroll.ScrollToLeftEnd();
            ResizeChart();
        }

        private void ResizeChart()
        {
            if (summary == null) return;
            Get<StackPanel>("ChartSurface").Width = Math.Max(summary.DailyTicks.Length * 3.0, chartScroll.ViewportWidth);
        }

        private void RenderRanking()
        {
            var list = Get<StackPanel>("Ranking");
            list.Children.Clear();
            var breakdown = Get<ComboBox>("Breakdown").SelectedIndex;
            var note = Get<TextBlock>("BreakdownNote");
            note.Text = breakdown >= 2 ? "A session counts once under each matching category." : "";
            if (breakdown > 0)
            {
                var totals = summary.Sessions.SelectMany(session =>
                        GroupNames(session, breakdown).Distinct().Select(name => new { Name = name, session.Ticks }))
                    .GroupBy(row => row.Name)
                    .Select(group => new { Name = group.Key, Ticks = group.Sum(row => row.Ticks) })
                    .OrderByDescending(row => row.Ticks).ThenBy(row => row.Name).Take(10);
                foreach (var row in totals) AddOverviewRow(list, row.Name, ActivityStatistics.Duration(row.Ticks));
                if (list.Children.Count == 0) list.Children.Add(JournalUi.Label("No recorded sessions in this period."));
                return;
            }
            var position = 0;
            foreach (var item in summary.Ranking.Take(RankingSize))
                list.Children.Add(GameRow(item.GameId, $"{++position:00}  ·  {ActivityStatistics.Duration(item.Ticks)}"));
            if (position == 0) list.Children.Add(JournalUi.Label("No games to rank in this period."));
        }

        private IEnumerable<string> GroupNames(ActivityStatistics.Session session, int breakdown)
        {
            var game = api.Database.Games[session.GameId];
            if (breakdown == 1)
            {
                var sourceId = session.SourceId ?? game?.SourceId ?? Guid.Empty;
                yield return api.Database.Sources?[sourceId]?.Name ?? "No source";
            }
            else if (game == null || game.Hidden) yield return "Game unavailable";
            else if (breakdown == 2)
            {
                var genres = (game.GenreIds ?? Enumerable.Empty<Guid>())
                    .Select(id => api.Database.Genres?[id]?.Name).Where(name => !string.IsNullOrWhiteSpace(name));
                foreach (var genre in genres.DefaultIfEmpty("No genre")) yield return genre;
            }
            else
            {
                var tags = (game.TagIds ?? Enumerable.Empty<Guid>())
                    .Select(id => api.Database.Tags?[id]?.Name).Where(name => !string.IsNullOrWhiteSpace(name));
                foreach (var tag in tags.DefaultIfEmpty("No tag")) yield return tag;
            }
        }

        private void RenderTimeline()
        {
            var entries = showingExcluded ? ActivityStatistics.CalculateRange(recordedSessions, summary.FirstDate,
                summary.LastDate, TimeZoneInfo.Local, excludedOnly: true).Sessions : summary.Sessions;
            var count = entries.Count;
            page = Math.Max(0, Math.Min(page, (count - 1) / PageSize));
            var offset = page * PageSize;
            var list = Get<StackPanel>("Timeline");
            list.Children.Clear();
            foreach (var item in entries.Skip(offset).Take(PageSize))
            {
                var when = item.StartedAt.ToLocalTime();
                var caption = item.Partial ? $"Started {when:g}  ·  {ActivityStatistics.Duration(item.Ticks)} in period" :
                    $"{when:g}  ·  {ActivityStatistics.Duration(item.Ticks)}";
                list.Children.Add(GameRow(item.GameId, caption, sessionAction: SessionAction(item.Record, when)));
            }
            if (count == 0) list.Children.Add(JournalUi.Label(showingExcluded ? "No excluded sessions in this period." : "No sessions in this period."));
            UpdateSessionControls();
            Get<WrapPanel>("PageControls").Visibility = count > PageSize ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("Newer").IsEnabled = page > 0;
            Get<Button>("Older").IsEnabled = offset + PageSize < count;
            Get<TextBlock>("TimelineCount").Text = count > PageSize ? $"{offset + 1:N0}–{Math.Min(offset + PageSize, count):N0} of {count:N0}" : "";
        }

        private void MovePage(int step)
        {
            if (summary == null) return;
            page += step;
            RenderTimeline();
        }

        private Border GameRow(Guid gameId, string caption, bool showHiddenName = false, Button sessionAction = null)
        {
            var game = api.Database.Games[gameId];
            var name = showHiddenName && game?.Hidden == true ? game.Name : ActivityStatistics.GameName(game);
            var row = new DockPanel { Margin = new Thickness(6, 3, 6, 3) };
            if (game != null && !game.Hidden)
            {
                var button = JournalUi.Button("Details", () => OpenDetails(gameId));
                button.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
                button.Margin = new Thickness(6, 1, 0, 1);
                DockPanel.SetDock(button, Dock.Right);
                AutomationProperties.SetName(button, "Details for " + name);
                row.Children.Add(button);
            }
            if (sessionAction != null)
            {
                DockPanel.SetDock(sessionAction, Dock.Right);
                row.Children.Add(sessionAction);
            }
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = JournalUi.Label(name);
            title.FontWeight = FontWeights.SemiBold;
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = name;
            text.Children.Add(title);
            var detail = JournalUi.Label(caption);
            detail.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDarker");
            text.Children.Add(detail);
            row.Children.Add(text);
            var frame = new Border { Child = row, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 4) };
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryMeterWellBrush");
            return frame;
        }

        private void OpenDetails(Guid gameId)
        {
            var current = api.Database.Games[gameId];
            if (current == null || current.Hidden)
            {
                if (section == StatisticsSection.InstallHistory) RenderInstallTimeline();
                else Refresh(false);
                return;
            }
            api.MainView.SwitchToLibraryView();
            api.MainView.ActiveDesktopView = DesktopView.Details;
            reveal(current);
        }

        private void PositionPanels(double width)
        {
            var inlineCoverage = width >= 930;
            var coverage = Get<Border>("CoveragePlate");
            Get<ColumnDefinition>("CoverageColumn").Width = inlineCoverage ? GridLength.Auto : new GridLength(0);
            Grid.SetColumn(coverage, inlineCoverage ? 1 : 0);
            Grid.SetRow(coverage, inlineCoverage ? 0 : 1);
            coverage.HorizontalAlignment = inlineCoverage ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            coverage.Margin = inlineCoverage ? new Thickness(8, 0, 0, 0) : new Thickness(0, 4, 0, 0);

            var wide = width >= 780;
            var timeline = Get<HeaderedContentControl>("TimelinePanel");
            var ranking = Get<HeaderedContentControl>("RankingPanel");
            Get<ColumnDefinition>("RankingColumn").Width = wide ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
            Grid.SetColumn(ranking, wide ? 1 : 0);
            Grid.SetRow(ranking, wide ? 0 : 1);
            ranking.Margin = wide ? new Thickness(6, 0, 0, 0) : new Thickness(0);
            timeline.Margin = wide ? new Thickness(0, 0, 6, 0) : new Thickness(0, 0, 0, 10);
        }

        private T Get<T>(string name) where T : class => (T)layout.FindName(name);
    }
}
