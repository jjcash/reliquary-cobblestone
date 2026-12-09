using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    [Flags]
    internal enum NoticePanel
    {
        None = 0, Milestone = 1, Picks = 2, Continue = 4, Spotlight = 8, Queue = 16, Reminders = 32,
        Played = 64, Added = 128, All = Milestone | Picks | Continue | Spotlight | Queue | Reminders | Played | Added
    }

    internal enum NoticeDensity { Comfortable, Compact }

    internal sealed class CompanionPreferences
    {
        public int Version { get; set; } = 1;
        public NoticePanel HiddenPanels { get; set; }
        public NoticeDensity Density { get; set; }
        public Guid[] CompletionStatuses { get; set; }

        public bool Shows(NoticePanel panel) => (HiddenPanels & panel) == 0;
    }

    internal sealed class CompanionPreferenceStore
    {
        private readonly Func<string> directory;
        public CompanionPreferences Current { get; private set; } = new CompanionPreferences();
        public string Error { get; private set; }
        public event Action Changed;

        public CompanionPreferenceStore(Func<string> directory) => this.directory = directory;

        public void Load()
        {
            try
            {
                var json = File.ReadAllText(PathForSettings());
                if (!Serialization.TryFromJson<CompanionPreferences>(json, out var saved) || saved?.Version != 1 ||
                    (saved.HiddenPanels & ~NoticePanel.All) != 0 || !Enum.IsDefined(typeof(NoticeDensity), saved.Density))
                    throw new InvalidDataException("Cobblestone settings have an unsupported version or value.");
                Current = saved;
                Error = null;
            }
            catch (FileNotFoundException) { Current = new CompanionPreferences(); Error = null; }
            catch (DirectoryNotFoundException) { Current = new CompanionPreferences(); Error = null; }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not read Cobblestone Companion settings.");
                Error = "The saved Companion settings couldn’t be read.";
            }
        }

        public string Save(CompanionPreferences preferences)
        {
            if (Error != null) return Error;
            try { Write(preferences); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not save Cobblestone Companion settings.");
                return "Cobblestone couldn’t save your settings. Try again.";
            }
            Apply(preferences);
            return null;
        }

        public void Export(string path, Guid[] effectiveStatuses)
        {
            var folder = Path.GetFullPath(directory()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            if (Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a backup location outside the Companion data folder.");
            LocalJsonFile.Write(path, CompanionPreferenceBackup.Capture(Current, effectiveStatuses));
        }

        public string LatestRecovery()
        {
            var folder = RecoveryDirectory();
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, "*.json").OrderByDescending(path => path, StringComparer.Ordinal).FirstOrDefault()
                : null;
        }

        public void Restore(CompanionPreferences restored, Guid[] effectiveStatuses)
        {
            var suffix = Guid.NewGuid().ToString("N").Substring(0, 8);
            var recovery = Path.Combine(RecoveryDirectory(), $"{DateTime.UtcNow.Ticks:X16}-{suffix}.json");
            LocalJsonFile.Write(recovery, CompanionPreferenceBackup.Capture(Current, effectiveStatuses));
            try { Write(restored); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                try { File.Delete(recovery); }
                catch (Exception cleanup) when (cleanup is IOException || cleanup is UnauthorizedAccessException)
                {
                    LogManager.GetLogger().Error(cleanup, "Could not remove an unused settings recovery copy.");
                }
                throw;
            }
            Apply(restored);
        }

        private void Write(CompanionPreferences value) => LocalJsonFile.Write(PathForSettings(), value);

        private void Apply(CompanionPreferences value)
        {
            Error = null;
            Current = value;
            Changed?.Invoke();
        }

        private string RecoveryDirectory() => Path.Combine(directory(), "settings-recovery");
        private string PathForSettings() => Path.Combine(directory(), "companion-settings-v1.json");
    }
}
