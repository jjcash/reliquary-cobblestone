using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal enum ReferenceKind { None, ManualOrGuide, Personal }
    internal enum ReferenceLabel { Manual, Map, Controls, Other }

    internal static class ReferenceLink
    {
        internal const string PersonalPrefix = "Personal: ";
        internal const string FileFilter = "Manuals and reference files|*.pdf;*.txt;*.md;*.rtf;*.png;*.jpg;*.jpeg";
        private static readonly HashSet<string> DocumentExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { ".pdf", ".txt", ".md", ".rtf", ".png", ".jpg", ".jpeg" };
        private static readonly char[] InvalidPathCharacters = Path.GetInvalidPathChars();
        private static readonly Regex ReferenceName = new Regex(@"\b(?:manuals?|guides?|walk[ -]?throughs?|reference cards?|control(?:ler)? layouts?)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ManualPath = new Regex(@"(?:^|[/_.-])manuals?(?:$|[/_.-])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex ManualName = new Regex(@"\bmanuals?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static ReferenceKind Classify(Link link)
        {
            if (link == null || !TryAddress(link.Url, true, out var address)) return ReferenceKind.None;
            var name = link.Name ?? "";
            if (name.StartsWith(PersonalPrefix, StringComparison.Ordinal)) return ReferenceKind.Personal;
            if (SteamLinksConverter.IsSteamCommunityLink(link.Url)) return ReferenceKind.None;
            ReadTitle(link, out var label);
            return address.IsFile || label.HasValue || ReferenceName.IsMatch(name) || ManualPath.IsMatch(address.AbsolutePath)
                ? ReferenceKind.ManualOrGuide : ReferenceKind.None;
        }

        internal static string ReadTitle(Link link, out ReferenceLabel? label)
        {
            var title = link.Name ?? "";
            if (title.StartsWith(PersonalPrefix, StringComparison.Ordinal)) title = title.Substring(PersonalPrefix.Length);
            label = null;
            if (title.StartsWith("[", StringComparison.Ordinal))
            {
                var end = title.IndexOf("] ", StringComparison.Ordinal);
                var token = end > 1 ? title.Substring(1, end - 1) : "";
                if (Enum.TryParse<ReferenceLabel>(token, out var parsed) && Enum.IsDefined(typeof(ReferenceLabel), parsed) &&
                    parsed.ToString() == token)
                {
                    label = parsed;
                    return title.Substring(end + 2);
                }
            }
            return title;
        }

        internal static string SavedName(string title, ReferenceLabel label, bool personal) =>
            $"{(personal ? PersonalPrefix : "")}[{label}] {title}";

        internal static bool IsManual(Link link)
        {
            if (Classify(link) == ReferenceKind.None) return false;
            var title = ReadTitle(link, out var label);
            if (label.HasValue) return label == ReferenceLabel.Manual;
            TryAddress(link.Url, true, out var address);
            return ManualName.IsMatch(title) || ManualPath.IsMatch(address.AbsolutePath);
        }

        internal static bool IsImage(Uri address)
        {
            if (!address.IsFile) return false;
            var extension = Path.GetExtension(address.LocalPath).ToLowerInvariant();
            return extension == ".png" || extension == ".jpg" || extension == ".jpeg";
        }

        internal static bool SameLinks(IEnumerable<Link> before, IEnumerable<Link> after) =>
            (before ?? Enumerable.Empty<Link>()).SequenceEqual(after ?? Enumerable.Empty<Link>());

        internal static ReferenceLabel DefaultForDocument(Uri address)
        {
            var extension = Path.GetExtension(address.LocalPath);
            return extension.Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? ReferenceLabel.Manual : ReferenceLabel.Other;
        }

        internal static bool TryAddress(string text, bool allowFile, out Uri address)
        {
            if (!Uri.TryCreate(text?.Trim(), UriKind.Absolute, out address)) return false;
            if ((address.Scheme == Uri.UriSchemeHttps || address.Scheme == Uri.UriSchemeHttp) &&
                address.Host.Length > 0 && address.UserInfo.Length == 0) return true;
            if (!allowFile || !address.IsFile || address.IsUnc || !address.IsLoopback) return false;
            var path = address.LocalPath;
            return path.Length >= 3 && path[1] == ':' && path[2] == '\\' && path.IndexOf(':', 2) < 0 &&
                path.IndexOfAny(InvalidPathCharacters) < 0 && DocumentExtensions.Contains(Path.GetExtension(path));
        }

        internal static string ManualSearchAddress(string gameName) =>
            "https://duckduckgo.com/?q=" + Uri.EscapeDataString($"\"{gameName}\" game manual");

        internal static bool MatchesAddress(Link link, Uri address)
        {
            if (!TryAddress(link?.Url, true, out var existing)) return false;
            if (existing.IsFile && address.IsFile)
                return string.Equals(existing.LocalPath, address.LocalPath, StringComparison.OrdinalIgnoreCase);
            return string.Equals(existing.AbsoluteUri, address.AbsoluteUri, StringComparison.Ordinal);
        }
    }

    internal sealed class GameReferences : PluginUserControl
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly ReferenceLabel[] Labels = (ReferenceLabel[])Enum.GetValues(typeof(ReferenceLabel));
        private readonly IPlayniteAPI api;
        private readonly Func<string> dataPath;
        private readonly ReferenceFiles files;
        private readonly ItemsControl attached;
        private readonly ItemsControl personal;
        private readonly TextBlock status;
        private readonly bool manualsOnly;
        private volatile Game selectedGame;
        private bool copying;
        private int thumbnailRevision;

        public GameReferences(IPlayniteAPI api, Func<string> dataPath, bool manualsOnly = false)
        {
            this.api = api;
            this.dataPath = dataPath;
            files = new ReferenceFiles(dataPath);
            this.manualsOnly = manualsOnly;
            Visibility = Visibility.Collapsed;
            var layout = JournalUi.LoadLayout("GameReferences");
            Content = layout;
            attached = (ItemsControl)layout.FindName("AttachedReferences");
            personal = (ItemsControl)layout.FindName("PersonalReferences");
            status = (TextBlock)layout.FindName("ReferenceStatus");
            ((Button)layout.FindName("SearchManual")).Click += (_, __) =>
            {
                var game = CurrentGame();
                if (game != null) Open(ReferenceLink.ManualSearchAddress(game.Name));
            };
            var add = (Button)layout.FindName("AddReference");
            var attach = (Button)layout.FindName("AttachReference");
            add.Click += (_, __) => EditReference(null);
            attach.Click += (_, __) => ChooseReference();
            if (manualsOnly)
            {
                add.Content = "Add manual link";
                attach.Content = "Attach manual";
                ((TextBlock)layout.FindName("EmptyReferences")).Text = "This game has no manual attached.";
            }
            layout.AddHandler(Button.ClickEvent, new RoutedEventHandler(OpenOptions));
            Loaded += (_, __) =>
            {
                api.Database.Games.ItemUpdated += GameUpdated;
                Refresh();
            };
            Unloaded += (_, __) =>
            {
                api.Database.Games.ItemUpdated -= GameUpdated;
                thumbnailRevision++;
            };
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            selectedGame = newContext;
            status.Text = "";
            Refresh();
        }

        private Game CurrentGame() => selectedGame is Game game ? api.Database.Games[game.Id] : null;

        private void GameUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            var id = selectedGame?.Id;
            if (!id.HasValue || !args.UpdatedItems.Any(change => change.NewData?.Id == id &&
                !ReferenceLink.SameLinks(change.OldData?.Links, change.NewData.Links)) || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsLoaded && selectedGame?.Id == id) Refresh();
            }));
        }

        private void Refresh()
        {
            var game = CurrentGame();
            Visibility = game == null ? Visibility.Collapsed : Visibility.Visible;
            var links = game?.Links ?? Enumerable.Empty<Link>();
            var sections = (manualsOnly ? links.Where(ReferenceLink.IsManual) : links).ToLookup(ReferenceLink.Classify);
            var gameEntries = sections[ReferenceKind.ManualOrGuide].Select(link => new ReferenceEntry(link, game.Id, files, OpenEntry)).ToArray();
            var personalEntries = sections[ReferenceKind.Personal].Select(link => new ReferenceEntry(link, game.Id, files, OpenEntry)).ToArray();
            attached.ItemsSource = gameEntries;
            personal.ItemsSource = personalEntries;
            var revision = ++thumbnailRevision;
            if (IsLoaded) LoadThumbnails(gameEntries.Concat(personalEntries).Where(entry => ReferenceLink.IsImage(entry.Target)), revision);
        }

        private async void LoadThumbnails(IEnumerable<ReferenceEntry> images, int revision)
        {
            foreach (var entry in images)
            {
                var image = await Task.Run(() => LocalArtwork.Read(api, entry.Address, 96, fitLongestEdge: true));
                if (revision != thumbnailRevision) return;
                entry.Thumbnail = image;
            }
        }

        private void EditReference(Uri document, ReferenceEntry previous = null)
        {
            var game = CurrentGame();
            if (game == null || (previous != null && previous.GameId != game.Id)) return;
            var window = JournalUi.Window(api, previous != null ? "Repair file path" : document == null ? "Add personal link" : "Attach reference",
                Window.GetWindow(this), 520, document == null ? 345 : 413);
            var layout = JournalUi.LoadLayout("ReferenceEditor");
            var name = (TextBox)layout.FindName("ReferenceName");
            var addressBox = (TextBox)layout.FindName("ReferenceAddress");
            var feedback = (TextBlock)layout.FindName("EditorFeedback");
            var label = (ComboBox)layout.FindName("ReferenceLabel");
            var copy = (RadioButton)layout.FindName("CopyReference");
            var save = (Button)layout.FindName("SaveReference");
            label.ItemsSource = Labels;
            label.SelectedItem = previous?.Category ?? (manualsOnly || (previous != null && ReferenceLink.IsManual(previous.Link))
                ? ReferenceLabel.Manual : document == null ? ReferenceLabel.Other : ReferenceLink.DefaultForDocument(document));
            if (document != null)
            {
                name.Text = previous?.Label ?? Path.GetFileNameWithoutExtension(document.LocalPath);
                ((Label)layout.FindName("AddressLabel")).Content = "_File";
                addressBox.Text = document.LocalPath;
                addressBox.IsReadOnly = true;
                AutomationProperties.SetName(addressBox, "Reference file path");
                ((StackPanel)layout.FindName("StorageOptions")).Visibility = Visibility.Visible;
                save.Content = previous == null ? "Attach" : "Repair";
            }
            ((TextBlock)layout.FindName("ReferenceGameTitle")).Text = game.Name;
            save.Click += async (_, __) =>
            {
                var address = document;
                if (string.IsNullOrWhiteSpace(name.Text)) feedback.Text = "Enter a name for this reference.";
                else if (address == null && !ReferenceLink.TryAddress(addressBox.Text, false, out address)) feedback.Text = "Enter a full HTTP or HTTPS address.";
                else
                {
                    var title = name.Text.Trim();
                    var category = label.SelectedItem is ReferenceLabel selectedLabel ? selectedLabel : ReferenceLabel.Other;
                    var savedName = ReferenceLink.SavedName(title, category, previous?.IsPersonal ?? true);
                    var shouldCopy = document != null && copy.IsChecked == true;
                    string error;
                    if (shouldCopy)
                    {
                        feedback.Text = "Copying reference…";
                        save.IsEnabled = false;
                        error = await CopyAndSave(game.Id, previous?.Link, savedName, address, () => window.IsVisible);
                        if (!window.IsVisible) return;
                        save.IsEnabled = true;
                    }
                    else error = SaveReference(game.Id, previous?.Link, savedName, address);

                    feedback.Text = error;
                    if (error.Length == 0)
                    {
                        SetStatus(game.Id, previous != null ? "Reference path repaired." : shouldCopy ? "Reference copied to the Companion." : "Reference added.");
                        window.DialogResult = true;
                    }
                }
            };
            window.Content = layout;
            window.Loaded += (_, __) => name.Focus();
            window.ShowDialog();
        }

        private void ChooseReference(ReferenceEntry previous = null)
        {
            var game = CurrentGame();
            if (game == null) return;
            var file = api.Dialogs.SelectFile(ReferenceLink.FileFilter);
            if (string.IsNullOrWhiteSpace(file)) return;
            if (!ReferenceLink.TryAddress(file, true, out var address) || !address.IsFile || !File.Exists(address.LocalPath))
            {
                SetStatus(game.Id, "Choose an existing local manual or reference file.");
                return;
            }
            if (selectedGame?.Id == game.Id) EditReference(address, previous);
        }

        private void OpenOptions(object sender, RoutedEventArgs args)
        {
            if (!(args.OriginalSource is Button button) || button.Name != "ReferenceOptions" ||
                !(button.DataContext is ReferenceEntry entry)) return;
            var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
            menu.SetResourceReference(StyleProperty, "ReliquaryLaunchMenu");
            if (entry.IsDocument && !File.Exists(entry.Target.LocalPath))
            {
                var repair = new MenuItem { Header = "Repair file path" };
                repair.Click += (_, __) => ChooseReference(entry);
                menu.Items.Add(repair);
            }
            else if (entry.IsDocument && !entry.IsManaged)
            {
                var copy = new MenuItem { Header = "Copy into Companion", IsEnabled = !copying };
                copy.Click += async (_, __) =>
                {
                    SetStatus(entry.GameId, "Copying reference…");
                    var error = await CopyAndSave(entry.GameId, entry.Link, entry.Link.Name, entry.Target, () => true);
                    SetStatus(entry.GameId, error.Length == 0 ? "Reference copied to the Companion." : error);
                };
                menu.Items.Add(copy);
            }
            var labels = new MenuItem { Header = "Set label" };
            foreach (var label in Labels)
            {
                var option = new MenuItem { Header = label.ToString(), IsCheckable = true, IsChecked = entry.Category == label };
                option.Click += (_, __) =>
                {
                    var name = ReferenceLink.SavedName(entry.Label, label, entry.IsPersonal);
                    var error = SaveReference(entry.GameId, entry.Link, name, entry.Target);
                    SetStatus(entry.GameId, error.Length == 0 ? "Reference label updated." : error);
                };
                labels.Items.Add(option);
            }
            menu.Items.Add(labels);
            button.ContextMenu = menu;
            menu.IsOpen = true;
        }

        private void OpenEntry(ReferenceEntry entry)
        {
            if (ReferenceLink.IsImage(entry.Target) && File.Exists(entry.Target.LocalPath))
                ReferenceImageViewer.Show(api, Window.GetWindow(this), entry.Label, entry.Address, () => Open(entry.Address));
            else if (entry.IsDocument && Path.GetExtension(entry.Target.LocalPath).Equals(".pdf", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(entry.Target.LocalPath))
                new PdfReader(api, Window.GetWindow(this), entry.GameId, dataPath, entry.Label, entry.Target.LocalPath, () => Open(entry.Address)).Show();
            else Open(entry.Address);
        }

        private async Task<string> CopyAndSave(Guid id, Link previous, string name, Uri source, Func<bool> shouldSave)
        {
            if (copying) return "Wait for the current reference copy to finish.";
            var conflict = CheckReference(id, previous, source, out _, out _, out _);
            if (conflict.Length != 0) return conflict;
            copying = true;
            try
            {
                var copy = await files.Copy(id, source);
                var error = shouldSave() ? SaveReference(id, previous, name, copy) : "Copy canceled.";
                if (error.Length != 0 && api.Database.Games[id]?.Links?.Any(link => ReferenceLink.MatchesAddress(link, copy)) != true)
                    files.Discard(id, copy);
                return error;
            }
            catch (IOException error)
            {
                Logger.Error(error, "Could not copy a reference into the Companion data folder.");
                return "Couldn’t copy the file. Check that the original is available and try again.";
            }
            catch (UnauthorizedAccessException error)
            {
                Logger.Error(error, "Could not access the reference file or Companion data folder.");
                return "Couldn’t copy the file. Check access to the original and the Companion’s data folder.";
            }
            finally { copying = false; }
        }

        private string CheckReference(Guid id, Link previous, Uri address, out Game game, out List<Link> links, out int index)
        {
            game = api.Database.Games[id];
            links = null;
            index = -1;
            if (game == null) return "This game is no longer in the library.";
            links = (game.Links ?? Enumerable.Empty<Link>()).ToList();
            if (previous != null) index = links.FindIndex(previous.Equals);
            if (previous != null && index < 0) return "This reference changed. Reopen its options and try again.";
            if (!ReferenceLink.MatchesAddress(previous, address) && links.Any(link => ReferenceLink.MatchesAddress(link, address)))
                return "This address is already attached to the game.";
            return "";
        }

        private string SaveReference(Guid id, Link previous, string name, Uri address)
        {
            var error = CheckReference(id, previous, address, out var game, out var links, out var index);
            if (error.Length != 0) return error;
            var updated = new Link(name, ReferenceLink.MatchesAddress(previous, address) ? previous.Url : address.AbsoluteUri);
            if (index < 0) links.Add(updated);
            else links[index] = updated;
            try
            {
                var edited = game.GetCopy();
                edited.Links = new ObservableCollection<Link>(links);
                api.Database.Games.Update(edited);
            }
            catch (Exception failure)
            {
                Logger.Error(failure, "Could not update a game's reference.");
                return "Playnite couldn’t save this reference.";
            }
            if (selectedGame?.Id == id) Refresh();
            return "";
        }

        private void SetStatus(Guid gameId, string message)
        {
            if (selectedGame?.Id == gameId) status.Text = message;
        }

        private void Open(string text)
        {
            status.Text = "";
            if (!ReferenceLink.TryAddress(text, true, out var address)) return;
            if (address.IsFile && !File.Exists(address.LocalPath))
            {
                status.Text = "This file couldn’t be found at its saved location.";
                return;
            }
            try
            {
                using (Process.Start(new ProcessStartInfo(address.IsFile ? address.LocalPath : address.AbsoluteUri) { UseShellExecute = true })) { }
            }
            catch (Win32Exception)
            {
                status.Text = "Windows couldn’t open this reference.";
            }
        }

        private sealed class ReferenceEntry : ObservableObject
        {
            private BitmapSource thumbnail;
            public BitmapSource Thumbnail
            {
                get => thumbnail;
                set => SetValue(ref thumbnail, value);
            }
            public string Label { get; }
            public string Address => Link.Url;
            public Guid GameId { get; }
            public Link Link { get; }
            public Uri Target { get; }
            public bool IsDocument => Target.IsFile;
            public bool IsManaged { get; }
            public bool IsMissingFile { get; }
            public bool IsPersonal => (Link.Name ?? "").StartsWith(ReferenceLink.PersonalPrefix, StringComparison.Ordinal);
            public ReferenceLabel? Category { get; }
            public string Description { get; }
            public ICommand OpenCommand { get; }

            public ReferenceEntry(Link link, Guid gameId, ReferenceFiles files, Action<ReferenceEntry> open)
            {
                Link = link.GetCopy();
                GameId = gameId;
                ReferenceLink.TryAddress(Address, true, out var address);
                Target = address;
                IsManaged = files.Contains(gameId, address);
                IsMissingFile = IsDocument && !File.Exists(address.LocalPath);
                var label = ReferenceLink.ReadTitle(link, out var category);
                Label = string.IsNullOrWhiteSpace(label) ? (IsDocument ? Path.GetFileName(address.LocalPath) : address.Host) : label;
                Category = category;
                var location = IsMissingFile ? "Missing file" : IsManaged ? "Saved in Companion" : IsDocument ? "Linked file" : null;
                Description = string.Join(" · ", new[] { Category?.ToString(), location }
                    .Where(value => value != null));
                OpenCommand = new RelayCommand(() => open(this));
            }
        }
    }
}
