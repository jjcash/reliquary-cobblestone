using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ReliquaryCobblestone
{
    internal sealed class LibraryImport : IDisposable
    {
        private readonly IPlayniteAPI api;
        private readonly Func<string> directory;
        private readonly object sync = new object();
        private readonly Dictionary<Guid, DateTime> added = new Dictionary<Guid, DateTime>();
        private ImportBatch last;
        private bool listening;

        public LibraryImport(IPlayniteAPI api, Func<string> directory)
        {
            this.api = api;
            this.directory = directory;
        }

        public ImportBatch Last { get { lock (sync) return last; } }

        public void Start()
        {
            lock (sync)
            {
                if (listening) return;
                try
                {
                    var path = Path.Combine(directory(), "last-import.json");
                    if (File.Exists(path) && Serialization.TryFromJsonFile<ImportBatch>(path, out var stored) &&
                        stored?.Version == 1 && stored.Games?.Length > 0)
                        last = stored;
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    LogManager.GetLogger().Error(error, "Could not read the saved Library Check import.");
                }
                api.Database.Games.ItemCollectionChanged += CollectionChanged;
                listening = true;
            }
        }

        private void CollectionChanged(object sender, ItemCollectionChangedEventArgs<Game> args)
        {
            var time = DateTime.UtcNow;
            lock (sync)
            {
                foreach (var game in args.RemovedItems ?? Enumerable.Empty<Game>()) added.Remove(game.Id);
                foreach (var game in (args.AddedItems ?? Enumerable.Empty<Game>()).Where(game => game.PluginId != Guid.Empty))
                    if (!added.ContainsKey(game.Id)) added.Add(game.Id, time);
            }
        }

        public bool Complete()
        {
            lock (sync)
            {
                if (added.Count == 0) return false;
                var batch = new ImportBatch
                {
                    FirstAddedUtc = added.Values.Min(),
                    FinishedUtc = DateTime.UtcNow,
                    Games = added.Keys.ToArray()
                };
                try
                {
                    var folder = directory();
                    Directory.CreateDirectory(folder);
                    var path = Path.Combine(folder, "last-import.json");
                    var stage = path + ".tmp";
                    File.WriteAllText(stage, Serialization.ToJson(batch, true));
                    if (File.Exists(path)) File.Replace(stage, path, path + ".bak");
                    else File.Move(stage, path);
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    LogManager.GetLogger().Error(error, "Could not save the latest Library Check import.");
                }
                last = batch;
                added.Clear();
                return true;
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                if (!listening) return;
                api.Database.Games.ItemCollectionChanged -= CollectionChanged;
                listening = false;
                added.Clear();
            }
        }
    }

    internal sealed class ImportBatch
    {
        public int Version { get; set; } = 1;
        public DateTime FirstAddedUtc { get; set; }
        public DateTime FinishedUtc { get; set; }
        public Guid[] Games { get; set; }
    }
}
