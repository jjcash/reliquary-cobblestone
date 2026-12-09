using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed partial class ActivityHistory
    {
        private readonly Func<string> dataDirectory;
        private readonly object gate = new object();
        private readonly Dictionary<Guid, DateTimeOffset> sessionStarts = new Dictionary<Guid, DateTimeOffset>();
        private readonly Dictionary<Guid, ActivityRecord> lastSessions = new Dictionary<Guid, ActivityRecord>();
        private readonly List<ActivityRecord> sessions = new List<ActivityRecord>();
        private readonly List<ActivityRecord> completions = new List<ActivityRecord>();
        private readonly List<ActivityRecord> installChanges = new List<ActivityRecord>();
        private bool loaded;

        public ActivityHistory(Func<string> dataDirectory)
        {
            this.dataDirectory = dataDirectory;
        }

        public void Start(Game game)
        {
            lock (gate)
            {
                if (!sessionStarts.ContainsKey(game.Id))
                {
                    sessionStarts.Add(game.Id, DateTimeOffset.UtcNow);
                }
            }
        }

        public void Stop(Game game, ulong elapsedSeconds)
        {
            lock (gate)
            {
                if (!sessionStarts.TryGetValue(game.Id, out var startedAt))
                {
                    return;
                }

                sessionStarts.Remove(game.Id);
                if (elapsedSeconds > 0)
                {
                    Append(new ActivityRecord
                    {
                        Kind = "session",
                        EventId = Guid.NewGuid(),
                        GameId = game.Id,
                        LibraryId = game.PluginId,
                        SourceId = game.SourceId,
                        AtUtc = startedAt,
                        ElapsedSeconds = elapsedSeconds
                    });
                }
            }
        }

        public bool InstallChanged(Game game, bool installed)
        {
            if (game == null || game.Id == Guid.Empty) return false;
            lock (gate)
            {
                return Append(new ActivityRecord
                {
                    Kind = installed ? "installed" : "uninstalled",
                    GameId = game.Id,
                    LibraryId = game.PluginId,
                    AtUtc = DateTimeOffset.UtcNow
                });
            }
        }

        public ActivityRecord[] ReadInstallChanges()
        {
            lock (gate)
            {
                Load();
                return loaded ? installChanges.ToArray() : null;
            }
        }

        public ActivityRecord LastSession(Guid gameId)
        {
            lock (gate)
            {
                Load();
                return lastSessions.TryGetValue(gameId, out var session) ? session : null;
            }
        }

        public ActivityRecord[] ReadSessions()
        {
            lock (gate)
            {
                Load();
                return loaded ? sessions.Select(record => excludedSessions.Contains(SessionKey(record)) ?
                    record.WithExclusion() : record).ToArray() : null;
            }
        }

        public ActivityRecord CompletionFor(Guid gameId, Guid statusId)
        {
            lock (gate)
            {
                Load();
                return completions.LastOrDefault(record => record.GameId == gameId && record.StatusId == statusId);
            }
        }

        public ActivityRecord[] RecentCompletions()
        {
            lock (gate)
            {
                Load();
                return completions.AsEnumerable().Reverse().ToArray();
            }
        }

        public Guid Complete(Game game)
        {
            lock (gate)
            {
                var record = new ActivityRecord
                {
                    EventId = Guid.NewGuid(), Kind = "completion", GameId = game.Id, LibraryId = game.PluginId,
                    AtUtc = DateTimeOffset.UtcNow, StatusId = game.CompletionStatusId, ElapsedSeconds = game.Playtime
                };
                return Append(record) ? record.EventId : Guid.Empty;
            }
        }

        public void Revert(Guid gameId, Guid completionId)
        {
            if (completionId != Guid.Empty)
            {
                lock (gate)
                {
                    Append(new ActivityRecord
                    {
                        Kind = "completion-undone", GameId = gameId, EventId = completionId, AtUtc = DateTimeOffset.UtcNow
                    });
                }
            }
        }

        private string LogPath() => Path.Combine(dataDirectory(), "activity-v1.jsonl");

        private void Load()
        {
            if (loaded)
            {
                return;
            }

            try
            {
                var path = LogPath();
                if (File.Exists(path))
                {
                    foreach (var line in File.ReadLines(path))
                    {
                        if (Serialization.TryFromJson<ActivityRecord>(line, out var record) && record?.Version == 1)
                        {
                            Apply(record);
                        }
                    }
                }

                loaded = true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                lastSessions.Clear();
                sessions.Clear();
                excludedSessions.Clear();
                completions.Clear();
                installChanges.Clear();
                LogManager.GetLogger().Error(error, "Could not read Cobblestone activity.");
            }
        }

        private void Apply(ActivityRecord record)
        {
            switch (record.Kind)
            {
                case "session":
                    sessions.Add(record);
                    if (!excludedSessions.Contains(SessionKey(record)) &&
                        (!lastSessions.TryGetValue(record.GameId, out var last) || record.AtUtc >= last.AtUtc))
                        lastSessions[record.GameId] = record;
                    break;
                case "session-excluded":
                case "session-restored":
                    ApplySessionExclusion(record);
                    break;
                case "completion":
                    completions.Add(record);
                    break;
                case "completion-undone":
                    completions.RemoveAll(entry => entry.GameId == record.GameId && entry.EventId == record.EventId);
                    break;
                case "installed":
                case "uninstalled":
                    if (record.GameId != Guid.Empty && record.AtUtc != default) installChanges.Add(record);
                    break;
            }
        }

        private bool Append(ActivityRecord record)
        {
            try
            {
                Load();
                var path = LogPath();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var json = Serialization.ToJson(record, false);
                using (var stream = new FileStream(path,
                    FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read))
                {
                    // Keep subsequent records readable if the previous write stopped mid-line.
                    var needsSeparator = false;
                    if (stream.Length > 0)
                    {
                        stream.Seek(-1, SeekOrigin.End);
                        needsSeparator = stream.ReadByte() != '\n';
                    }

                    using (var writer = new StreamWriter(stream))
                    {
                        if (needsSeparator)
                        {
                            writer.WriteLine();
                        }

                        writer.WriteLine(json);
                    }
                }

                if (loaded)
                {
                    Apply(record);
                }

                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not save Cobblestone activity.");
                return false;
            }
        }

        internal sealed class ActivityRecord
        {
            public int Version { get; set; } = 1;
            public string Kind { get; set; }
            public Guid GameId { get; set; }
            public Guid LibraryId { get; set; }
            public Guid? SourceId { get; set; }
            public DateTimeOffset AtUtc { get; set; }
            public ulong? ElapsedSeconds { get; set; }
            public Guid EventId { get; set; }
            public Guid StatusId { get; set; }

            [DontSerialize]
            public bool Excluded { get; private set; }

            internal ActivityRecord WithExclusion()
            {
                var record = (ActivityRecord)MemberwiseClone();
                record.Excluded = true;
                return record;
            }
        }
    }
}
