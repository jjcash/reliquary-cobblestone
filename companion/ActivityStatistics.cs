using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK.Models;

namespace ReliquaryCobblestone
{
    internal enum StatisticsPeriod { Week, Month, Year, Day }

    internal sealed class ActivityStatistics
    {
        private ActivityStatistics(DateTime first, DateTime last)
        {
            FirstDate = first;
            LastDate = last;
            DailyTicks = new long[(last - first).Days + 1];
        }

        public DateTime FirstDate { get; }
        public DateTime LastDate { get; }
        public DateTime? FirstRecordedDate { get; private set; }
        public bool HistoryAvailable { get; private set; }
        public long[] DailyTicks { get; }
        public long TotalTicks => DailyTicks.Sum();
        public IReadOnlyList<Session> Sessions { get; private set; } = Array.Empty<Session>();
        public IReadOnlyList<GameTotal> Ranking { get; private set; } = Array.Empty<GameTotal>();
        public IReadOnlyDictionary<Guid, long[]> GameDays { get; private set; }

        public static ActivityStatistics Calculate(ActivityHistory.ActivityRecord[] history, StatisticsPeriod period,
            DateTime anchor, DateTime today, DayOfWeek startOfWeek, TimeZoneInfo zone)
        {
            anchor = anchor.Date <= today.Date ? anchor.Date : today.Date;
            var weekOffset = (7 + (int)anchor.DayOfWeek - (int)startOfWeek) % 7;
            var first = period == StatisticsPeriod.Day ? anchor :
                period == StatisticsPeriod.Week ? anchor.AddDays(-Math.Min(weekOffset, (anchor - DateTime.MinValue).Days)) :
                new DateTime(anchor.Year, period == StatisticsPeriod.Month ? anchor.Month : 1, 1);
            var periodEnd = period == StatisticsPeriod.Day ? first : period == StatisticsPeriod.Week ? first.AddDays(6) :
                first.AddMonths(period == StatisticsPeriod.Month ? 1 : 12).AddDays(-1);
            var last = periodEnd <= today.Date ? periodEnd : today.Date;
            return CalculateRange(history, first, last, zone);
        }

        public static ActivityStatistics CalculateRange(ActivityHistory.ActivityRecord[] history,
            DateTime first, DateTime last, TimeZoneInfo zone, bool includeGameDays = false, bool excludedOnly = false)
        {
            var gameDays = includeGameDays ? new Dictionary<Guid, long[]>() : null;
            var summary = new ActivityStatistics(first, last) { HistoryAvailable = history != null, GameDays = gameDays };
            if (history == null || history.Length == 0) return summary;

            var boundaries = Enumerable.Range(0, summary.DailyTicks.Length + 1)
                .Select(day => StartOfLocalDay(first.AddDays(day), zone)).ToArray();
            var sessions = new List<Session>();
            DateTimeOffset? earliest = null;
            foreach (var record in history)
            {
                var startedAt = record.AtUtc.UtcDateTime;
                if (!TrySessionEnd(record, out var endedAt)) continue;

                if (!earliest.HasValue || record.AtUtc < earliest.Value) earliest = record.AtUtc;
                if (record.Excluded != excludedOnly) continue;
                var start = Math.Max(startedAt.Ticks, boundaries[0]);
                var finish = Math.Min(endedAt, boundaries[boundaries.Length - 1]);
                if (finish <= start) continue;

                long[] perGame = null;
                if (gameDays != null && !gameDays.TryGetValue(record.GameId, out perGame))
                    gameDays.Add(record.GameId, perGame = new long[summary.DailyTicks.Length]);
                var day = Array.BinarySearch(boundaries, start);
                day = day < 0 ? ~day - 1 : day;
                for (; boundaries[day] < finish; day++)
                {
                    var ticks = Math.Max(0, Math.Min(finish, boundaries[day + 1]) - Math.Max(start, boundaries[day]));
                    summary.DailyTicks[day] += ticks;
                    if (perGame != null) perGame[day] += ticks;
                }
                sessions.Add(new Session(record, finish - start, finish - start < endedAt - startedAt.Ticks));
            }

            if (earliest.HasValue)
                summary.FirstRecordedDate = TimeZoneInfo.ConvertTime(earliest.Value, zone).Date;
            summary.Sessions = sessions.OrderByDescending(row => row.StartedAt).ToArray();
            summary.Ranking = sessions.GroupBy(row => row.GameId)
                .Select(group => new GameTotal(group.Key, group.Sum(row => row.Ticks)))
                .OrderByDescending(row => row.Ticks).ThenBy(row => row.GameId).ToArray();
            return summary;
        }

        public string DateRange => FirstDate == LastDate ? FirstDate.ToString("d") : $"{FirstDate:d} – {LastDate:d}";

        public static string GameName(Game game) => game == null ? "Game removed from library" :
            game.Hidden ? "Hidden game" : game.Name;

        public static string Duration(long ticks) => ticks > 0 && ticks < TimeSpan.TicksPerSecond
            ? "<1s" : JournalUi.Duration((ulong)(ticks / TimeSpan.TicksPerSecond));

        public static bool TrySessionEnd(ActivityHistory.ActivityRecord record, out long endTicks)
        {
            endTicks = 0;
            var seconds = record.ElapsedSeconds.GetValueOrDefault();
            var start = record.AtUtc.UtcDateTime.Ticks;
            if (record.GameId == Guid.Empty || seconds == 0 || record.AtUtc == default ||
                seconds > (ulong)((DateTime.MaxValue.Ticks - start) / TimeSpan.TicksPerSecond)) return false;
            endTicks = start + (long)seconds * TimeSpan.TicksPerSecond;
            return true;
        }

        private static long StartOfLocalDay(DateTime date, TimeZoneInfo zone)
        {
            date = DateTime.SpecifyKind(date, DateTimeKind.Unspecified);
            while (zone.IsInvalidTime(date)) date = date.AddMinutes(1);
            var offset = zone.IsAmbiguousTime(date) ? zone.GetAmbiguousTimeOffsets(date).Max() : zone.GetUtcOffset(date);
            return Math.Max(0, date.Ticks - offset.Ticks);
        }

        internal sealed class Session
        {
            public Session(ActivityHistory.ActivityRecord record, long ticks, bool partial)
            {
                Record = record;
                GameId = record.GameId;
                SourceId = record.SourceId;
                LibraryId = record.LibraryId;
                StartedAt = record.AtUtc;
                Ticks = ticks;
                Partial = partial;
            }

            public Guid GameId { get; }
            public ActivityHistory.ActivityRecord Record { get; }
            public Guid? SourceId { get; }
            public Guid LibraryId { get; }
            public DateTimeOffset StartedAt { get; }
            public long Ticks { get; }
            public bool Partial { get; }
        }

        internal sealed class GameTotal
        {
            public GameTotal(Guid gameId, long ticks)
            {
                GameId = gameId;
                Ticks = ticks;
            }

            public Guid GameId { get; }
            public long Ticks { get; }
        }
    }
}
