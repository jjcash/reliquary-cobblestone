using Playnite.SDK;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class PdfReader
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly double[] ZoomFactors = { 0, 0.5, 1, 1.5, 2, 3 };
        private readonly Window window;
        private readonly Grid layout;
        private readonly Image image;
        private readonly ScrollViewer viewport;
        private readonly TextBox pageBox;
        private readonly ComboBox zoom;
        private readonly TextBlock pageStatus;
        private readonly TextBlock readerStatus;
        private readonly TextBox note;
        private readonly ListBox bookmarks;
        private readonly string path;
        private readonly Func<string> dataPath;
        private readonly Guid gameId;
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly DispatcherTimer saveTimer;
        private PdfManual manual;
        private PdfManualPage rendered;
        private PdfReadingStore store;
        private PdfReadingState state = new PdfReadingState();
        private int page = 1;
        private bool dirty;
        private bool changingNote;
        private bool rendering;
        private bool closed;

        public PdfReader(IPlayniteAPI api, Window owner, Guid gameId, Func<string> dataPath, string title, string path, Action openOriginal)
        {
            this.gameId = gameId;
            this.dataPath = dataPath;
            this.path = path;
            window = JournalUi.Window(api, "PDF manual", owner, 1000, 740);
            window.MinWidth = 540;
            window.MinHeight = 365;
            window.ResizeMode = ResizeMode.CanResize;
            layout = JournalUi.LoadLayout("PdfReader");
            window.Content = layout;
            Get<TextBlock>("ManualTitle").Text = title;
            image = Get<Image>("ManualPage");
            viewport = Get<ScrollViewer>("ManualViewport");
            pageBox = Get<TextBox>("PageNumber");
            zoom = Get<ComboBox>("ManualZoom");
            pageStatus = Get<TextBlock>("PageStatus");
            readerStatus = Get<TextBlock>("ReaderStatus");
            note = Get<TextBox>("PageNote");
            bookmarks = Get<ListBox>("ManualBookmarks");
            zoom.ItemsSource = new[] { "Fit page", "50%", "100%", "150%", "200%", "300%" };
            zoom.SelectedIndex = 0;
            zoom.SelectionChanged += (_, __) => ApplyZoom();
            saveTimer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(650) };
            saveTimer.Tick += (_, __) => SaveReading();

            Get<Button>("OpenOriginal").Click += (_, __) => openOriginal();
            Get<Button>("PreviousPage").Click += (_, __) => ShowPage(page - 1);
            Get<Button>("NextPage").Click += (_, __) => ShowPage(page + 1);
            Get<Button>("GoToPage").Click += (_, __) => GoToEnteredPage();
            pageBox.KeyDown += (_, args) =>
            {
                if (args.Key != Key.Enter) return;
                GoToEnteredPage();
                args.Handled = true;
            };
            window.PreviewKeyDown += (_, args) =>
            {
                if (manual == null || args.OriginalSource is TextBox || args.OriginalSource is ListBoxItem ||
                    args.KeyboardDevice.FocusedElement is ComboBox || (args.Key != Key.PageUp && args.Key != Key.PageDown)) return;
                ShowPage(page + (args.Key == Key.PageUp ? -1 : 1));
                args.Handled = true;
            };

            var annotations = Get<Border>("AnnotationPanel");
            Get<Button>("ToggleAnnotations").Click += (_, __) =>
                annotations.Visibility = annotations.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("AddBookmark").Click += (_, __) => AddBookmark();
            Get<Button>("OpenBookmark").Click += (_, __) => OpenBookmark();
            Get<Button>("RemoveBookmark").Click += (_, __) => RemoveBookmark();
            bookmarks.MouseDoubleClick += (_, __) => OpenBookmark();
            bookmarks.SelectionChanged += (_, __) => UpdateBookmarkButtons();
            note.TextChanged += (_, __) =>
            {
                if (changingNote || manual == null) return;
                if (string.IsNullOrWhiteSpace(note.Text)) state.Notes.Remove(page);
                else state.Notes[page] = note.Text;
                MarkDirty();
            };
            window.Loaded += async (_, __) => await Load();
            window.Closed += (_, __) =>
            {
                closed = true;
                lifetime.Cancel();
                SaveReading();
                if (!rendering) DisposeManual();
            };
        }

        public void Show() => window.ShowDialog();

        private T Get<T>(string name) where T : FrameworkElement => (T)layout.FindName(name);

        private async Task Load()
        {
            try
            {
                var opened = await Task.Run(() => PdfManual.Open(path, lifetime.Token));
                if (closed)
                {
                    opened.Dispose();
                    return;
                }
                manual = opened;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception error)
            {
                Logger.Error(error, "Could not open the PDF manual.");
                if (!closed) pageStatus.Text = "This PDF couldn’t be opened in Playnite. Try Open original.";
                return;
            }

            try
            {
                store = new PdfReadingStore(dataPath(), gameId, manual.Fingerprint);
                state = store.Read();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Logger.Error(error, "Could not load the saved PDF reading data.");
                store = null;
                readerStatus.Text = "Saved reading data is unavailable. Changes in this window are temporary.";
            }
            pageBox.IsEnabled = zoom.IsEnabled = Get<Button>("GoToPage").IsEnabled = Get<Button>("ToggleAnnotations").IsEnabled = true;
            Get<TextBlock>("PageCount").Text = $"of {manual.Pages:N0}";
            RefreshBookmarks();
            ShowPage(state.Page);
        }

        private void GoToEnteredPage()
        {
            if (manual == null) return;
            if (int.TryParse(pageBox.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var requested) &&
                requested >= 1 && requested <= manual.Pages)
                ShowPage(requested);
            else
            {
                pageBox.Text = page.ToString(CultureInfo.CurrentCulture);
                readerStatus.Text = $"Enter a page from 1 to {manual.Pages:N0}.";
            }
        }

        private void ShowPage(int requested)
        {
            if (manual == null || closed) return;
            var next = Math.Min(manual.Pages, Math.Max(1, requested));
            pageBox.Text = next.ToString(CultureInfo.CurrentCulture);
            if (next == page && (rendering || rendered != null)) return;
            page = next;
            Get<Button>("PreviousPage").IsEnabled = page > 1;
            Get<Button>("NextPage").IsEnabled = page < manual.Pages;
            Get<TextBlock>("NoteHeading").Text = $"Page {page} note";
            changingNote = true;
            note.Text = state.Notes.TryGetValue(page, out var saved) ? saved : "";
            changingNote = false;
            viewport.ScrollToHome();
            rendered = null;
            image.Source = null;
            pageStatus.Visibility = Visibility.Visible;
            pageStatus.Text = $"Loading page {page}…";
            if (!rendering) Render();
        }

        private async void Render()
        {
            rendering = true;
            try
            {
                int requested;
                do
                {
                    requested = page;
                    try
                    {
                        var result = await Task.Run(() => manual.Render(requested, lifetime.Token));
                        if (closed || requested != page) continue;
                        rendered = result;
                        image.Source = result.Image;
                        ApplyZoom();
                        pageStatus.Visibility = Visibility.Collapsed;
                        if (state.Page != requested)
                        {
                            state.Page = requested;
                            MarkDirty();
                        }
                    }
                    catch (OperationCanceledException) { return; }
                    catch (Exception error)
                    {
                        Logger.Error(error, "Could not render a PDF page.");
                        if (requested == page && !closed) pageStatus.Text = $"Page {page} couldn’t be displayed. Try Open original.";
                    }
                }
                while (!closed && requested != page);
            }
            finally
            {
                rendering = false;
                if (closed) DisposeManual();
            }
        }

        private void DisposeManual()
        {
            manual?.Dispose();
            manual = null;
        }

        private void ApplyZoom()
        {
            if (rendered == null) return;
            var scale = ZoomFactors[Math.Max(0, zoom.SelectedIndex)];
            viewport.HorizontalScrollBarVisibility = viewport.VerticalScrollBarVisibility = scale == 0
                ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            if (scale == 0)
            {
                image.ClearValue(FrameworkElement.WidthProperty);
                image.ClearValue(FrameworkElement.HeightProperty);
                viewport.ScrollToHome();
            }
            else
            {
                image.Width = rendered.Width * scale;
                image.Height = rendered.Height * scale;
            }
        }

        private void AddBookmark()
        {
            var field = Get<TextBox>("BookmarkName");
            var name = string.IsNullOrWhiteSpace(field.Text) ? "Bookmark" : field.Text.Trim();
            if (state.Bookmarks.Any(bookmark => bookmark != null && bookmark.Page == page && bookmark.Name == name)) return;
            var added = new PdfBookmark { Page = page, Name = name };
            state.Bookmarks.Add(added);
            field.Clear();
            RefreshBookmarks();
            bookmarks.SelectedItem = added;
            MarkDirty();
        }

        private void OpenBookmark()
        {
            if (bookmarks.SelectedItem is PdfBookmark selected) ShowPage(selected.Page);
        }

        private void RemoveBookmark()
        {
            if (!(bookmarks.SelectedItem is PdfBookmark selected)) return;
            state.Bookmarks.Remove(selected);
            RefreshBookmarks();
            MarkDirty();
        }

        private void RefreshBookmarks()
        {
            bookmarks.ItemsSource = state.Bookmarks.Where(bookmark => bookmark != null && bookmark.Page >= 1 && bookmark.Page <= manual.Pages)
                .OrderBy(bookmark => bookmark.Page).ThenBy(bookmark => bookmark.Name).ToList();
            UpdateBookmarkButtons();
        }

        private void UpdateBookmarkButtons() =>
            Get<Button>("OpenBookmark").IsEnabled = Get<Button>("RemoveBookmark").IsEnabled = bookmarks.SelectedItem != null;

        private void MarkDirty()
        {
            if (store == null) return;
            dirty = true;
            saveTimer.Stop();
            saveTimer.Start();
        }

        private void SaveReading()
        {
            saveTimer.Stop();
            if (!dirty || store == null) return;
            try
            {
                store.Write(state);
                dirty = false;
                readerStatus.Text = "";
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Logger.Error(error, "Could not save PDF reading data.");
                readerStatus.Text = "Playnite couldn’t save the reading position, bookmarks, or notes.";
            }
        }
    }
}
