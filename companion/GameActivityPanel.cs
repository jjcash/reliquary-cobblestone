using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ReliquaryCobblestone
{
    internal sealed class GameActivityPanel : GameJournalElement
    {
        private readonly ActivityHistory history;
        private readonly TextBlock summary;
        private readonly TextBlock heading;
        private readonly Border chartFrame;
        private readonly UniformGrid chart;
        private readonly StackPanel sessions;

        public GameActivityPanel(GameJournal journal, ActivityHistory history) : base(journal)
        {
            this.history = history;
            var layout = JournalUi.LoadLayout("GameActivityPanel");
            Content = layout;
            summary = (TextBlock)layout.FindName("ActivitySummary");
            heading = (TextBlock)layout.FindName("SessionHeading");
            chartFrame = (Border)layout.FindName("ActivityChartFrame");
            chart = (UniformGrid)layout.FindName("ActivityChart");
            sessions = (StackPanel)layout.FindName("RecentGameSessions");
        }

        protected override bool Display(Game game)
        {
            var log = history.ReadSessions();
            var records = log?.Where(record => record.GameId == game.Id && !record.Excluded &&
                ActivityStatistics.TrySessionEnd(record, out _)).OrderByDescending(record => record.AtUtc).ToArray();
            sessions.Children.Clear();
            chart.Children.Clear();
            var hasSessions = records?.Length > 0;
            chartFrame.Visibility = heading.Visibility = hasSessions ? Visibility.Visible : Visibility.Collapsed;
            if (!hasSessions)
            {
                summary.Text = records == null ? "Session history is unavailable." : "No recorded sessions for this game.";
                return true;
            }

            var today = DateTime.Today;
            var month = ActivityStatistics.CalculateRange(records, today.AddDays(-29), today, TimeZoneInfo.Local);
            summary.Text = $"Last 30 days · {ActivityStatistics.Duration(month.TotalTicks)} · {month.Sessions.Count:N0} sessions";
            var peak = month.DailyTicks.Max();
            for (var index = 0; index < month.DailyTicks.Length; index++)
            {
                var ticks = month.DailyTicks[index];
                var caption = $"{month.FirstDate.AddDays(index):D} · {ActivityStatistics.Duration(ticks)}";
                var cell = new Grid { Background = Brushes.Transparent, ToolTip = caption };
                AutomationProperties.SetName(cell, caption);
                var bar = new Border { Height = ticks == 0 ? 2 : Math.Max(3, chart.Height * ticks / peak),
                    MaxWidth = 34, Margin = new Thickness(1, 0, 1, 0), VerticalAlignment = VerticalAlignment.Bottom };
                bar.SetResourceReference(Border.BackgroundProperty, ticks == 0 ? "ReliquaryRimBrush" :
                    ticks == peak ? "ReliquaryBrassLightBrush" : "ReliquaryEstimateStoryBrush");
                bar.Opacity = ticks == 0 ? 0.3 : 1;
                cell.Children.Add(bar);
                chart.Children.Add(cell);
            }

            foreach (var record in records.Take(10))
            {
                var row = JournalUi.Label($"{record.AtUtc.ToLocalTime():g}  ·  {JournalUi.Duration(record.ElapsedSeconds.Value)}");
                row.Margin = new Thickness(6, 4, 6, 4);
                var plate = new Border { Child = row, BorderThickness = new Thickness(0, 0, 0, 1) };
                plate.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
                sessions.Children.Add(plate);
            }
            return true;
        }
    }
}
