using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class LibraryProgressHistory
    {
        private readonly IPlayniteAPI api;
        private readonly GameJournal journal;
        private readonly Func<string> directory;
        private readonly Func<DateTime> localDate;
        private DispatcherTimer timer;
        private int pending;
        private DateTime lastCapture;

        public LibraryProgressHistory(IPlayniteAPI api, GameJournal journal, Func<string> directory, Func<DateTime> localDate = null)
        {
            this.api = api;
            this.journal = journal;
            this.directory = directory;
            this.localDate = localDate ?? (() => DateTime.Today);
        }

        public DateTime Today => DateTime.SpecifyKind(localDate().Date, DateTimeKind.Unspecified);
        public string SaveError { get; private set; }
        public event Action Changed;

        public void Start()
        {
            if (timer != null) return;
            var dispatcher = api.MainView.UIDispatcher;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(1) };
            timer.Tick += (_, __) => { if (lastCapture != Today || Volatile.Read(ref pending) != 0) Capture(); };
            api.Database.Games.ItemCollectionChanged += GamesChanged;
            api.Database.Games.ItemUpdated += GamesUpdated;
            journal.CompletionTrackingChanged += MarkPending;
            timer.Start();
            dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (timer != null) Capture(); }));
        }

        public void Stop()
        {
            if (timer == null) return;
            timer.Stop();
            timer = null;
            api.Database.Games.ItemCollectionChanged -= GamesChanged;
            api.Database.Games.ItemUpdated -= GamesUpdated;
            journal.CompletionTrackingChanged -= MarkPending;
            var dispatcher = api.MainView.UIDispatcher;
            if (dispatcher.CheckAccess() && !dispatcher.HasShutdownStarted && Volatile.Read(ref pending) != 0) Capture();
        }

        private void GamesChanged(object sender, ItemCollectionChangedEventArgs<Game> args) => MarkPending();

        private void GamesUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            if (args.UpdatedItems.Any(item => item.OldData == null || item.NewData == null ||
                item.OldData.Hidden != item.NewData.Hidden || item.OldData.PluginId != item.NewData.PluginId ||
                item.OldData.CompletionStatusId != item.NewData.CompletionStatusId)) MarkPending();
        }

        private void MarkPending() => Interlocked.Exchange(ref pending, 1);

        public IReadOnlyList<ProgressSnapshot> Read()
        {
            try
            {
                var path = StoragePath();
                var json = File.ReadAllText(path);
                if (Serialization.TryFromJson<ProgressFile>(json, out var file) && file?.Version == 1 &&
                    file.Snapshots != null && file.Snapshots.All(IsValid) &&
                    file.Snapshots.Select(snapshot => snapshot.Date).Distinct().Count() == file.Snapshots.Length)
                    return file.Snapshots.OrderBy(snapshot => snapshot.Date).ToArray();
                throw new InvalidDataException("The library progress file contains invalid snapshots.");
            }
            catch (FileNotFoundException) { return Array.Empty<ProgressSnapshot>(); }
            catch (DirectoryNotFoundException) { return Array.Empty<ProgressSnapshot>(); }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not read Cobblestone library progress.");
                return null;
            }
        }

        public void Capture()
        {
            Interlocked.Exchange(ref pending, 0);
            var today = Today;
            var saved = Read();
            if (saved == null)
            {
                MarkPending();
                return;
            }

            var labels = api.Addons?.Plugins?.OfType<LibraryPlugin>().GroupBy(plugin => plugin.Id)
                .ToDictionary(group => group.Key, group => group.First().Name) ?? new Dictionary<Guid, string>();
            var libraries = api.Database.Games.Where(game => !game.Hidden).GroupBy(game => game.PluginId)
                .OrderBy(group => group.Key).Select(group => new ProgressLibrary
                {
                    Id = group.Key,
                    Name = group.Key == Guid.Empty ? "Playnite" : labels.TryGetValue(group.Key, out var name) ? name : null,
                    Total = group.Count(),
                    Completed = group.Count(game => journal.Tracks(game.CompletionStatusId))
                }).ToArray();
            var previous = saved.FirstOrDefault(snapshot => snapshot.Date == today);
            var changed = previous == null || previous.Libraries.Length != libraries.Length ||
                !previous.Libraries.Zip(libraries, (left, right) => left.Id == right.Id && left.Name == right.Name &&
                    left.Total == right.Total && left.Completed == right.Completed).All(equal => equal);
            var next = saved.Where(snapshot => snapshot.Date != today).Append(new ProgressSnapshot { Date = today, Libraries = libraries });
            var oldError = SaveError;
            try
            {
                if (changed)
                    LocalJsonFile.Write(StoragePath(), new ProgressFile { Snapshots = next.OrderBy(snapshot => snapshot.Date).ToArray() });
                lastCapture = today;
                SaveError = null;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not save Cobblestone library progress.");
                SaveError = "The Companion couldn’t save today’s library snapshot.";
                MarkPending();
            }
            if ((changed && SaveError == null) || oldError != SaveError) Changed?.Invoke();
        }

        private string StoragePath() => Path.Combine(directory(), "library-progress-v1.json");

        private static bool IsValid(ProgressSnapshot snapshot) => snapshot != null && snapshot.Date != default &&
            snapshot.Date == snapshot.Date.Date && snapshot.Libraries != null &&
            snapshot.Libraries.All(item => item != null && item.Total > 0 && item.Completed >= 0 && item.Completed <= item.Total) &&
            snapshot.Libraries.Select(item => item.Id).Distinct().Count() == snapshot.Libraries.Length;

        private sealed class ProgressFile
        {
            public int Version { get; set; } = 1;
            public ProgressSnapshot[] Snapshots { get; set; }
        }
    }

    internal sealed class ProgressSnapshot
    {
        public DateTime Date { get; set; }
        public ProgressLibrary[] Libraries { get; set; }
    }

    internal sealed class ProgressLibrary
    {
        public Guid Id { get; set; }
        public string Name { get; set; }
        public int Total { get; set; }
        public int Completed { get; set; }
    }
}
