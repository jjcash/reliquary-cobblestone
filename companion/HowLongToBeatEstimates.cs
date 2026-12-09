using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed class HowLongToBeatEstimates
    {
        private const int CurrentVersion = 1;
        private const long MaxExportBytes = 64L * 1024 * 1024;
        internal const string DurationTagPrefix = "[HLTB] ";
        private readonly Func<string> dataDirectory;

        public HowLongToBeatEstimates(Func<string> dataDirectory)
        {
            this.dataDirectory = dataDirectory;
        }

        private string SnapshotPath => Path.Combine(dataDirectory(), "howlongtobeat-estimates-v1.json");

        internal static bool IsDurationTag(string name) =>
            name?.StartsWith(DurationTagPrefix, StringComparison.OrdinalIgnoreCase) == true &&
            name.Skip(DurationTagPrefix.Length).Any(char.IsDigit);

        public EstimateSnapshot Load()
        {
            var path = SnapshotPath;
            if (!File.Exists(path)) return new EstimateSnapshot();
            if (!Serialization.TryFromJson<EstimateSnapshot>(File.ReadAllText(path), out var snapshot) ||
                snapshot?.Version != CurrentVersion || snapshot.Estimates == null ||
                snapshot.Estimates.Any(row => row == null || !row.IsUsable) ||
                snapshot.Estimates.Select(row => row.GameId).Distinct().Count() != snapshot.Estimates.Length)
                throw new InvalidDataException("The saved estimate snapshot could not be read. Import an export to replace it.");
            return snapshot;
        }

        public static EstimateImport ReadExport(string path, ISet<Guid> knownGames)
        {
            if (new FileInfo(path).Length > MaxExportBytes)
                throw new InvalidDataException("Choose a HowLongToBeat JSON export smaller than 64 MB.");
            if (!Serialization.TryFromJson<EstimateRow[]>(File.ReadAllText(path), out var rows) || rows == null)
                throw new InvalidDataException("Choose the file created by HowLongToBeat’s Export JSON action.");

            var result = new EstimateImport();
            var matches = new Dictionary<Guid, EstimateRow>();
            foreach (var row in rows)
            {
                if (row == null || !row.IsUsable) result.Unusable++;
                else if (!knownGames.Contains(row.GameId)) result.Unmatched++;
                else if (matches.TryGetValue(row.GameId, out var existing))
                {
                    if (!Enumerable.Range(0, EstimateRow.Labels.Length).All(mode => row.Seconds(mode) == existing.Seconds(mode)))
                        throw new InvalidDataException("This export has conflicting estimates for the same Playnite game.");
                    result.Duplicates++;
                }
                else matches.Add(row.GameId, row);
            }
            result.Rows = matches.Values.ToArray();
            return result;
        }

        public EstimateSnapshot Save(EstimateRow[] rows)
        {
            var snapshot = new EstimateSnapshot { ImportedAt = DateTimeOffset.UtcNow, Estimates = rows };
            LocalJsonFile.Write(SnapshotPath, snapshot);
            return snapshot;
        }

        internal sealed class EstimateImport
        {
            public EstimateRow[] Rows { get; set; }
            public int Unusable { get; set; }
            public int Unmatched { get; set; }
            public int Duplicates { get; set; }
        }

        internal sealed class EstimateSnapshot
        {
            public int Version { get; set; } = CurrentVersion;
            public DateTimeOffset? ImportedAt { get; set; }
            public EstimateRow[] Estimates { get; set; } = Array.Empty<EstimateRow>();
        }

        internal sealed class EstimateRow
        {
            internal static readonly string[] Labels =
                { "Main story", "Main + extras", "Completionist", "Solo", "Co-op", "Versus" };

            public Guid GameId { get; set; }
            public long Main { get; set; }
            public long MainExtra { get; set; }
            public long Completionist { get; set; }
            public long Solo { get; set; }
            public long CoOp { get; set; }
            public long Vs { get; set; }

            [DontSerialize]
            public bool IsUsable
            {
                get
                {
                    if (GameId == Guid.Empty) return false;
                    var known = false;
                    for (var mode = 0; mode < Labels.Length; mode++)
                    {
                        var seconds = Seconds(mode);
                        if (seconds < 0 || seconds > TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerSecond) return false;
                        known |= seconds > 0;
                    }
                    return known;
                }
            }

            public long Seconds(int mode)
            {
                switch (mode)
                {
                    case 0: return Main;
                    case 1: return MainExtra;
                    case 2: return Completionist;
                    case 3: return Solo;
                    case 4: return CoOp;
                    case 5: return Vs;
                    default: throw new ArgumentOutOfRangeException(nameof(mode));
                }
            }
        }
    }
}
