using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage
    {
        private const int CalendarPageSize = 12;
        private const double CalendarRowHeight = 33;
        private static readonly int[] CalendarLengths = { 7, 30, 90 };
        private Grid calendar;
        private ActivityStatistics calendarSummary;
        private int calendarPage;

        private void CreateCalendar()
        {
            calendar = JournalUi.LoadLayout("ActivityCalendar");
            var lengths = CalendarControl<ComboBox>("CalendarLength");
            lengths.ItemsSource = CalendarLengths.Select(length => $"{length} days").ToArray();
            lengths.SelectedIndex = 1;
            var end = CalendarControl<DatePicker>("CalendarDate");
            end.DisplayDateStart = new DateTime(1, 4, 1);
            end.DisplayDateEnd = DateTime.Today;
            end.SelectedDate = DateTime.Today;
            end.SelectedDateChanged += (_, __) => UpdateCalendarRange();
            lengths.SelectionChanged += (_, __) => UpdateCalendarRange();
            CalendarControl<TextBox>("GameQuery").TextChanged += (_, __) =>
            {
                calendarPage = 0;
                RenderCalendar();
            };
            CalendarControl<Button>("MoveBack").Click += (_, __) => MoveCalendar(-1);
            CalendarControl<Button>("MoveForward").Click += (_, __) => MoveCalendar(1);
            CalendarControl<Button>("CurrentDate").Click += (_, __) => end.SelectedDate = DateTime.Today;
            CalendarControl<Button>("PreviousGames").Click += (_, __) => { calendarPage--; RenderCalendar(); };
            CalendarControl<Button>("MoreGames").Click += (_, __) => { calendarPage++; RenderCalendar(); };
            calendar.SizeChanged += (_, args) => CalendarControl<ColumnDefinition>("NameColumn").Width =
                new GridLength(Math.Min(210, Math.Max(135, args.NewSize.Width * 0.32)));
            Get<ContentControl>("CalendarHost").Content = calendar;
        }

        private int CalendarLength => CalendarLengths[Math.Max(0, CalendarControl<ComboBox>("CalendarLength").SelectedIndex)];

        private void MoveCalendar(int direction)
        {
            var date = CalendarControl<DatePicker>("CalendarDate");
            var current = date.SelectedDate ?? DateTime.Today;
            var first = date.DisplayDateStart.Value;
            date.SelectedDate = direction < 0 ? current.AddDays(-Math.Min(CalendarLength, (current - first).Days)) :
                current.AddDays(Math.Min(CalendarLength, (DateTime.Today - current).Days));
        }

        private void UpdateCalendarRange()
        {
            calendarPage = 0;
            CalendarControl<ScrollViewer>("DayScroll").ScrollToRightEnd();
            RefreshCalendar();
        }

        private void RefreshCalendar()
        {
            var firstOpen = calendar == null;
            if (firstOpen) CreateCalendar();
            var date = CalendarControl<DatePicker>("CalendarDate");
            date.DisplayDateEnd = DateTime.Today;
            var last = date.SelectedDate ?? DateTime.Today;
            calendarSummary = ActivityStatistics.CalculateRange(history.ReadSessions(),
                last.AddDays(1 - CalendarLength), last, TimeZoneInfo.Local, includeGameDays: true);
            CalendarControl<Button>("MoveForward").IsEnabled = last < DateTime.Today;
            CalendarControl<Button>("MoveBack").IsEnabled = last > date.DisplayDateStart;
            CalendarControl<TextBlock>("CalendarRange").Text = calendarSummary.DateRange;
            RenderCalendar();
            if (firstOpen) CalendarControl<ScrollViewer>("DayScroll").ScrollToRightEnd();
        }

        private void RenderCalendar()
        {
            if (calendarSummary == null) return;
            var names = CalendarControl<StackPanel>("GameNames");
            var days = CalendarControl<StackPanel>("GameDays");
            names.Children.Clear();
            days.Children.Clear();
            var query = CalendarControl<TextBox>("GameQuery").Text.Trim();
            var rows = calendarSummary.Ranking.Select(row =>
                    new { Row = row, Name = ActivityStatistics.GameName(api.Database.Games[row.GameId]) })
                .Where(item => query.Length == 0 || item.Name.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0)
                .ToArray();
            calendarPage = Math.Max(0, Math.Min(calendarPage, (rows.Length - 1) / CalendarPageSize));
            var offset = calendarPage * CalendarPageSize;
            CalendarControl<Button>("PreviousGames").IsEnabled = offset > 0;
            CalendarControl<Button>("MoreGames").IsEnabled = offset + CalendarPageSize < rows.Length;
            CalendarControl<TextBlock>("CalendarCount").Text = rows.Length == 0 ? "" :
                $"{offset + 1:N0}–{Math.Min(offset + CalendarPageSize, rows.Length):N0} of {rows.Length:N0} games";
            CalendarControl<TextBlock>("CalendarStatus").Text = !calendarSummary.HistoryAvailable ? "Session history is unavailable." :
                rows.Length == 0 ? "No matching games with recorded sessions in this range." :
                "Brighter cells mark longer daily playtime. Hover a cell to see its date and duration.";
            if (rows.Length == 0) return;

            var length = calendarSummary.DailyTicks.Length;
            var headers = new UniformGrid { Columns = length, Width = length * 51, Height = CalendarRowHeight,
                HorizontalAlignment = HorizontalAlignment.Left };
            for (var day = 0; day < length; day++)
                headers.Children.Add(CalendarCell(calendarSummary.FirstDate.AddDays(day).ToString("M/d"),
                    "ReliquaryPlateBrush"));
            var gameHeader = CalendarCell("Game", "ReliquaryPlateBrush");
            gameHeader.Height = CalendarRowHeight;
            names.Children.Add(gameHeader);
            days.Children.Add(headers);

            foreach (var item in rows.Skip(offset).Take(CalendarPageSize))
            {
                var name = new DockPanel { Height = CalendarRowHeight, Margin = new Thickness(0, 0, 3, 0) };
                var game = api.Database.Games[item.Row.GameId];
                if (game != null && !game.Hidden)
                {
                    var details = JournalUi.Button("›", () => OpenDetails(game.Id));
                    details.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
                    details.MinWidth = 26;
                    details.Padding = new Thickness(4, 0, 4, 0);
                    details.Margin = new Thickness(2);
                    AutomationProperties.SetName(details, "Details for " + item.Name);
                    DockPanel.SetDock(details, Dock.Right);
                    name.Children.Add(details);
                }
                name.Children.Add(CalendarCell(item.Name, "ReliquaryMeterWellBrush", item.Name));
                names.Children.Add(name);

                var strip = new UniformGrid { Columns = length, Width = length * 51, Height = CalendarRowHeight,
                    HorizontalAlignment = HorizontalAlignment.Left };
                var daily = calendarSummary.GameDays[item.Row.GameId];
                for (var day = 0; day < length; day++)
                {
                    var ticks = daily[day];
                    var high = ticks >= TimeSpan.TicksPerHour * 2;
                    var background = ticks == 0 ? "ReliquaryMeterWellBrush" : ticks < TimeSpan.TicksPerMinute * 30 ?
                        "ReliquarySelectionBrush" : ticks < TimeSpan.TicksPerHour * 2 ?
                        "ReliquaryEstimateStoryBrush" : "ReliquaryBrassLightBrush";
                    var date = calendarSummary.FirstDate.AddDays(day);
                    var duration = ActivityStatistics.Duration(ticks);
                    strip.Children.Add(CalendarCell(ticks > 0 ? duration : "", background, $"{date:D} · {duration}", high));
                }
                days.Children.Add(strip);
            }
        }

        private static Border CalendarCell(string text, string background, string tip = null, bool darkText = false)
        {
            var label = JournalUi.Label(text);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.TextWrapping = TextWrapping.NoWrap;
            if (darkText) label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrushDark");
            var cell = new Border { Child = label, Padding = new Thickness(5, 0, 3, 0),
                Margin = new Thickness(0, 0, 2, 2), BorderThickness = new Thickness(1), ToolTip = tip };
            cell.SetResourceReference(Border.BackgroundProperty, background);
            cell.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            AutomationProperties.SetName(cell, tip ?? text);
            return cell;
        }

        private T CalendarControl<T>(string name) where T : class => (T)calendar.FindName(name);
    }
}
