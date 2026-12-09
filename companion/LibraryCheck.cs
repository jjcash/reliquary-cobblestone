using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed partial class LibraryCheck : UserControl, IDisposable
    {
        private enum View { Missing, Queue, Reviewed, All, Added, Storage, LastImport, Manuals }
        private const int ManualAsset = 4;
        private const int ManualIssue = 5;
        private const int AnyImportIssue = 6;
        private static readonly string[] AssetNames = { "Cover", "Icon", "Background", "Description" };
        private readonly IPlayniteAPI api;
        private readonly Action<Game> reveal;
        private readonly LibraryAuditReview reviews;
        private readonly LibraryImport imports;
        private readonly Action<string> copyArtworkPrompt;
        private readonly Func<IDataObject> readClipboard;
        private readonly Grid layout;
        private readonly ListView list;
        private readonly ComboBox view;
        private readonly ComboBox library;
        private readonly TextBox search;
        private readonly ComboBox asset;
        private readonly ComboBox size;
        private readonly TextBlock status;
        private readonly Button refresh;
        private readonly Grid previewHost;
        private readonly Button[] issueButtons = new Button[7];
        private readonly DispatcherTimer rescan;
        private AuditGame[] results = Array.Empty<AuditGame>();
        private CancellationTokenSource scan;
        private int issue;
        private int previewRevision;
        private bool open;
        private bool updating;

        public LibraryCheck(IPlayniteAPI api, Action<Game> reveal, Func<string> dataDirectory, LibraryImport imports,
            LibraryMedia media = null, Action<string> copyArtworkPrompt = null, Func<IDataObject> readClipboard = null)
        {
            this.api = api;
            this.reveal = reveal;
            this.imports = imports;
            this.copyArtworkPrompt = copyArtworkPrompt ?? (text => Clipboard.SetText(text, TextDataFormat.UnicodeText));
            this.readClipboard = readClipboard ?? (() => Clipboard.GetDataObject());
            reviews = new LibraryAuditReview(dataDirectory);
            layout = JournalUi.LoadLayout("LibraryCheck");
            Content = layout;
            list = Get<ListView>("GameList");
            view = Get<ComboBox>("ViewMode");
            library = Get<ComboBox>("LibraryFilter");
            search = Get<TextBox>("SearchGames");
            asset = Get<ComboBox>("AssetType");
            size = Get<ComboBox>("PreviewMode");
            status = Get<TextBlock>("ScanStatus");
            refresh = Get<Button>("RefreshScan");
            previewHost = Get<Grid>("PreviewHost");
            previewHost.Children.Clear();
            view.ItemsSource = new[] { "Needs review", "Review queue", "Reviewed", "All games", "Recently added", "Storage", "Last import", "Manuals" };
            view.SelectedIndex = (int)View.Missing;
            library.ItemsSource = new[] { "All libraries" };
            library.SelectedIndex = 0;
            asset.ItemsSource = AssetNames;
            asset.SelectedIndex = 0;
            size.ItemsSource = new[] { "Fit", "Actual size (1:1)", "List icon (48 px)", "Grid cover (160 × 240)", "Header (480 × 160)" };
            size.SelectedIndex = 0;
            var checks = Get<WrapPanel>("IssueButtons");
            for (var index = 0; index < issueButtons.Length; index++)
            {
                var choice = index;
                var button = new Button { Style = (Style)layout.FindResource("CheckButton") };
                issueButtons[index] = button;
                checks.Children.Add(button);
                button.Click += (_, __) =>
                {
                    issue = choice == issue ? 0 : choice;
                    ApplyFilters();
                    if (issue == AnyImportIssue) { ChoosePreviewAsset(); UpdatePreview(); }
                    else if (issue > 0) asset.SelectedIndex = issue - 1;
                };
            }
            SetCounts(Array.Empty<AuditGame>());
            ConnectMediaTools(media ?? new LibraryMedia(api, dataDirectory));
            ConnectManualTools(dataDirectory);
            ConnectStorageTools();
            view.SelectionChanged += (_, __) =>
            {
                if (view.SelectedIndex >= (int)View.Added || issue >= ManualIssue) issue = 0;
                var priorAsset = asset.SelectedIndex;
                updating = true;
                try
                {
                    asset.ItemsSource = IsLastImport ? AssetNames.Concat(new[] { "Manual" }).ToArray() : AssetNames;
                    asset.SelectedIndex = priorAsset >= 0 && priorAsset < asset.Items.Count ? priorAsset : 0;
                }
                finally { updating = false; }
                UpdateViewControls();
                ApplyFilters();
            };
            library.SelectionChanged += (_, __) => ApplyFilters();
            search.TextChanged += (_, __) => ApplyFilters();
            list.SelectionChanged += (_, __) =>
            {
                if (!updating)
                {
                    Get<CheckBox>("TagGame").IsChecked = false;
                    ChoosePreviewAsset();
                    UpdatePreview();
                }
            };
            asset.SelectionChanged += (_, __) => { if (!updating) UpdatePreview(); };
            size.SelectionChanged += (_, __) => UpdatePreview();

            refresh.Click += (_, __) => StartScan();
            Get<Button>("PreviousImportGame").Click += (_, __) => MoveImportSelection(-1);
            Get<Button>("NextImportGame").Click += (_, __) => MoveImportSelection(1);
            Get<Button>("EditGame").Click += (_, __) => EditSelected();
            Get<Button>("OpenGame").Click += (_, __) => OpenSelected();
            Get<Button>("QueueGame").Click += (_, __) => SetReviewed(Selected?.State == ReviewState.Queued ?
                ReviewState.Unreviewed : ReviewState.Queued, false);
            Get<Button>("ReviewGame").Click += (_, __) => SetReviewed(Selected?.State == ReviewState.Reviewed ?
                ReviewState.Unreviewed : ReviewState.Reviewed, Get<CheckBox>("TagGame").IsChecked == true);

            SizeChanged += (_, args) => LayoutWidth(args.NewSize.Width);
            Unloaded += (_, __) => Close();
            Get<Border>("ListPanel").SizeChanged += (_, args) => SizeColumns(args.NewSize.Width);
            rescan = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(430) };
            rescan.Tick += (_, __) => { rescan.Stop(); if (open) StartScan(); };
            api.Database.Games.ItemCollectionChanged += CollectionChanged;
            api.Database.Games.ItemUpdated += GamesUpdated;
        }

        private AuditGame Selected => list.SelectedItem as AuditGame;

        public void Open()
        {
            open = true;
            ShowPreviewHint("Checking the library…");
            try
            {
                if (!reviews.Load()) status.Text = "Saved review data could not be read.";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not read Library Check reviews.");
            }
            StartScan();
        }

        public void Close()
        {
            open = false;
            storageRevision++;
            SetManualFeedback("");
            ClearMediaTools();
            manualReferences.GameContext = null;
            rescan.Stop();
            scan?.Cancel();
            previewRevision++;
            ShowPreview(null);
            Get<Image>("AssetImage").Source = null;
            Get<TextBlock>("AssetSummary").Text = "";
        }

        public void Dispose()
        {
            Close();
            api.Database.Games.ItemCollectionChanged -= CollectionChanged;
            api.Database.Games.ItemUpdated -= GamesUpdated;
        }

        private void CollectionChanged(object sender, ItemCollectionChangedEventArgs<Game> args) => ScheduleScan();

        public void ImportCompleted() => ScheduleScan();

        private void GamesUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            if (args.UpdatedItems.Any(entry =>
            {
                var a = entry.OldData;
                var b = entry.NewData;
                return a == null || b == null || a.Name != b.Name || a.Hidden != b.Hidden || a.CoverImage != b.CoverImage ||
                    a.Icon != b.Icon || a.BackgroundImage != b.BackgroundImage || a.Description != b.Description ||
                    a.PluginId != b.PluginId || a.Added != b.Added || a.IsInstalled != b.IsInstalled ||
                    a.InstallDirectory != b.InstallDirectory || a.InstallSize != b.InstallSize ||
                    !ReferenceLink.SameLinks(a.Links, b.Links);
            }))
            {
                ScheduleScan();
                ScheduleStorageActionUpdate();
            }
            else if (args.UpdatedItems.Any(entry => entry.OldData.IsRunning != entry.NewData.IsRunning ||
                entry.OldData.IsLaunching != entry.NewData.IsLaunching || entry.OldData.IsInstalling != entry.NewData.IsInstalling ||
                entry.OldData.IsUninstalling != entry.NewData.IsUninstalling)) ScheduleStorageActionUpdate();
        }

        private void ScheduleScan()
        {
            if (!Dispatcher.HasShutdownStarted)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!open) return;
                    rescan.Stop();
                    rescan.Start();
                }));
            }
        }

        private async void StartScan()
        {
            scan?.Cancel();
            var request = new CancellationTokenSource();
            scan = request;
            refresh.IsEnabled = false;
            status.Text = "Checking the library…";
            if (IsStorage) RefreshStorageDrives();
            try
            {
                var names = api.Addons?.Plugins?.OfType<LibraryPlugin>().GroupBy(plugin => plugin.Id)
                    .ToDictionary(group => group.Key, group => group.First().Name) ?? new Dictionary<Guid, string>();
                var snapshot = api.Database.Games.Where(game => !game.Hidden)
                    .Select(game => new AuditGame(api, game, game.PluginId == Guid.Empty ? "Playnite" :
                        names.TryGetValue(game.PluginId, out var name) ? name : "Unavailable library", reviews.State(game.Id))).ToArray();
                await Task.Run(() =>
                {
                    foreach (var game in snapshot)
                    {
                        request.Token.ThrowIfCancellationRequested();
                        game.Inspect();
                    }
                }, request.Token);

                if (!open || request.IsCancellationRequested || request != scan) return;
                results = snapshot;
                foreach (var game in results)
                {
                    game.State = reviews.State(game.Id);
                    game.NoManualExpected = reviews.NoManualExpected(game.Id);
                }
                var remembered = library.SelectedIndex > 0 ? library.SelectedItem as string : null;
                updating = true;
                library.ItemsSource = new[] { "All libraries" }.Concat(results.Select(game => game.Library).Distinct().OrderBy(name => name)).ToList();
                library.SelectedItem = remembered;
                if (library.SelectedIndex == -1) library.SelectedIndex = 0;
                updating = false;
                if (IsStorage) UpdateDriveChoices();
                ApplyFilters();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                LogManager.GetLogger().Error(error, "Library Check could not scan the library.");
                if (request == scan) status.Text = "Library Check couldn’t finish scanning. Try Refresh.";
            }
            finally
            {
                if (request == scan)
                {
                    scan = null;
                    refresh.IsEnabled = true;
                }
                request.Dispose();
            }
        }

        private void ApplyFilters(int fallbackIndex = 0)
        {
            if (updating) return;
            var current = (View)Math.Max(0, view.SelectedIndex);
            var term = search.Text.Trim();
            var selectedLibrary = library.SelectedIndex > 0 ? library.SelectedItem as string : null;
            var batch = current == View.LastImport ? imports.Last : null;
            var importedIds = current == View.LastImport ? new HashSet<Guid>(batch?.Games ?? Array.Empty<Guid>()) : null;
            var matching = results.Where(game => (selectedLibrary == null || game.Library == selectedLibrary) &&
                (term.Length == 0 || (game.Name ?? "").IndexOf(term, StringComparison.CurrentCultureIgnoreCase) >= 0))
                .Where(game => importedIds == null || importedIds.Contains(game.Id))
                .Where(game => MatchesView(game, current)).ToArray();
            var shown = current == View.Manuals ? matching.Where(MatchesManualFilter) :
                current == View.Storage ? FilterStorage(matching) : matching.Where(IsSelectedIssue);
            switch (current)
            {
                case View.Storage: shown = shown.OrderByDescending(game => game.Size).ThenBy(game => game.Name); break;
                case View.Added:
                case View.LastImport: shown = shown.OrderByDescending(game => game.Added).ThenBy(game => game.Name); break;
                default: shown = shown.OrderBy(game => game.Name); break;
            }

            var gameId = Selected?.Id;
            var rows = shown.ToList();
            SetCounts(matching);
            Get<TextBlock>("ReviewSummaryText").Text = current == View.LastImport ?
                $"{matching.Count(game => game.HasImportIssues):N0} need attention · {matching.Count(game => game.State == ReviewState.Reviewed):N0} reviewed" :
                $"{results.Count(game => game.HasIssues && game.State != ReviewState.Reviewed):N0} need review  ·  " +
                $"{results.Count(game => game.State == ReviewState.Queued):N0} queued  ·  " +
                $"{results.Count(game => game.State == ReviewState.Reviewed):N0} reviewed";
            SetColumns(current);
            updating = true;
            list.ItemsSource = rows;
            list.SelectedItem = rows.FirstOrDefault(game => game.Id == gameId) ??
                (rows.Count > 0 ? rows[Math.Max(0, Math.Min(fallbackIndex, rows.Count - 1))] : null);
            updating = false;
            if (Selected?.Id != gameId)
            {
                if (fallbackIndex > 0 && list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
                Get<CheckBox>("TagGame").IsChecked = false;
                ChoosePreviewAsset();
            }
            UpdatePreview();
            Get<Border>("ImportBar").Visibility = current == View.LastImport ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("ImportWindow").Text = ImportCaption(batch);
            status.Text = current == View.LastImport ? $"{rows.Count:N0} shown · {batch?.Games.Length ?? 0:N0} in last import" :
                $"{rows.Count:N0} shown · {results.Length:N0} scanned";
            if (current == View.Storage) UpdateStorageSummary(rows);
        }

        private static string ImportCaption(ImportBatch batch)
        {
            if (batch == null) return "New games will appear here after a library update imports them.";
            var first = batch.FirstAddedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            var finished = batch.FinishedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            return first == finished ? $"Imported · {finished}" : $"Import window · {first} to {finished}";
        }

        private void MoveImportSelection(int offset)
        {
            var next = list.SelectedIndex + offset;
            if (view.SelectedIndex != (int)View.LastImport || next < 0 || next >= list.Items.Count) return;
            list.SelectedIndex = next;
            list.ScrollIntoView(list.SelectedItem);
        }

        private static bool MatchesView(AuditGame game, View view)
        {
            switch (view)
            {
                case View.Missing: return game.HasIssues && game.State != ReviewState.Reviewed;
                case View.Queue: return game.State == ReviewState.Queued;
                case View.Reviewed: return game.State == ReviewState.Reviewed;
                case View.Added: return game.Added.HasValue;
                case View.Storage: return game.Installed;
                default: return true;
            }
        }

        private bool IsSelectedIssue(AuditGame game) => MatchesIssue(game, issue);

        private static bool MatchesIssue(AuditGame game, int kind)
        {
            switch (kind)
            {
                case 0: return true;
                case 4: return game.NoDescription;
                case ManualIssue: return game.NeedsManual;
                case AnyImportIssue: return game.HasImportIssues;
                default: return game.Assets[kind - 1].Missing;
            }
        }

        private void SetCounts(AuditGame[] rows)
        {
            var labels = new[] { "All", "Missing cover", "Missing icon", "Missing background", "Missing description", "Manual needed", "Needs attention" };
            for (var index = 0; index < labels.Length; index++)
            {
                var kind = index;
                var visible = kind < ManualIssue || IsLastImport;
                issueButtons[index].Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
                if (!visible) continue;
                var count = rows.Count(game => MatchesIssue(game, kind));
                issueButtons[index].Content = $"{labels[kind]} · {count:N0}";
                issueButtons[index].SetResourceReference(Control.BackgroundProperty, index == issue ?
                    "ReliquarySelectionBrush" : "ReliquaryPlateBrush");
            }
        }

        private void ChoosePreviewAsset()
        {
            var selected = Selected;
            if (selected != null)
            {
                var missing = Array.FindIndex(selected.Assets, artwork => artwork.Missing);
                asset.SelectedIndex = issue > 0 && issue <= ManualIssue ? issue - 1 : missing >= 0 ? missing :
                    selected.NoDescription ? 3 : IsLastImport && selected.NeedsManual ? ManualAsset : asset.SelectedIndex;
            }
        }

        private void SetColumns(View current)
        {
            var metric = Get<GridViewColumn>("MetricColumn");
            var extra = Get<GridViewColumn>("ReviewColumn");
            var showsDate = current == View.Added;
            metric.Header = current == View.Manuals ? "Manual" : current == View.Storage ? "Reported size" : showsDate ? "Date added" : "Missing";
            metric.DisplayMemberBinding = new Binding(current == View.Storage ? nameof(AuditGame.ReportedSize)
                : current == View.Manuals ? nameof(AuditGame.ManualLabel) : showsDate ? nameof(AuditGame.DateAdded)
                : current == View.LastImport ? nameof(AuditGame.ImportIssues) : nameof(AuditGame.Issues));
            extra.Header = current == View.Storage ? "Drive" : "Review";
            extra.DisplayMemberBinding = new Binding(current == View.Storage ? nameof(AuditGame.Drive) : nameof(AuditGame.ReviewLabel));
            SizeColumns(Get<Border>("ListPanel").ActualWidth);
        }

        private async void UpdatePreview()
        {
            if (!open) return;
            var revision = ++previewRevision;
            var selected = Selected;
            var image = Get<Image>("AssetImage");
            var scroller = Get<ScrollViewer>("ImageScroll");
            var summary = Get<TextBlock>("AssetSummary");
            var plain = Get<TextBox>("DescriptionText");
            UpdateInspectorControls();
            Get<TextBlock>("SelectedName").Text = selected?.Name ?? (IsStorage ? "Storage inspector" : "Artwork inspector");
            var importDate = Get<TextBlock>("SelectedImportDate");
            importDate.Visibility = IsLastImport && selected != null ? Visibility.Visible : Visibility.Collapsed;
            importDate.Text = selected == null ? "" : $"Date added · {selected.DateAdded}" +
                (IsLastImport && selected.HasImportIssues ? $"   |   Missing: {selected.ImportIssues}" : "");
            Get<Button>("EditGame").IsEnabled = selected != null;
            Get<Button>("OpenGame").IsEnabled = selected != null;
            if (IsStorage)
            {
                ShowStorageInspector(selected, summary);
                return;
            }
            Get<Button>("CompareMetadata").IsEnabled = selected != null;
            Get<Button>("PreviousImportGame").IsEnabled = list.SelectedIndex > 0;
            Get<Button>("NextImportGame").IsEnabled = list.SelectedIndex >= 0 && list.SelectedIndex + 1 < list.Items.Count;
            var queue = Get<Button>("QueueGame");
            queue.IsEnabled = selected != null && selected.State != ReviewState.Reviewed;
            queue.Content = selected?.State == ReviewState.Queued ? "Remove from Queue" : "Queue Game";
            var review = Get<Button>("ReviewGame");
            review.IsEnabled = selected != null;
            review.Content = selected?.State == ReviewState.Reviewed ? "Reopen Review" : "Mark Reviewed";
            Get<CheckBox>("TagGame").IsEnabled = selected != null && selected.State != ReviewState.Reviewed;
            asset.IsEnabled = selected != null;
            if (ShowingManual)
            {
                ShowManualInspector(selected, summary);
                return;
            }
            var type = Math.Max(0, asset.SelectedIndex);
            UpdateMediaTools(selected, (LibraryField)type);
            size.IsEnabled = selected != null && type != 3 && pendingMedia == null;
            summary.Text = "";
            image.Source = null;
            if (selected == null)
            {
                ShowPreviewHint(IsLastImport ? "No games match these import filters." : "Select a game to inspect its artwork.");
                return;
            }

            if (pendingMedia != null)
            {
                if (pendingMedia.Image == null)
                {
                    ShowPreview(DescriptionDraft);
                    summary.Text = $"{pendingMedia.Source} · description preview";
                }
                else
                {
                    image.Source = pendingMedia.Image;
                    image.ClearValue(WidthProperty);
                    image.ClearValue(HeightProperty);
                    image.Stretch = Stretch.Uniform;
                    scroller.HorizontalScrollBarVisibility = scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    ShowPreview(scroller);
                    summary.Text = $"{pendingMedia.Source} · {pendingMedia.Image.PixelWidth:N0} × {pendingMedia.Image.PixelHeight:N0} px";
                }
                return;
            }
            if (type == 3)
            {
                var description = selected.PlainDescription();
                if (description.Length > 0)
                {
                    plain.Text = description;
                    ShowPreview(plain);
                }
                else
                {
                    ShowPreviewHint(selected.NoDescription ? "No description assigned." : "This description contains embedded media.");
                }
                return;
            }

            var mode = Math.Max(0, size.SelectedIndex);
            ShowPreviewHint("Loading artwork…");
            var preview = await Task.Run(() => selected.Assets[type].Preview(api, mode == 1));
            if (revision != previewRevision || !open) return;
            if (preview.Image == null)
            {
                ShowPreviewHint(preview.Error);
                return;
            }

            image.Source = preview.Image;
            summary.Text = $"{selected.Assets[type].Name} · {preview.Width:N0} × {preview.Height:N0} px";
            image.ClearValue(WidthProperty);
            image.ClearValue(HeightProperty);
            scroller.HorizontalScrollBarVisibility = scroller.VerticalScrollBarVisibility =
                mode == 0 ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            image.Stretch = mode < 2 ? Stretch.Uniform : Stretch.UniformToFill;
            ShowPreview(scroller);
            if (mode > 0)
            {
                var dpi = VisualTreeHelper.GetDpi(image);
                var widths = new[] { 0, preview.Width, 48, 160, 480 };
                var heights = new[] { 0, preview.Height, 48, 240, 160 };
                image.Width = widths[mode] / dpi.DpiScaleX;
                image.Height = heights[mode] / dpi.DpiScaleY;
            }
            scroller.ScrollToHome();
        }

        private void ShowPreview(FrameworkElement content)
        {
            var active = previewHost.Children.Count == 0 ? null : previewHost.Children[0];
            if (ReferenceEquals(active, content)) return;
            if (ReferenceEquals(active, Get<TextBox>("DescriptionText"))) ((TextBox)active).Clear();
            previewHost.Children.Clear();
            if (content != null) previewHost.Children.Add(content);
        }

        private void ShowPreviewHint(string message)
        {
            var hint = Get<TextBlock>("PreviewHint");
            hint.Text = message;
            ShowPreview(hint);
        }

        private void EditSelected()
        {
            if (Selected != null && api.MainView.OpenEditDialog(Selected.Id) == true) StartScan();
        }

        private void OpenSelected()
        {
            var selected = Selected;
            var game = selected == null ? null : api.Database.Games[selected.Id];
            if (game == null || game.Hidden) return;
            api.MainView.SwitchToLibraryView();
            api.MainView.ActiveDesktopView = DesktopView.Details;
            reveal(game);
        }

        private void SetReviewed(ReviewState state, bool addTag)
        {
            var selected = Selected;
            var target = selected == null ? null : api.Database.Games[selected.Id];
            if (target == null || target.Hidden) return;
            try
            {
                if (!reviews.Set(selected.Id, state))
                {
                    api.Dialogs.ShowErrorMessage("Library Check could not update the saved review file.");
                    return;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not save Library Check reviews.");
                api.Dialogs.ShowErrorMessage("Library Check couldn’t save your review.");
                return;
            }

            selected.State = state;
            if (state == ReviewState.Reviewed && addTag)
            {
                try
                {
                    var game = api.Database.Games[selected.Id];
                    if (game != null)
                    {
                        var tag = api.Database.Tags.FirstOrDefault(item => string.Equals(item.Name, "Reviewed", StringComparison.OrdinalIgnoreCase)) ??
                            api.Database.Tags.Add("Reviewed");
                        if (tag != null && game.TagIds?.Contains(tag.Id) != true)
                        {
                            var copy = game.GetCopy();
                            copy.TagIds = (game.TagIds ?? new List<Guid>()).Concat(new[] { tag.Id }).ToList();
                            api.Database.Games.Update(copy);
                        }
                    }
                }
                catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
                {
                    LogManager.GetLogger().Error(error, "Could not apply the Reviewed tag.");
                    api.Dialogs.ShowErrorMessage("The review was saved. Playnite couldn’t apply the Reviewed tag.");
                }
            }
            Get<CheckBox>("TagGame").IsChecked = false;
            ApplyFilters();
        }

        private void LayoutWidth(double width)
        {
            var narrow = width < 850;
            UpdateReviewSummaryVisibility(width);
            Get<ColumnDefinition>("RightColumn").Width = narrow ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
            Get<RowDefinition>("ListRow").Height = new GridLength(1, GridUnitType.Star);
            Get<RowDefinition>("InspectorRow").Height = narrow ? new GridLength(2, GridUnitType.Star) : new GridLength(0);
            var left = Get<Border>("ListPanel");
            var right = Get<Border>("InspectorPanel");
            Grid.SetColumn(right, narrow ? 0 : 1);
            Grid.SetRow(right, narrow ? 1 : 0);
            left.Margin = new Thickness(0, 0, narrow ? 0 : 6, narrow ? 5 : 0);
            right.Margin = new Thickness(narrow ? 0 : 6, narrow ? 5 : 0, 0, 0);
        }

        private void UpdateReviewSummaryVisibility(double width) =>
            Get<Border>("ReviewSummary").Visibility = width >= 900 && !IsStorage && view.SelectedIndex != (int)View.Manuals
                ? Visibility.Visible : Visibility.Collapsed;

        private void SizeColumns(double width)
        {
            var libraryWidth = Math.Min(190, Math.Max(114, width * .20));
            var metricWidth = IsLastImport ? Math.Min(310, Math.Max(150, width * .33)) : 150;
            Get<GridViewColumn>("MetricColumn").Width = metricWidth;
            Get<GridViewColumn>("LibraryColumn").Width = libraryWidth;
            Get<GridViewColumn>("GameColumn").Width = Math.Max(132, width - libraryWidth - metricWidth - 104);
        }

        private T Get<T>(string name) where T : class => (T)layout.FindName(name);
    }
}
