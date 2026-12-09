using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Text;

namespace ReliquaryCobblestone
{
    internal sealed class PostRecap
    {
        public PostRecap(StatisticsPeriod period, ActivityStatistics summary,
            ActivityHistory.ActivityRecord[] completions, TimeZoneInfo zone, Func<Guid, Game> find)
        {
            Title = TitleFor(period);
            DateRange = summary.DateRange;
            var earliest = summary.FirstRecordedDate;
            var coversAnyDays = earliest.HasValue && earliest.Value <= summary.LastDate;
            Coverage = !earliest.HasValue ? "No play sessions have been recorded yet." :
                !coversAnyDays ? $"This period predates session history, which begins {earliest:d}." :
                earliest.Value > summary.FirstDate ? $"Partial session history · first recorded {earliest:d}" :
                "Totals reflect sessions recorded by Cobblestone.";
            TrackedTime = ActivityStatistics.Duration(summary.TotalTicks);
            GameCount = summary.Ranking.Count.ToString("N0");
            SessionCount = summary.Sessions.Count.ToString("N0");
            CompletionCount = completions.Count(record =>
            {
                if (record.AtUtc == default || record.GameId == Guid.Empty) return false;
                var date = TimeZoneInfo.ConvertTime(record.AtUtc, zone).Date;
                return date >= summary.FirstDate && date <= summary.LastDate;
            }).ToString("N0");
            Ranking = summary.Ranking.Take(6).Select(item =>
            {
                var game = find(item.GameId);
                return new RankedGame(ActivityStatistics.GameName(game), ActivityStatistics.Duration(item.Ticks),
                    game?.Hidden == false ? game : null);
            }).ToArray();
        }

        public string Title { get; }
        public static string TitleFor(StatisticsPeriod period) => period == StatisticsPeriod.Day ? "Daily Recap" :
            period == StatisticsPeriod.Week ? "Weekly Recap" :
            period == StatisticsPeriod.Month ? "Monthly Recap" : "Yearly Recap";
        public string DateRange { get; }
        public string Coverage { get; }
        public string TrackedTime { get; }
        public string GameCount { get; }
        public string SessionCount { get; }
        public string CompletionCount { get; }
        public RankedGame[] Ranking { get; }

        public string Caption()
        {
            var text = new StringBuilder();
            text.AppendLine(Title).AppendLine(DateRange);
            text.AppendLine($"Tracked playtime · {TrackedTime}");
            text.AppendLine($"Games played · {GameCount}");
            text.AppendLine($"Sessions · {SessionCount}");
            text.AppendLine($"Recorded completions · {CompletionCount}");
            if (Ranking.Length > 0)
            {
                text.AppendLine().AppendLine("Most played");
                foreach (var item in Ranking) text.AppendLine($"• {item.Name} · {item.Duration}");
            }
            return text.AppendLine().Append(Coverage).ToString();
        }

        internal sealed class RankedGame
        {
            public RankedGame(string name, string duration, Game game)
            {
                Name = name;
                Duration = duration;
                Game = game;
            }

            public string Name { get; }
            public string Duration { get; }
            public Game Game { get; }
        }
    }
}
