using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Input;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    public sealed class FilterShelf : INotifyPropertyChanged
    {
        private readonly IPlayniteAPI api;
        private readonly Func<string> dataDirectory;
        private IGameDatabase database => api.Database;
        private DispatcherTimer refreshTimer;
        private FilterState currentState;
        private FilterState undoState;
        private FilterState undoFrom;
        private string presetSnapshot;
        private PresetPreferences preferences;
        private int countDirty;
        private bool countNeedsSettledRead;

        public IReadOnlyList<FilterChip> Items { get; private set; } = Array.Empty<FilterChip>();
        public IReadOnlyList<FilterChip> PinnedPresets { get; private set; } = Array.Empty<FilterChip>();
        public IReadOnlyList<FilterChip> PresetChoices { get; private set; } = Array.Empty<FilterChip>();
        public bool IsAvailable => refreshTimer != null;
        public bool CanUndo => undoState != null;
        public bool HasPresets => PresetChoices.Count > 0;
        public string ResultLabel { get; private set; }
        public ICommand UndoCommand { get; }
        public ICommand CreatePostCommand { get; internal set; }
        public ICommand QuickSearchCommand { get; internal set; }
        public ICommand CreateCollageCommand { get; internal set; }
        public ICommand CreateFavoritesCommand { get; internal set; }
        public ICommand CreateRecapCommand { get; internal set; }
        public event PropertyChangedEventHandler PropertyChanged;

        public FilterShelf(IPlayniteAPI api, Func<string> dataDirectory)
        {
            this.api = api;
            this.dataDirectory = dataDirectory;
            UndoCommand = new RelayCommand(Undo);
        }

        internal void Start()
        {
            Stop();
            LoadPresets();
            // The public SDK exposes filter snapshots through MainView.
            refreshTimer = new DispatcherTimer(DispatcherPriority.Background, api.MainView.UIDispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(400)
            };
            database.Games.ItemUpdated += OnGamesUpdated;
            database.Games.ItemCollectionChanged += OnGamesChanged;
            refreshTimer.Tick += OnRefreshTick;
            refreshTimer.Start();
            Notify(nameof(IsAvailable));
            Refresh();
        }

        internal void Stop()
        {
            if (refreshTimer != null)
            {
                refreshTimer.Stop();
                refreshTimer.Tick -= OnRefreshTick;
                refreshTimer = null;
                database.Games.ItemUpdated -= OnGamesUpdated;
                database.Games.ItemCollectionChanged -= OnGamesChanged;
                Notify(nameof(IsAvailable));
            }

            currentState = null;
            presetSnapshot = null;
            ClearUndo();
        }

        private void OnRefreshTick(object sender, EventArgs args) => Refresh();
        private void OnGamesUpdated(object sender, ItemUpdatedEventArgs<Game> args) => Interlocked.Exchange(ref countDirty, 1);
        private void OnGamesChanged(object sender, ItemCollectionChangedEventArgs<Game> args) => Interlocked.Exchange(ref countDirty, 1);

        private void Refresh()
        {
            var state = new FilterState(api.MainView);
            var dirty = Interlocked.Exchange(ref countDirty, 0) != 0;
            var filtersChanged = currentState?.SettingsJson != state.SettingsJson;
            if (filtersChanged)
            {
                Items = BuildChips(state.Preset.Settings);
                Notify(nameof(Items));
            }

            if (undoFrom != null && !state.Matches(undoFrom))
            {
                ClearUndo();
            }

            if (dirty || filtersChanged || countNeedsSettledRead)
            {
                var count = api.MainView.FilteredGames?.Count ?? 0;
                var label = string.Format(CultureInfo.CurrentCulture, "{0:N0} {1}", count, count == 1 ? "game" : "games");
                if (ResultLabel != label)
                {
                    ResultLabel = label;
                    Notify(nameof(ResultLabel));
                }
            }

            countNeedsSettledRead = dirty || filtersChanged;
            currentState = state;
            RefreshPresets();
        }

        internal void Reveal(Game game)
        {
            var view = api.MainView;
            if (view.FilteredGames?.Any(visible => visible.Id == game.Id) != true)
            {
                ApplyWithUndo(() => view.ApplyFilterPreset(new FilterPreset
                {
                    Id = Guid.Empty,
                    Settings = new FilterPresetSettings()
                }));
            }

            view.SelectGame(game.Id);
        }

        private void ApplyWithUndo(Action apply)
        {
            if (!IsAvailable)
            {
                return;
            }

            var view = api.MainView;
            var before = new FilterState(view);
            var selected = view.SelectedGames?.Select(game => game.Id).ToList();
            apply();
            var after = new FilterState(view);
            if (!before.Matches(after))
            {
                undoState = before;
                undoFrom = after;
                RestoreSelection(selected);
                Notify(nameof(CanUndo));
            }

            Refresh();
        }

        private void Undo()
        {
            var view = api.MainView;
            if (undoState == null || !new FilterState(view).Matches(undoFrom))
            {
                ClearUndo();
                return;
            }

            var selected = view.SelectedGames?.Select(game => game.Id).ToList();
            var restore = undoState;
            ClearUndo();
            var saved = database.FilterPresets?[restore.Preset.Id];
            restore.Preset.Id = Guid.Empty;
            view.ApplyFilterPreset(restore.Preset);
            if (saved != null && restore.Represents(saved))
            {
                view.ApplyFilterPreset(saved.Id);
            }

            RestoreSelection(selected);
            Refresh();
        }

        private void RestoreSelection(List<Guid> selected)
        {
            if (selected?.Count > 0)
            {
                var visible = new HashSet<Guid>(api.MainView.FilteredGames.Select(game => game.Id));
                var retained = selected.Where(visible.Contains).ToList();
                if (retained.Count > 0)
                {
                    api.MainView.SelectGames(retained);
                }
            }
        }

        private void ClearUndo()
        {
            if (undoState != null)
            {
                undoState = null;
                undoFrom = null;
                Notify(nameof(CanUndo));
            }
        }

        private void RefreshPresets()
        {
            var presets = api.MainView.GetSortedFilterPresets() ?? new List<FilterPreset>();
            var signature = Serialization.ToJson(presets.Select(preset => new { preset.Id, preset.Name }));
            if (signature == presetSnapshot)
            {
                return;
            }

            presetSnapshot = signature;
            PinnedPresets = presets.Where(preset => preferences.Pins.Contains(preset.Id))
                .Select(preset => new FilterChip(preset.Name, "ReliquaryPixelBookmark", "Apply " + preset.Name,
                    () => ApplyWithUndo(() => api.MainView.ApplyFilterPreset(preset.Id)))).ToList();
            PresetChoices = presets.Select(preset =>
            {
                var verb = preferences.Pins.Contains(preset.Id) ? "Unpin " : "Pin ";
                var label = verb + preset.Name;
                return new FilterChip(label, "ReliquaryPixelBookmark", label, () => TogglePin(preset.Id));
            }).ToList();
            Notify(nameof(PinnedPresets));
            Notify(nameof(PresetChoices));
            Notify(nameof(HasPresets));
        }

        private void LoadPresets()
        {
            preferences = new PresetPreferences();
            try
            {
                var path = Path.Combine(dataDirectory(), "filter-presets.json");
                if (File.Exists(path) && Serialization.TryFromJsonFile<PresetPreferences>(path, out var saved) &&
                    saved?.Version == 1 && saved.Pins != null)
                {
                    preferences = saved;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not read Cobblestone pinned presets.");
            }
        }

        private void TogglePin(Guid id)
        {
            var next = new PresetPreferences { Pins = new List<Guid>(preferences.Pins) };
            if (!next.Pins.Remove(id))
            {
                next.Pins.Add(id);
            }

            try
            {
                var path = Path.Combine(dataDirectory(), "filter-presets.json");
                if (File.Exists(path) &&
                    (!Serialization.TryFromJsonFile<PresetPreferences>(path, out var prior) || prior?.Version != 1))
                {
                    api.Dialogs.ShowMessage("Cobblestone can’t update the saved pins file.", "Notice Board");
                    return;
                }

                var staging = path + ".tmp";
                File.WriteAllText(staging, Serialization.ToJson(next, true));
                if (File.Exists(path))
                {
                    File.Replace(staging, path, path + ".bak");
                }
                else
                {
                    File.Move(staging, path);
                }

                preferences = next;
                presetSnapshot = null;
                RefreshPresets();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not save Cobblestone pinned presets.");
                api.Dialogs.ShowMessage("Cobblestone couldn’t save the change to your pinned presets.", "Notice Board");
            }
        }

        private void Notify(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

        private FilterChip Chip(string label, string field, Action<FilterPresetSettings> remove)
        {
            var tooltip = field == null ? $"Remove {label} filter" : $"Remove {field} filter: {label}";
            return new FilterChip(label, FilterIcon(field ?? label), tooltip, () =>
            {
                if (!IsAvailable)
                {
                    return;
                }

                // Change a fresh copy so a visible chip cannot overwrite filters applied since it was drawn.
                var current = api.MainView.GetCurrentFilterSettings();
                var original = Serialization.ToJson(current);
                remove(current);
                if (original != Serialization.ToJson(current))
                {
                    ApplyWithUndo(() => api.MainView.ApplyFilterPreset(new FilterPreset { Id = Guid.Empty, Settings = current }));
                }
            });
        }

        private static string FilterIcon(string field)
        {
            switch (field)
            {
                case "Library": return "ReliquaryPixelLibrary";
                case "Platform": return "ReliquaryPixelMonitor";
                case "Favorite": return "ReliquaryGlyphStar";
                case "Installed":
                case "Not installed": return "ReliquaryGlyphInstall";
                case "Name": return "ReliquaryPixelSearch";
                case "Genre": return "ReliquaryGlyphGenre";
                case "Time played": return "ReliquaryPixelHourglass";
                case "Developer": return "ReliquaryGlyphDeveloper";
                case "Publisher": return "ReliquaryGlyphPublisher";
                default: return "ReliquaryGlyphTag";
            }
        }

        private sealed class PresetPreferences
        {
            public int Version { get; set; } = 1;
            public List<Guid> Pins { get; set; } = new List<Guid>();
        }

        private sealed class FilterState
        {
            public FilterPreset Preset { get; }
            public string SettingsJson { get; }

            public FilterState(IMainViewAPI view)
            {
                Preset = new FilterPreset
                {
                    Id = view.GetActiveFilterPreset(),
                    Settings = view.GetCurrentFilterSettings(),
                    SortingOrder = view.SortOrder,
                    SortingOrderDirection = view.SortOrderDirection,
                    GroupingOrder = view.Grouping
                };
                SettingsJson = Serialization.ToJson(Preset.Settings);
            }

            public bool Matches(FilterState other) => other != null && Preset.Id == other.Preset.Id &&
                SettingsJson == other.SettingsJson && Preset.SortingOrder == other.Preset.SortingOrder &&
                Preset.SortingOrderDirection == other.Preset.SortingOrderDirection &&
                Preset.GroupingOrder == other.Preset.GroupingOrder;

            // Applying a named preset restores only view settings that it explicitly owns.
            public bool Represents(FilterPreset saved) => SettingsJson == Serialization.ToJson(saved.Settings) &&
                (!saved.SortingOrder.HasValue || saved.SortingOrder == Preset.SortingOrder) &&
                (!saved.SortingOrderDirection.HasValue || saved.SortingOrderDirection == Preset.SortingOrderDirection) &&
                (!saved.GroupingOrder.HasValue || saved.GroupingOrder == Preset.GroupingOrder);
        }

        private List<FilterChip> BuildChips(FilterPresetSettings current)
        {
            var chips = new List<FilterChip>();
            AddIds(chips, "Library", current.Library, f => f.Library,
                id => id == Guid.Empty ? "Playnite" : api.Addons.Plugins.OfType<LibraryPlugin>()
                    .FirstOrDefault(plugin => plugin.Id == id)?.Name);
            AddFlag(chips, "Installed", current.IsInstalled, f => f.IsInstalled = false);
            AddFlag(chips, "Not installed", current.IsUnInstalled, f => f.IsUnInstalled = false);
            AddFlag(chips, "Hidden", current.Hidden, f => f.Hidden = false);
            AddFlag(chips, "Favorite", current.Favorite, f => f.Favorite = false);
            AddText(chips, "Name", current.Name, f => f.Name, f => f.Name = null);
            AddIds(chips, "Platform", current.Platform, f => f.Platform, id => database?.Platforms[id]?.Name);
            AddIds(chips, "Genre", current.Genre, f => f.Genre, id => database?.Genres[id]?.Name);
            AddIds(chips, "Developer", current.Developer, f => f.Developer, id => database?.Companies[id]?.Name);
            AddIds(chips, "Publisher", current.Publisher, f => f.Publisher, id => database?.Companies[id]?.Name);
            AddIds(chips, "Category", current.Category, f => f.Category, id => database?.Categories[id]?.Name);
            AddIds(chips, "Tag", current.Tag, f => f.Tag, id => database?.Tags[id]?.Name);
            AddIds(chips, "Feature", current.Feature, f => f.Feature, id => database?.Features[id]?.Name);
            AddIds(chips, "Completion status", current.CompletionStatuses, f => f.CompletionStatuses,
                id => database?.CompletionStatuses[id]?.Name);
            AddIds(chips, "Series", current.Series, f => f.Series, id => database?.Series[id]?.Name);
            AddIds(chips, "Region", current.Region, f => f.Region, id => database?.Regions[id]?.Name);
            AddIds(chips, "Source", current.Source, f => f.Source, id => database?.Sources[id]?.Name);
            AddIds(chips, "Age rating", current.AgeRating, f => f.AgeRating, id => database?.AgeRatings[id]?.Name);
            AddValues(chips, "Release year", current.ReleaseYear?.Values, f => f.ReleaseYear?.Values,
                (f, values) => f.ReleaseYear.Values = values, value => value);
            AddText(chips, "Version", current.Version, f => f.Version, f => f.Version = null);
            AddEnums(chips, "Time played", current.PlayTime, f => f.PlayTime, typeof(PlaytimeCategory));
            AddEnums(chips, "Install size", current.InstallSize, f => f.InstallSize, typeof(InstallSizeGroup));
            AddEnums(chips, "Personal score", current.UserScore, f => f.UserScore, typeof(ScoreGroup));
            AddEnums(chips, "Community score", current.CommunityScore, f => f.CommunityScore, typeof(ScoreGroup));
            AddEnums(chips, "Critic score", current.CriticScore, f => f.CriticScore, typeof(ScoreGroup));
            AddEnums(chips, "Last played", current.LastActivity, f => f.LastActivity, typeof(PastTimeSegment));
            AddEnums(chips, "Recent activity", current.RecentActivity, f => f.RecentActivity, typeof(PastTimeSegment));
            AddEnums(chips, "Date added", current.Added, f => f.Added, typeof(PastTimeSegment));
            AddEnums(chips, "Date modified", current.Modified, f => f.Modified, typeof(PastTimeSegment));
            return chips;
        }

        private void AddFlag(List<FilterChip> chips, string label, bool enabled, Action<FilterPresetSettings> clear)
        {
            if (enabled)
            {
                chips.Add(Chip(label, null, clear));
            }
        }

        private void AddText(List<FilterChip> chips, string field, string text,
            Func<FilterPresetSettings, string> read, Action<FilterPresetSettings> clear)
        {
            if (!string.IsNullOrEmpty(text))
            {
                chips.Add(Chip(text, field, f =>
                {
                    if (read(f) == text)
                    {
                        clear(f);
                    }
                }));
            }
        }

        private void AddIds(List<FilterChip> chips, string field, IdItemFilterItemProperties current,
            Func<FilterPresetSettings, IdItemFilterItemProperties> read, Func<Guid, string> display)
        {
            AddValues(chips, field, current?.Ids, f => read(f)?.Ids, (f, ids) => read(f).Ids = ids,
                id => display(id) ?? (id == Guid.Empty ? "None" : "Unavailable"));

            foreach (var term in SplitTerms(current?.Text).Distinct())
            {
                chips.Add(Chip(term, field, f =>
                {
                    var state = read(f);
                    if (state != null)
                    {
                        state.Text = string.Join(", ",
                            SplitTerms(state.Text).Where(value => value != term));
                    }
                }));
            }
        }

        private static IEnumerable<string> SplitTerms(string text)
        {
            return (text ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(value => value.Trim()).Where(value => value.Length > 0);
        }

        private void AddEnums(List<FilterChip> chips, string field, EnumFilterItemProperties current,
            Func<FilterPresetSettings, EnumFilterItemProperties> read, Type enumType)
        {
            AddValues(chips, field, current?.Values, f => read(f)?.Values, (f, values) => read(f).Values = values, value =>
            {
                var name = Enum.GetName(enumType, value);
                if (name == null)
                {
                    return value.ToString();
                }

                return Regex.Replace(name, "(?<=[a-z])(?=[A-Z0-9])|(?<=[0-9])(?=[A-Z])", " ");
            });
        }

        private void AddValues<T>(List<FilterChip> chips, string field, List<T> values,
            Func<FilterPresetSettings, List<T>> read, Action<FilterPresetSettings, List<T>> write, Func<T, string> display)
        {
            if (values == null)
            {
                return;
            }

            foreach (var value in values.Distinct())
            {
                chips.Add(Chip(display(value), field, f =>
                {
                    var active = read(f);
                    if (active != null)
                    {
                        write(f, active.Where(item => !EqualityComparer<T>.Default.Equals(item, value)).ToList());
                    }
                }));
            }
        }
    }

    public sealed class FilterChip : ICommand
    {
        private readonly Action remove;
        public string Label { get; }
        public string RemoveLabel { get; }
        public string Icon { get; }

        internal FilterChip(string label, string icon, string tooltip, Action remove)
        {
            Label = label;
            Icon = icon;
            RemoveLabel = tooltip;
            this.remove = remove;
        }

        public bool CanExecute(object parameter) => true;
        public void Execute(object parameter) => remove();
        public event EventHandler CanExecuteChanged { add { } remove { } }
    }
}
