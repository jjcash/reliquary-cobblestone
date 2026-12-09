using Playnite.SDK.Data;
using System;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed class CompanionPreferenceBackup
    {
        private const string FormatName = "Cobblestone Companion settings";
        private const int MaximumBytes = 256 * 1024;

        public string Format { get; set; }
        public int Version { get; set; }
        public int? HiddenPanels { get; set; }
        public int? Density { get; set; }
        public Guid[] CompletionStatuses { get; set; }

        public static CompanionPreferenceBackup Capture(CompanionPreferences current, Guid[] statuses) =>
            new CompanionPreferenceBackup
            {
                Format = FormatName,
                Version = 1,
                HiddenPanels = (int)current.HiddenPanels,
                Density = (int)current.Density,
                CompletionStatuses = statuses.Distinct().ToArray()
            };

        public static CompanionPreferences Read(string path)
        {
            using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var reader = new StreamReader(file))
            {
                if (file.Length > MaximumBytes)
                    throw new InvalidDataException("The file is too large for a Companion settings backup.");
                if (!Serialization.TryFromJson<CompanionPreferenceBackup>(reader.ReadToEnd(), out var backup) ||
                    backup?.Format != FormatName)
                    throw new InvalidDataException("Choose a Cobblestone Companion settings backup.");
                if (backup.Version != 1)
                    throw new InvalidDataException("This settings backup uses an unsupported version.");
                if (!backup.HiddenPanels.HasValue || ((NoticePanel)backup.HiddenPanels.Value & ~NoticePanel.All) != 0 ||
                    !backup.Density.HasValue || !Enum.IsDefined(typeof(NoticeDensity), backup.Density.Value) ||
                    backup.CompletionStatuses == null)
                    throw new InvalidDataException("The settings backup contains incomplete or invalid preferences.");

                return new CompanionPreferences
                {
                    HiddenPanels = (NoticePanel)backup.HiddenPanels.Value,
                    Density = (NoticeDensity)backup.Density.Value,
                    CompletionStatuses = backup.CompletionStatuses.Distinct().ToArray()
                };
            }
        }
    }
}
