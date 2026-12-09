using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using EstimateRow = ReliquaryCobblestone.HowLongToBeatEstimates.EstimateRow;
using EstimateSnapshot = ReliquaryCobblestone.HowLongToBeatEstimates.EstimateSnapshot;

namespace ReliquaryCobblestone
{
    internal sealed partial class HowLongToBeatPage : UserControl
    {
        private const int PageSize = 12;
        private readonly IPlayniteAPI api;
        private readonly HowLongToBeatEstimates store;
        private readonly Action<Guid> openDetails;
        private readonly Grid layout;
        private readonly ListView table;
        private readonly ComboBox library;
        private readonly ComboBox platform;
        private readonly ComboBox year;
        private readonly ComboBox mode;
        private readonly ComboBox sort;
        private readonly TextBox query;
        private readonly CheckBox installed;
        private readonly CheckBox unplayed;
        private LibraryRow[] libraryRows = Array.Empty<LibraryRow>();
        private LibraryRow[] matches = Array.Empty<LibraryRow>();
        private EstimateSnapshot snapshot;
        private int page;
        private bool open;
        private bool readingChoices;

        public HowLongToBeatPage(IPlayniteAPI api, HowLongToBeatEstimates store, Action<Guid> openDetails)
        {
            this.api = api;
            this.store = store;
            this.openDetails = openDetails;
            layout = JournalUi.LoadLayout("HowLongToBeatPage");
            Content = layout;
            library = Get<ComboBox>("LibraryFilter");
            platform = Get<ComboBox>("PlatformFilter");
            year = Get<ComboBox>("YearFilter");
            mode = Get<ComboBox>("EstimateMode");
            sort = Get<ComboBox>("EstimateSort");
            query = Get<TextBox>("GameSearch");
            installed = Get<CheckBox>("InstalledOnly");
            unplayed = Get<CheckBox>("UnplayedOnly");
            mode.ItemsSource = EstimateRow.Labels;
            mode.SelectedIndex = 0;
            sort.ItemsSource = new[] { "Game title", "Shortest estimate", "Longest estimate", "Most played" };
            sort.SelectedIndex = 0;
            table = Get<ListView>("EstimateTable");
            if (TryFindResource("ReliquaryCaptureHeader") is Style header)
                ((GridView)table.View).ColumnHeaderContainerStyle = header;
            foreach (var choice in new[] { library, platform, year, mode, sort })
                choice.SelectionChanged += (_, __) => ApplyFilters(true);
            installed.Click += (_, __) => ApplyFilters(true);
            unplayed.Click += (_, __) => ApplyFilters(true);
            query.TextChanged += (_, __) => ApplyFilters(true);
            table.SelectionChanged += (_, __) => RenderComparison();
            Get<Button>("PreviousEstimates").Click += (_, __) => { page--; RenderPage(); };
            Get<Button>("NextEstimates").Click += (_, __) => { page++; RenderPage(); };
            Get<Button>("ShowDetails").Click += (_, __) =>
            {
                if (table.SelectedItem is LibraryRow row) this.openDetails(row.Game.Id);
            };
            Get<Button>("ImportEstimates").Click += async (_, __) => await ImportEstimates();
            Get<Button>("RefreshLibrary").Click += (_, __) => RefreshLibrary();
            SizeChanged += (_, args) => PositionCharts(args.NewSize.Width);
        }

        public void Open()
        {
            open = true;
            RefreshLibrary();
        }

        public void Close() => open = false;

        private void RefreshLibrary()
        {
            if (snapshot == null)
            {
                try { snapshot = store.Load(); }
                catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
                {
                    Feedback(error is InvalidDataException ? error.Message : "The estimate snapshot could not be opened.");
                }
            }

            var estimates = (snapshot?.Estimates ?? Array.Empty<EstimateRow>()).ToDictionary(row => row.GameId);
            var tags = (api.Database.Tags?.AsEnumerable() ?? Enumerable.Empty<Tag>())
                .Where(tag => HowLongToBeatEstimates.IsDurationTag(tag.Name))
                .ToDictionary(tag => tag.Id, tag => tag.Name.Substring(HowLongToBeatEstimates.DurationTagPrefix.Length));
            var libraryNames = api.Addons?.Plugins?.OfType<LibraryPlugin>()
                .GroupBy(plugin => plugin.Id).ToDictionary(group => group.Key, group => group.First().Name)
                ?? new Dictionary<Guid, string>();
            libraryRows = api.Database.Games.Where(game => !game.Hidden)
                .Select(game =>
                {
                    estimates.TryGetValue(game.Id, out var estimate);
                    var ranges = (game.TagIds ?? Enumerable.Empty<Guid>()).Where(tags.ContainsKey)
                        .Select(id => tags[id]).Distinct().OrderBy(label => label).ToArray();
                    if (estimate == null && ranges.Length == 0) return null;
                    var libraryName = game.PluginId == Guid.Empty ? "Playnite" :
                        libraryNames.TryGetValue(game.PluginId, out var name) ? name : "Unavailable library";
                    var platforms = (game.PlatformIds ?? Enumerable.Empty<Guid>())
                        .Select(id => api.Database.Platforms?[id]?.Name).Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
                    return new LibraryRow(game, estimate, ranges, libraryName, platforms);
                }).Where(row => row != null).ToArray();
            RebuildChoices();
            Get<TextBlock>("SnapshotInfo").Text = snapshot?.ImportedAt != null
                ? $"Estimates imported {snapshot.ImportedAt.Value.ToLocalTime():g}. Duration tags are listed where available."
                : "Import a HowLongToBeat JSON export for exact estimates. Existing Playnite duration tags appear automatically.";
            ApplyFilters(false);
        }

        private void RebuildChoices()
        {
            readingChoices = true;
            try
            {
                SetChoices(library, "All libraries", Ordered(libraryRows.Select(row => row.Library)));
                SetChoices(platform, "All platforms", Ordered(libraryRows.SelectMany(row => row.Platforms)));
                SetChoices(year, "All years", libraryRows.Select(row => row.Year).Where(value => value != "")
                    .Distinct().OrderByDescending(value => value));
            }
            finally { readingChoices = false; }
        }

        private static IEnumerable<string> Ordered(IEnumerable<string> values) =>
            values.Distinct().OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase);

        private static void SetChoices(ComboBox control, string all, IEnumerable<string> values)
        {
            var selection = control.SelectedItem as string;
            control.ItemsSource = new[] { all }.Concat(values).ToArray();
            control.SelectedItem = selection;
            if (control.SelectedIndex < 0) control.SelectedIndex = 0;
        }

        private int Mode => Math.Max(0, mode.SelectedIndex);

        private void ApplyFilters(bool resetPage)
        {
            if (!open || readingChoices) return;
            var filter = query.Text.Trim();
            var candidates = libraryRows.Where(row =>
                (filter.Length == 0 || row.Name.IndexOf(filter, StringComparison.CurrentCultureIgnoreCase) >= 0) &&
                (library.SelectedIndex <= 0 || Equals(library.SelectedItem, row.Library)) &&
                (platform.SelectedIndex <= 0 || row.Platforms.Contains((string)platform.SelectedItem)) &&
                (year.SelectedIndex <= 0 || Equals(year.SelectedItem, row.Year)) &&
                (installed.IsChecked != true || row.Game.IsInstalled) &&
                (unplayed.IsChecked != true || (row.Game.PlayCount == 0 && row.Game.Playtime == 0 && !row.Game.LastActivity.HasValue)));
            var selectedMode = Mode;
            switch (sort.SelectedIndex)
            {
                case 1: candidates = candidates.OrderBy(row => row.Estimate(selectedMode) == 0)
                    .ThenBy(row => row.Estimate(selectedMode)).ThenBy(row => row.Name); break;
                case 2: candidates = candidates.OrderByDescending(row => row.Estimate(selectedMode)).ThenBy(row => row.Name); break;
                case 3: candidates = candidates.OrderByDescending(row => row.Game.Playtime).ThenBy(row => row.Name); break;
                default: candidates = candidates.OrderBy(row => row.Name).ThenBy(row => row.Game.Id); break;
            }
            matches = candidates.ToArray();
            if (resetPage) page = 0;
            RenderPage();
            RenderDistribution();
        }

        private void RenderPage()
        {
            var selected = (table.SelectedItem as LibraryRow)?.Game.Id;
            page = Math.Max(0, Math.Min(page, (matches.Length - 1) / PageSize));
            var offset = page * PageSize;
            var rows = matches.Skip(offset).Take(PageSize).ToArray();
            table.ItemsSource = rows;
            table.Visibility = rows.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            table.SelectedItem = rows.FirstOrDefault(row => row.Game.Id == selected) ?? rows.FirstOrDefault();
            var empty = Get<TextBlock>("EmptyResults");
            empty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            empty.Text = libraryRows.Length == 0 ? "There are no estimates or duration tags for visible games." :
                "No games match the current filters.";
            Get<Button>("PreviousEstimates").IsEnabled = offset > 0;
            Get<Button>("NextEstimates").IsEnabled = offset + PageSize < matches.Length;
            Get<TextBlock>("EstimateCount").Text = rows.Length == 0 ? "" :
                $"{offset + 1:N0}–{offset + rows.Length:N0} of {matches.Length:N0} games";
            RenderComparison();
        }

        private void PositionCharts(double width)
        {
            var wide = width >= 760;
            var duration = Get<HeaderedContentControl>("DurationPanel");
            Grid.SetRow(duration, wide ? 0 : 1);
            Grid.SetColumn(duration, wide ? 1 : 0);
            Get<ColumnDefinition>("EstimateChartColumn").Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
            duration.Margin = wide ? new Thickness(5, 0, 0, 6) : new Thickness(0);
        }

        private T Get<T>(string name) where T : class => (T)layout.FindName(name);

        private sealed class LibraryRow
        {
            private readonly EstimateRow data;

            public LibraryRow(Game game, EstimateRow data, string[] ranges, string library, string[] platforms)
            {
                Game = game;
                this.data = data;
                DurationTag = ranges.Length == 0 ? "—" : string.Join(", ", ranges);
                Library = library;
                Platforms = platforms;
            }

            public Game Game { get; }
            public string Name => Game.Name;
            public string Played => JournalUi.Duration(Game.Playtime);
            public string Main => Formatted(0);
            public string MainExtra => Formatted(1);
            public string Completionist => Formatted(2);
            public string Solo => Formatted(3);
            public string CoOp => Formatted(4);
            public string Versus => Formatted(5);
            public string DurationTag { get; }
            public string Library { get; }
            public string[] Platforms { get; }
            public string Year => Game.ReleaseDate?.Year.ToString() ?? "";

            public long Estimate(int mode) => data?.Seconds(mode) ?? 0;
            private string Formatted(int mode) => Estimate(mode) > 0 ? JournalUi.Duration((ulong)Estimate(mode)) : "—";
        }
    }
}
