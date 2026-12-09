using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Record = ReliquaryCobblestone.ActivityHistory.ActivityRecord;

namespace ReliquaryCobblestone
{
    internal sealed class ActivityImport
    {
        public List<Record> Candidates { get; } = new List<Record>();
        public int UnmatchedFiles { get; private set; }
        public int UnreadableFiles { get; private set; }
        public int InvalidSessions { get; private set; }

        public static ActivityImport Read(string folder, IReadOnlyDictionary<Guid, Guid> libraryByGame, DateTimeOffset now)
        {
            var import = new ActivityImport();
            foreach (var path in Directory.EnumerateFiles(folder, "*.json"))
            {
                if (!Guid.TryParse(Path.GetFileNameWithoutExtension(path), out var gameId)) continue;
                if (!libraryByGame.TryGetValue(gameId, out var libraryId))
                {
                    import.UnmatchedFiles++;
                    continue;
                }

                try
                {
                    if (!Serialization.TryFromJson<SourceGame>(File.ReadAllText(path), out var game) ||
                        game?.Items == null || (game.Id != Guid.Empty && game.Id != gameId))
                    {
                        import.UnreadableFiles++;
                        continue;
                    }

                    foreach (var entry in game.Items)
                    {
                        // GameActivity records DateSession in UTC. Older JSON may omit the offset.
                        var start = entry?.ParsedDate?.ToUniversalTime() ?? default;
                        var record = new Record { Kind = "session", GameId = gameId, LibraryId = libraryId,
                            AtUtc = start, ElapsedSeconds = entry?.ElapsedSeconds, SourceId = entry?.SourceID };
                        if (ActivityStatistics.TrySessionEnd(record, out var end) && end <= now.UtcDateTime.Ticks)
                            import.Candidates.Add(record);
                        else import.InvalidSessions++;
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    import.UnreadableFiles++;
                }
            }

            return import;
        }

        private sealed class SourceGame
        {
            public Guid Id { get; set; }
            public List<SourceSession> Items { get; set; }
        }

        private sealed class SourceSession
        {
            public string DateSession
            {
                set
                {
                    if (DateTimeOffset.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var instant)) ParsedDate = instant;
                }
            }
            [DontSerialize]
            public DateTimeOffset? ParsedDate { get; private set; }
            public ulong? ElapsedSeconds { get; set; }
            public Guid? SourceID { get; set; }
        }
    }

    internal sealed class ActivityImportReview
    {
        public bool HistoryAvailable { get; }
        public List<Record> Ready { get; } = new List<Record>();
        public int Duplicates { get; private set; }
        public int Overlaps { get; private set; }

        public ActivityImportReview(Record[] existing, IEnumerable<Record> candidates)
        {
            HistoryAvailable = existing != null;
            if (!HistoryAvailable) return;
            var byGame = existing.Where(record => ActivityStatistics.TrySessionEnd(record, out _)).ToLookup(record => record.GameId);
            foreach (var group in candidates.GroupBy(record => record.GameId))
            {
                var saved = byGame[group.Key].OrderBy(record => record.AtUtc).ToArray();
                var next = 0;
                var active = new List<Record>();
                Record lastAccepted = null;
                foreach (var candidate in group.OrderBy(record => record.AtUtc).ThenByDescending(record => record.ElapsedSeconds))
                {
                    var start = candidate.AtUtc.UtcDateTime.Ticks;
                    ActivityStatistics.TrySessionEnd(candidate, out var end);
                    // Iterate by candidate start. Keep every saved interval that could still intersect.
                    while (next < saved.Length && saved[next].AtUtc.UtcDateTime.Ticks < end)
                        active.Add(saved[next++]);
                    active.RemoveAll(record => Finish(record) <= start);
                    var overlaps = active.Where(record => record.AtUtc.UtcDateTime.Ticks < end);
                    if (lastAccepted != null && Finish(lastAccepted) > start)
                        overlaps = overlaps.Concat(new[] { lastAccepted });
                    if (overlaps.Any(record => record.ElapsedSeconds == candidate.ElapsedSeconds &&
                        Math.Abs((record.AtUtc - candidate.AtUtc).TotalSeconds) <= 5))
                        Duplicates++;
                    else if (overlaps.Any())
                        Overlaps++;
                    else
                    {
                        Ready.Add(candidate);
                        lastAccepted = candidate;
                    }
                }
            }
        }

        private static long Finish(Record record)
        {
            ActivityStatistics.TrySessionEnd(record, out var ticks);
            return ticks;
        }
    }
}
