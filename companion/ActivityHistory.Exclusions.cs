using System;
using System.Collections.Generic;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed partial class ActivityHistory
    {
        private readonly HashSet<(Guid Game, Guid Event, DateTimeOffset Start, ulong? Length)> excludedSessions =
            new HashSet<(Guid, Guid, DateTimeOffset, ulong?)>();

        public string SetSessionExcluded(ActivityRecord record, bool excluded)
        {
            lock (gate)
            {
                Load();
                if (!loaded) return "The Companion couldn’t read its session history.";
                var key = SessionKey(record);
                if (!sessions.Any(session => SessionKey(session) == key)) return "This session is no longer in the history.";
                if (excludedSessions.Contains(key) == excluded) return null;
                return Append(new ActivityRecord
                {
                    Kind = excluded ? "session-excluded" : "session-restored",
                    GameId = record.GameId,
                    EventId = record.EventId,
                    AtUtc = record.AtUtc,
                    ElapsedSeconds = record.ElapsedSeconds
                }) ? null : "The Companion couldn’t save the session change.";
            }
        }

        private void ApplySessionExclusion(ActivityRecord record)
        {
            if (!ActivityStatistics.TrySessionEnd(record, out _)) return;
            var key = SessionKey(record);
            if (record.Kind == "session-excluded") excludedSessions.Add(key);
            else excludedSessions.Remove(key);
            ActivityRecord latest = null;
            foreach (var session in sessions)
            {
                if (session.GameId == record.GameId && !excludedSessions.Contains(SessionKey(session)) &&
                    (latest == null || session.AtUtc >= latest.AtUtc)) latest = session;
            }
            if (latest == null) lastSessions.Remove(record.GameId);
            else lastSessions[record.GameId] = latest;
        }

        private static (Guid Game, Guid Event, DateTimeOffset Start, ulong? Length) SessionKey(ActivityRecord record) =>
            (record.GameId, record.EventId, record.AtUtc, record.ElapsedSeconds);
    }
}
