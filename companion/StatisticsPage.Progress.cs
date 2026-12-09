using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage
    {
        private static readonly int[] ProgressDays = { 30, 90, 365, 0 };
        private IReadOnlyList<ProgressSnapshot> progressSnapshots;
        private ProgressPoint[] progressPoints = Array.Empty<ProgressPoint>();
        private bool updatingProgress;

        private void ConnectLibraryProgress()
        {
            var range = Get<ComboBox>("ProgressRange");
            range.ItemsSource = new[] { "Last 30 days", "Last 90 days", "Last 365 days", "All dates" };
            range.SelectedIndex = 0;
            range.SelectionChanged += (_, __) => FilterProgress();
            Get<ComboBox>("ProgressLibrary").SelectionChanged += (_, __) => FilterProgress();
            Get<ComboBox>("ProgressDate").SelectionChanged += (_, __) => { if (!updatingProgress) RenderProgressCharts(); };
            Get<RadioButton>("ShowProgress").Checked += (_, __) => SelectStatisticsPage(StatisticsSection.Progress);
            var help = Get<Button>("ProgressHelp");
            var helpPanel = Get<Border>("ProgressHelpPanel");
            help.Click += (_, __) =>
            {
                var expanded = helpPanel.Visibility != Visibility.Visible;
                helpPanel.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                help.Content = expanded ? "Hide chart help" : "Chart help";
            };
            var charts = Get<UniformGrid>("ProgressCharts");
            charts.SizeChanged += (_, args) => charts.Columns = args.NewSize.Width >= 930 ? 3 : 1;
        }

        private void RefreshLibraryProgress()
        {
            if (!open || section != StatisticsSection.Progress) return;
            progressSnapshots = progress.Read();
            var library = Get<ComboBox>("ProgressLibrary");
            var previousId = (library.SelectedItem as ProgressLibraryChoice)?.Id;
            var choices = new[] { new ProgressLibraryChoice(null, "All libraries") }.Concat(
                (progressSnapshots ?? Array.Empty<ProgressSnapshot>()).Reverse().SelectMany(snapshot => snapshot.Libraries)
                    .GroupBy(item => item.Id).Select(group => new ProgressLibraryChoice(group.Key,
                        group.FirstOrDefault(item => !string.IsNullOrWhiteSpace(item.Name))?.Name ??
                        $"Unavailable library ({group.Key.ToString("N").Substring(0, 8)})"))
                    .OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(item => item.Id)).ToArray();
            updatingProgress = true;
            try
            {
                library.ItemsSource = choices;
                library.SelectedItem = choices.FirstOrDefault(item => item.Id == previousId) ?? choices[0];
                library.IsEnabled = choices.Length > 1;
            }
            finally { updatingProgress = false; }
            FilterProgress();
        }

        private void FilterProgress()
        {
            if (updatingProgress || !open || section != StatisticsSection.Progress) return;
            var date = Get<ComboBox>("ProgressDate");
            var previous = date.SelectedItem as ProgressPoint;
            var followLatest = previous == null || previous == progressPoints.LastOrDefault();
            var days = ProgressDays[Math.Max(0, Get<ComboBox>("ProgressRange").SelectedIndex)];
            var libraryId = (Get<ComboBox>("ProgressLibrary").SelectedItem as ProgressLibraryChoice)?.Id;
            var today = progress.Today;
            progressPoints = (progressSnapshots ?? Array.Empty<ProgressSnapshot>())
                .Where(snapshot => days == 0 || (snapshot.Date >= today.AddDays(1 - days) && snapshot.Date <= today))
                .Select(snapshot => new ProgressPoint(snapshot, libraryId)).ToArray();
            var status = progressSnapshots == null ? "The Companion couldn’t read its library snapshots." :
                progressPoints.Length == 0 ? "No library snapshots in this date range." :
                progressPoints.Length == 1 ? $"1 recorded date · {progressPoints[0].Date:D}" :
                $"{progressPoints.Length:N0} recorded dates · {progressPoints[0].Date:d} – {progressPoints.Last().Date:d}";
            if (progress.SaveError != null && progressSnapshots != null) status += "  " + progress.SaveError;
            Get<TextBlock>("ProgressStatus").Text = status;
            var help = Get<Button>("ProgressHelp");
            help.Visibility = progressPoints.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (progressPoints.Length == 0)
            {
                Get<Border>("ProgressHelpPanel").Visibility = Visibility.Collapsed;
                help.Content = "Chart help";
            }
            updatingProgress = true;
            try
            {
                date.ItemsSource = progressPoints.Reverse().ToArray();
                date.SelectedItem = (!followLatest ? progressPoints.FirstOrDefault(point => point.Date == previous.Date) : null)
                    ?? progressPoints.LastOrDefault();
                date.IsEnabled = progressPoints.Length > 1;
            }
            finally { updatingProgress = false; }
            RenderProgressCharts();
        }

        private void RenderProgressCharts()
        {
            var charts = Get<UniformGrid>("ProgressCharts");
            charts.Children.Clear();
            if (!(Get<ComboBox>("ProgressDate").SelectedItem is ProgressPoint selected)) return;
            var index = Array.IndexOf(progressPoints, selected);
            var dates = progressPoints.Select(point => point.Date).ToArray();
            charts.Children.Add(ProgressChart("Backlog", "ReliquaryPixelChecklist", "ReliquaryBrassLightBrush", dates,
                progressPoints.Select(point => point.Total - point.Completed).ToArray(), index));
            charts.Children.Add(ProgressChart("Completed", "ReliquaryPixelTrophy", "ReliquaryEstimateCompletionBrush", dates,
                progressPoints.Select(point => point.Completed).ToArray(), index));
            charts.Children.Add(ProgressChart("Library size", "ReliquaryPixelLibrary", "ReliquaryEstimateStoryBrush", dates,
                progressPoints.Select(point => point.Total).ToArray(), index));
        }

        private static HeaderedContentControl ProgressChart(string title, string glyph, string brush, DateTime[] dates, long[] values, int selected)
        {
            var panel = new HeaderedContentControl { Header = title, Margin = new Thickness(4, 0, 4, 8) };
            panel.SetResourceReference(StyleProperty, "ReliquaryPluginTabPanel");
            panel.SetResourceReference(TagProperty, glyph);
            var body = new StackPanel();
            var metric = JournalUi.Label(values[selected].ToString("N0"));
            metric.FontSize = 23;
            metric.SetResourceReference(TextBlock.FontFamilyProperty, "ReliquaryActionFont");
            body.Children.Add(metric);
            if (selected > 0)
            {
                var change = values[selected] - values[0];
                var caption = change == 0 ? $"No change since {dates[0]:d}" : $"{change:+#,0;-#,0} since {dates[0]:d}";
                body.Children.Add(JournalUi.Label(caption));
            }

            var min = values.Min();
            var max = values.Max();
            var plot = new Canvas { Height = 126, ClipToBounds = true };
            plot.SetResourceReference(Panel.BackgroundProperty, "ReliquaryMeterWellBrush");
            AutomationProperties.SetName(plot, $"{title} on {dates[selected]:D}, {values[selected]:N0}");
            plot.SizeChanged += (_, __) => DrawProgressPlot(plot, brush, dates, values, min, max, selected);
            var axes = new DockPanel { Margin = new Thickness(0, 6, 0, 5) };
            var scale = new Grid { Margin = new Thickness(0, 0, 6, 0) };
            var high = JournalUi.Label(max.ToString("N0"));
            high.VerticalAlignment = min == max ? VerticalAlignment.Center : VerticalAlignment.Top;
            scale.Children.Add(high);
            if (min != max)
            {
                var low = JournalUi.Label(min.ToString("N0"));
                low.VerticalAlignment = VerticalAlignment.Bottom;
                scale.Children.Add(low);
            }
            DockPanel.SetDock(scale, Dock.Left);
            axes.Children.Add(scale);
            var frame = new Border { BorderThickness = new Thickness(1), Child = plot };
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryRimBrush");
            axes.Children.Add(frame);
            body.Children.Add(axes);
            var dateLabels = new DockPanel();
            if (dates.Length > 1)
            {
                var last = JournalUi.Label(dates.Last().ToString("d"));
                DockPanel.SetDock(last, Dock.Right);
                dateLabels.Children.Add(last);
            }
            dateLabels.Children.Add(JournalUi.Label(dates[0].ToString("d")));
            body.Children.Add(dateLabels);
            panel.Content = body;
            return panel;
        }

        private static void DrawProgressPlot(Canvas plot, string brush, DateTime[] dates, long[] values, long min, long max, int selected)
        {
            plot.Children.Clear();
            var width = Math.Max(0, plot.ActualWidth - 12);
            var height = plot.ActualHeight - 12;
            var span = (dates.Last() - dates[0]).TotalDays;
            var points = dates.Select((date, index) => new Point(6 + width * (span == 0 ? 0.5 : (date - dates[0]).TotalDays / span),
                6 + height * (min == max ? 0.5 : (double)(max - values[index]) / (max - min)))).ToArray();
            var recorded = new StreamGeometry();
            var gaps = new StreamGeometry();
            using (var continuous = recorded.Open())
            using (var dashed = gaps.Open())
            {
                for (var index = 1; index < points.Length; index++)
                {
                    var stroke = (dates[index] - dates[index - 1]).TotalDays > 1 ? dashed : continuous;
                    stroke.BeginFigure(points[index - 1], false, false);
                    stroke.LineTo(points[index], true, false);
                }
            }
            recorded.Freeze();
            gaps.Freeze();
            var line = new Path { Data = recorded, StrokeThickness = 2, IsHitTestVisible = false };
            line.SetResourceReference(Shape.StrokeProperty, brush);
            plot.Children.Add(line);
            var gapLine = new Path { Data = gaps, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 2, 3 },
                Opacity = 0.65, IsHitTestVisible = false };
            gapLine.SetResourceReference(Shape.StrokeProperty, brush);
            plot.Children.Add(gapLine);
            if (points.Length <= 90)
            {
                var dots = new GeometryGroup();
                foreach (var point in points) dots.Children.Add(new EllipseGeometry(point, 2, 2));
                dots.Freeze();
                var dotLayer = new Path { Data = dots, IsHitTestVisible = false };
                dotLayer.SetResourceReference(Shape.FillProperty, brush);
                plot.Children.Add(dotLayer);
            }
            var marker = new Ellipse { Width = 8, Height = 8, ToolTip = $"{dates[selected]:D} · {values[selected]:N0}" };
            marker.SetResourceReference(Shape.FillProperty, brush);
            Canvas.SetLeft(marker, points[selected].X - marker.Width / 2);
            Canvas.SetTop(marker, points[selected].Y - marker.Height / 2);
            plot.Children.Add(marker);
        }

        private sealed class ProgressLibraryChoice
        {
            public Guid? Id { get; }
            public string Name { get; }
            public ProgressLibraryChoice(Guid? id, string name) { Id = id; Name = name; }
        }

        private sealed class ProgressPoint
        {
            public DateTime Date { get; }
            public string DateLabel => Date.ToString("d", CultureInfo.CurrentCulture);
            public long Total { get; }
            public long Completed { get; }

            public ProgressPoint(ProgressSnapshot snapshot, Guid? library)
            {
                Date = snapshot.Date;
                var matching = snapshot.Libraries.Where(item => !library.HasValue || item.Id == library).ToArray();
                Total = matching.Sum(item => (long)item.Total);
                Completed = matching.Sum(item => (long)item.Completed);
            }
        }
    }
}
