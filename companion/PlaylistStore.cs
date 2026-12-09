using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed class PlaylistStore
    {
        public const int NameLimit = 80;
        private readonly Func<string> dataDirectory;
        private readonly object gate = new object();

        public PlaylistStore(Func<string> dataDirectory) => this.dataDirectory = dataDirectory;

        public event Action Changed;

        public string Read(out PlaylistFile file)
        {
            try
            {
                lock (gate) file = ReadFile(PathForStorage());
                return null;
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                file = null;
                LogManager.GetLogger().Error(error, "Could not read Cobblestone playlists.");
                return "Couldn’t read the saved playlists.";
            }
        }

        public string Update(long revision, Func<PlaylistFile, string> edit, out PlaylistFile file)
        {
            file = null;
            try
            {
                lock (gate)
                {
                    var path = PathForStorage();
                    var saved = ReadFile(path);
                    file = saved;
                    if (saved.Revision != revision) return "Playlists changed in another view. The latest version is shown.";
                    var problem = edit(saved);
                    if (problem != null) return problem;
                    if (saved.SpotlightId.HasValue && !saved.Lists.Any(list => list.Id == saved.SpotlightId))
                        saved.SpotlightId = null;
                    saved.Revision++;
                    LocalJsonFile.Write(path, saved);
                }
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                file = null;
                LogManager.GetLogger().Error(error, "Could not save Cobblestone playlists.");
                return "Couldn’t save the playlists.";
            }
            Changed?.Invoke();
            return null;
        }

        private string PathForStorage() => Path.Combine(dataDirectory(), "playlists.json");

        private static PlaylistFile ReadFile(string path)
        {
            try
            {
                var json = File.ReadAllText(path);
                if (Serialization.TryFromJson<PlaylistFile>(json, out var file) && file?.Version == 1 &&
                    file.Revision > 0 && file.Revision < long.MaxValue && file.Lists != null && ValidLists(file.Lists))
                    return file;
                throw new InvalidDataException("The playlist data has an unsupported schema or invalid entries.");
            }
            catch (FileNotFoundException) { return new PlaylistFile(); }
            catch (DirectoryNotFoundException) { return new PlaylistFile(); }
        }

        private static bool ValidLists(IEnumerable<GamePlaylist> lists)
        {
            var ids = new HashSet<Guid>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return lists.All(list => list != null && list.Id != Guid.Empty && ids.Add(list.Id) &&
                !string.IsNullOrWhiteSpace(list.Name) && list.Name.Length <= NameLimit && list.Name == list.Name.Trim() &&
                names.Add(list.Name) && list.Games != null && !list.Games.Contains(Guid.Empty) &&
                list.Games.Distinct().Count() == list.Games.Count);
        }
    }

    internal sealed class PlaylistFile
    {
        public int Version { get; set; } = 1;
        public long Revision { get; set; }
        public Guid? SpotlightId { get; set; }
        public List<GamePlaylist> Lists { get; set; } = new List<GamePlaylist>();
    }

    internal sealed class GamePlaylist
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; }
        public List<Guid> Games { get; set; } = new List<Guid>();
    }
}
