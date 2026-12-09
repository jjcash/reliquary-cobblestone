using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;

namespace ReliquaryCobblestone
{
    internal sealed class PdfReadingStore
    {
        private readonly string path;
        private readonly string fingerprint;
        public PdfReadingStore(string dataPath, Guid gameId, string fingerprint)
        {
            path = Path.Combine(dataPath, "PdfReading", gameId.ToString("N") + ".json");
            this.fingerprint = fingerprint;
        }

        public PdfReadingState Read()
        {
            var readings = ReadIndex();
            if (!readings.Manuals.TryGetValue(fingerprint, out var state)) return new PdfReadingState();
            if (state == null || state.Bookmarks == null || state.Notes == null)
                throw new InvalidDataException("The saved PDF reading data could not be read.");
            return state;
        }

        public void Write(PdfReadingState state)
        {
            var readings = ReadIndex();
            readings.Manuals[fingerprint] = state;
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            var staging = Path.Combine(directory, Path.GetRandomFileName());
            var created = false;
            try
            {
                using (var file = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(file))
                {
                    created = true;
                    writer.Write(Serialization.ToJson(readings, true));
                }
                if (File.Exists(path)) File.Replace(staging, path, null);
                else File.Move(staging, path);
            }
            finally
            {
                if (created)
                {
                    try { File.Delete(staging); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private ReadingIndex ReadIndex()
        {
            if (!File.Exists(path)) return new ReadingIndex();
            if (Serialization.TryFromJsonFile<ReadingIndex>(path, out var index) && index?.Version == 1 && index.Manuals != null)
                return index;
            throw new InvalidDataException("The saved PDF reading data could not be read.");
        }

        private sealed class ReadingIndex
        {
            public int Version { get; set; } = 1;
            public Dictionary<string, PdfReadingState> Manuals { get; set; } = new Dictionary<string, PdfReadingState>();
        }
    }

    internal sealed class PdfReadingState
    {
        public int Page { get; set; } = 1;
        public List<PdfBookmark> Bookmarks { get; set; } = new List<PdfBookmark>();
        public Dictionary<int, string> Notes { get; set; } = new Dictionary<int, string>();
    }

    internal sealed class PdfBookmark
    {
        public int Page { get; set; }
        public string Name { get; set; }
        public string Label => $"Page {Page} · {Name}";
    }
}
