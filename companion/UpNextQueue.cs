using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed class UpNextQueue
    {
        public const int Capacity = 6;
        private readonly Func<string> dataDirectory;
        private readonly object gate = new object();

        public UpNextQueue(Func<string> dataDirectory) => this.dataDirectory = dataDirectory;

        public event Action Changed;

        public IReadOnlyList<Guid> Read()
        {
            lock (gate) return ReadFile(QueuePath());
        }

        public string Add(Guid id) => Change(games =>
        {
            if (id == Guid.Empty || games.Contains(id)) return false;
            games.Add(id);
            return true;
        });

        public string Remove(Guid id) => Change(games => games.Remove(id));

        public string Move(Guid id, int offset) => Change(games =>
        {
            var index = games.IndexOf(id);
            var destination = index + offset;
            if (index < 0 || destination < 0 || destination >= games.Count) return false;
            games.RemoveAt(index);
            games.Insert(destination, id);
            return true;
        });

        private string Change(Func<List<Guid>, bool> apply)
        {
            try
            {
                lock (gate)
                {
                    var path = QueuePath();
                    var games = ReadFile(path);
                    if (!apply(games)) return null;
                    if (games.Count > Capacity)
                        return "Up Next is full. Remove a game from the Notice Board to make room.";
                    Save(path, games);
                }
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not update Up Next.");
                return "Couldn’t save changes to Up Next.";
            }

            Changed?.Invoke();
            return null;
        }

        private string QueuePath() => Path.Combine(dataDirectory(), "notice-up-next.json");

        private static List<Guid> ReadFile(string path)
        {
            if (!File.Exists(path)) return new List<Guid>();
            if (Serialization.TryFromJsonFile<QueueFile>(path, out var file) && file?.Version == 1 &&
                file.Games != null && file.Games.Count <= Capacity && !file.Games.Contains(Guid.Empty) &&
                file.Games.Distinct().Count() == file.Games.Count)
                return file.Games;
            throw new InvalidDataException("The saved Up Next queue could not be read.");
        }

        private static void Save(string path, List<Guid> games)
        {
            var directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            var staging = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllText(staging, Serialization.ToJson(new QueueFile { Games = games }, true));
                if (File.Exists(path)) File.Replace(staging, path, null);
                else File.Move(staging, path);
            }
            finally
            {
                try { File.Delete(staging); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private sealed class QueueFile
        {
            public int Version { get; set; } = 1;
            public List<Guid> Games { get; set; }
        }
    }
}
