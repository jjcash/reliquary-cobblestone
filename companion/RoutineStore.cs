using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed class RoutineStore
    {
        internal const int TitleLength = 80;
        internal const int StepLength = 160;
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly Func<string> dataDirectory;
        private readonly Func<DateTime> localNow;
        private readonly object gate = new object();

        public RoutineStore(Func<string> dataDirectory, Func<DateTime> localNow = null)
        {
            this.dataDirectory = dataDirectory;
            this.localNow = localNow ?? (() => DateTime.Now);
        }

        public DateTime Today => DateTime.SpecifyKind(localNow().Date, DateTimeKind.Unspecified);
        public event Action Changed;

        public string Read(Guid gameId, out RoutineFile data)
        {
            try
            {
                lock (gate) data = ReadCurrent(PathFor(gameId), Today);
                return null;
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                data = null;
                Logger.Error(error, "Could not read the game’s routines.");
                return "Couldn’t read this game’s routines.";
            }
        }

        public string Update(Guid gameId, long revision, Action<RoutineFile> change, out RoutineFile saved)
        {
            saved = null;
            try
            {
                lock (gate)
                {
                    var path = PathFor(gameId);
                    var today = Today;
                    var data = ReadCurrent(path, today);
                    if (data.Revision != revision)
                        return "These routines changed in another view. The latest version is shown.";

                    change(data);
                    AdvanceSchedules(data, today);
                    data.Revision++;
                    LocalJsonFile.Write(path, data);
                    saved = data;
                }
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                Logger.Error(error, "Could not save changes to the game’s routines.");
                return "Couldn’t save your changes.";
            }
            Changed?.Invoke();
            return null;
        }

        public IReadOnlyList<Guid> SavedGames()
        {
            try
            {
                return Directory.GetFiles(StorageDirectory(), "*.json").Select(Path.GetFileNameWithoutExtension)
                    .Select(name => Guid.TryParseExact(name, "N", out var id) ? id : Guid.Empty)
                    .Where(id => id != Guid.Empty).ToArray();
            }
            catch (DirectoryNotFoundException) { return Array.Empty<Guid>(); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Logger.Error(error, "Could not list the saved routines.");
                return Array.Empty<Guid>();
            }
        }

        private string StorageDirectory() => Path.Combine(dataDirectory(), "Routines");
        private string PathFor(Guid gameId) => Path.Combine(StorageDirectory(), gameId.ToString("N") + ".json");

        private static RoutineFile ReadCurrent(string path, DateTime today)
        {
            var data = ReadFile(path);
            if (AdvanceSchedules(data, today))
            {
                data.Revision++;
                LocalJsonFile.Write(path, data);
            }
            return data;
        }

        private static bool AdvanceSchedules(RoutineFile file, DateTime today)
        {
            var changed = false;
            foreach (var routine in file.Routines)
            {
                if (routine.Frequency == RoutineFrequency.Manual) continue;
                var period = routine.Frequency == RoutineFrequency.Daily ? today :
                    today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
                if (routine.PeriodStart.HasValue && routine.PeriodStart.Value >= period) continue;
                if (routine.PeriodStart.HasValue) routine.Steps.ForEach(step => step.Done = false);
                routine.PeriodStart = period;
                changed = true;
            }
            return changed;
        }

        private static RoutineFile ReadFile(string path)
        {
            try
            {
                var json = File.ReadAllText(path);
                if (Serialization.TryFromJson<RoutineFile>(json, out var data) && data?.Version == 1 &&
                    data.Revision > 0 && data.Revision < long.MaxValue && data.Routines != null &&
                    ValidIds(data.Routines, routine => routine?.Id) &&
                    data.Routines.All(routine => ValidText(routine.Name, TitleLength) && routine.Steps != null &&
                        ValidIds(routine.Steps, step => step?.Id) &&
                        routine.Steps.All(step => ValidText(step.Text, StepLength)) &&
                        Enum.IsDefined(typeof(RoutineFrequency), routine.Frequency) &&
                        (!routine.PeriodStart.HasValue || (routine.PeriodStart.Value == routine.PeriodStart.Value.Date &&
                            routine.PeriodStart.Value <= DateTime.MaxValue.Date.AddDays(-7))))) return data;
                throw new InvalidDataException("The routine file has an unsupported schema or invalid entries.");
            }
            catch (FileNotFoundException) { return new RoutineFile(); }
            catch (DirectoryNotFoundException) { return new RoutineFile(); }
        }

        private static bool ValidIds<T>(List<T> items, Func<T, Guid?> getId)
        {
            var ids = new HashSet<Guid>();
            return items.All(item => getId(item) is Guid id && id != Guid.Empty && ids.Add(id));
        }

        private static bool ValidText(string value, int limit) => !string.IsNullOrWhiteSpace(value) && value.Length <= limit;

    }

    internal sealed class RoutineFile
    {
        public int Version { get; set; } = 1;
        public long Revision { get; set; }
        public List<GameRoutine> Routines { get; set; } = new List<GameRoutine>();
    }

    internal sealed class GameRoutine
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; }
        public List<RoutineStep> Steps { get; set; } = new List<RoutineStep>();
        public RoutineFrequency Frequency { get; set; }
        public DateTime? PeriodStart { get; set; }

        internal DateTime? NextReset => Frequency == RoutineFrequency.Manual ? null :
            PeriodStart?.AddDays(Frequency == RoutineFrequency.Daily ? 1 : 7);
    }

    internal enum RoutineFrequency { Manual, Daily, Weekly }

    internal sealed class RoutineStep
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Text { get; set; }
        public bool Done { get; set; }
    }
}
