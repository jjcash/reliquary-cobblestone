using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using EstimateRow = ReliquaryCobblestone.HowLongToBeatEstimates.EstimateRow;

namespace ReliquaryCobblestone
{
    internal sealed partial class HowLongToBeatPage
    {
        private static readonly long[] DurationLimits = { 5 * 3600, 15 * 3600, 30 * 3600, 60 * 3600, long.MaxValue };
        private static readonly string[] DurationLabels = { "Up to 5h", "5–15h", "15–30h", "30–60h", "Over 60h" };
        private static readonly string[] DurationBrushes = { "ReliquaryEstimateStoryBrush", "ReliquaryEstimateStoryBrush",
            "ReliquaryEstimateExtrasBrush", "ReliquaryEstimateExtrasBrush", "ReliquaryEstimateCompletionBrush" };

        private void RenderComparison()
        {
            var row = table.SelectedItem as LibraryRow;
            var target = Get<StackPanel>("ComparisonBars");
            target.Children.Clear();
            Get<Button>("ShowDetails").IsEnabled = row != null;
            Get<TextBlock>("ComparedGame").Text = row?.Name ?? "Select a game to compare playtime.";
            var note = Get<TextBlock>("ComparisonNote");
            note.Text = "";
            if (row == null) return;

            var selectedMode = Mode;
            var estimates = Enumerable.Range(0, EstimateRow.Labels.Length).Select(index => (ulong)row.Estimate(index)).ToArray();
            var estimate = estimates[selectedMode];
            var played = row.Game.Playtime;
            var maximum = Math.Max(played, estimates.Max());
            target.Children.Add(Bar("Playnite playtime", JournalUi.Duration(played), played, maximum, "ReliquarySelectionBrush"));
            for (var index = 0; index < estimates.Length; index++)
            {
                var seconds = estimates[index];
                if (seconds == 0 && index != selectedMode) continue;
                target.Children.Add(Bar(EstimateRow.Labels[index], seconds > 0 ? JournalUi.Duration(seconds) : "—", seconds,
                    maximum, index == selectedMode ? "ReliquaryEstimateExtrasBrush" : "ReliquaryEstimateStoryBrush"));
            }
            var model = EstimateRow.Labels[selectedMode];
            if (estimate > 0)
            {
                note.Text = $"{(decimal)played / estimate:P0} of the {model.ToLowerInvariant()} estimate.";
            }
            else
            {
                note.Text = row.DurationTag == "—" ? "This game has no exact estimate for this mode." :
                    $"Playnite duration tag · {row.DurationTag}";
            }
        }

        private void RenderDistribution()
        {
            var selectedMode = Mode;
            var values = matches.Select(row => row.Estimate(selectedMode)).Where(value => value > 0)
                .OrderBy(value => value).ToArray();
            var panel = Get<StackPanel>("DurationBars");
            panel.Children.Clear();
            var summary = Get<TextBlock>("DurationSummary");
            if (values.Length == 0)
            {
                summary.Text = $"No exact {EstimateRow.Labels[selectedMode].ToLowerInvariant()} estimates match these filters.";
                return;
            }

            var middle = values.Length / 2;
            var median = values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
            summary.Text = $"{values.Length:N0} of {matches.Length:N0} games have an exact estimate · Median {JournalUi.Duration((ulong)median)}";
            var buckets = new int[DurationLimits.Length];
            foreach (var value in values) buckets[Array.FindIndex(DurationLimits, limit => value <= limit)]++;
            var max = buckets.Max();
            for (var bucket = 0; bucket < buckets.Length; bucket++)
                panel.Children.Add(Bar(DurationLabels[bucket], buckets[bucket].ToString("N0"),
                    (ulong)buckets[bucket], (ulong)max, DurationBrushes[bucket]));
        }

        private static FrameworkElement Bar(string title, string value, ulong amount, ulong max, string brush)
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 5) };
            var header = new DockPanel();
            var amountLabel = JournalUi.Label(value);
            amountLabel.Margin = new Thickness(6, 0, 0, 1);
            amountLabel.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
            DockPanel.SetDock(amountLabel, Dock.Right);
            header.Children.Add(amountLabel);
            header.Children.Add(JournalUi.Label(title));
            block.Children.Add(header);
            var portion = max == 0 ? 0 : (double)amount / max;
            var track = new Grid { Height = 11 };
            track.SetResourceReference(Panel.BackgroundProperty, "ReliquaryMeterWellBrush");
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(portion, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - portion, GridUnitType.Star) });
            var fill = new Border { BorderThickness = new Thickness(0, 1, 0, 1) };
            fill.SetResourceReference(Border.BackgroundProperty, brush);
            fill.SetResourceReference(Border.BorderBrushProperty, "ReliquaryRimBrush");
            track.Children.Add(fill);
            var frame = new Border { Child = track, BorderThickness = new Thickness(1), Margin = new Thickness(0, 2, 0, 0) };
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            block.Children.Add(frame);
            AutomationProperties.SetName(block, $"{title} · {value}");
            return block;
        }
    }
}
