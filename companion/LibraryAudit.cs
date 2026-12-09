using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal enum ReviewState { Unreviewed, Queued, Reviewed }
    [Flags]
    internal enum ManualAvailability { Missing = 0, Web = 1, Local = 2, Broken = 4 }

    internal sealed class LibraryAuditReview
    {
        private readonly Func<string> dataDirectory;
        private Dictionary<Guid, ReviewState> entries = new Dictionary<Guid, ReviewState>();
        private HashSet<Guid> manualExclusions = new HashSet<Guid>();
        private bool canWrite = true;

        public LibraryAuditReview(Func<string> dataDirectory)
        {
            this.dataDirectory = dataDirectory;
        }

        public bool Load()
        {
            var path = GetPath();
            if (!File.Exists(path))
            {
                entries = new Dictionary<Guid, ReviewState>();
                manualExclusions = new HashSet<Guid>();
                canWrite = true;
            }
            else if (Serialization.TryFromJsonFile<ReviewFile>(path, out var file) && file?.Version == 1 && file.Games != null)
            {
                entries = file.Games;
                manualExclusions = file.NoManualExpected ?? new HashSet<Guid>();
                canWrite = true;
            }
            else
            {
                canWrite = false;
            }

            return canWrite;
        }

        public ReviewState State(Guid id) => entries.TryGetValue(id, out var state) ? state : ReviewState.Unreviewed;
        public bool NoManualExpected(Guid id) => manualExclusions.Contains(id);

        public bool Set(Guid id, ReviewState status)
        {
            if (!canWrite) return false;
            if (State(id) == status) return true;
            var updated = new Dictionary<Guid, ReviewState>(entries);
            if (status == ReviewState.Unreviewed) updated.Remove(id);
            else updated[id] = status;

            Save(updated, manualExclusions);
            return true;
        }

        public bool SetNoManualExpected(Guid id, bool excluded)
        {
            if (!canWrite) return false;
            if (NoManualExpected(id) == excluded) return true;
            var updated = new HashSet<Guid>(manualExclusions);
            if (excluded) updated.Add(id);
            else updated.Remove(id);
            Save(entries, updated);
            return true;
        }

        private void Save(Dictionary<Guid, ReviewState> gameReviews, HashSet<Guid> excluded)
        {
            var path = GetPath();
            var temp = path + ".tmp";
            File.WriteAllText(temp, Serialization.ToJson(new ReviewFile { Games = gameReviews, NoManualExpected = excluded }, true));
            if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
            else File.Move(temp, path);
            entries = gameReviews;
            manualExclusions = excluded;
        }

        private string GetPath() => Path.Combine(dataDirectory(), "library-check.json");

        private sealed class ReviewFile
        {
            public int Version { get; set; } = 1;
            public Dictionary<Guid, ReviewState> Games { get; set; }
            public HashSet<Guid> NoManualExpected { get; set; }
        }
    }

    internal sealed class AuditGame
    {
        private readonly Uri[] manualAddresses;
        private static readonly Regex Markup = new Regex("<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex HiddenMarkup = new Regex(@"<(script|style)\b[^>]*>.*?</\1\s*>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);
        private static readonly Regex RichMedia = new Regex(@"<(img|video|iframe|audio)\b[^>]*\bsrc\s*=", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex Paragraph = new Regex(@"</?(p|div|li|h[1-6])\b[^>]*>|<br\b[^>]*>", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public Guid Id { get; }
        public string Name { get; }
        public string Library { get; }
        public AuditArtwork[] Assets { get; }
        public string Description { get; }
        public bool Installed { get; }
        public ulong? Size { get; }
        public string Drive { get; }
        public DateTime? Added { get; }
        public bool NoDescription { get; private set; }
        public string Issues { get; private set; }
        public ReviewState State { get; set; }
        public string ReviewLabel => State == ReviewState.Unreviewed ? "" : State.ToString();
        public string ReportedSize => Size.HasValue ? FormatSize(Size.Value) : "Unknown";
        public string DateAdded => Added?.ToString("g", CultureInfo.CurrentCulture) ?? "Unknown";
        public bool HasIssues => !string.IsNullOrEmpty(Issues);
        public ManualAvailability Manuals { get; private set; }
        public bool NoManualExpected { get; set; }
        public bool NeedsManual => !NoManualExpected && (Manuals & (ManualAvailability.Local | ManualAvailability.Web)) == 0;
        public bool HasImportIssues => HasIssues || NeedsManual;
        public string ImportIssues => NeedsManual
            ? (HasIssues ? Issues + ", " : "") + (Manuals == ManualAvailability.Broken ? "Broken manual" : "Manual")
            : HasIssues ? Issues : "—";
        public string ManualLabel
        {
            get
            {
                if (Manuals == ManualAvailability.Missing) return NoManualExpected ? "No manual expected" : "Missing manual";
                var local = (Manuals & ManualAvailability.Local) != 0 ? "Local manual available" : null;
                var web = (Manuals & ManualAvailability.Web) != 0 ? "Web link only" : null;
                var broken = (Manuals & ManualAvailability.Broken) != 0 ? "Broken file path" : null;
                return string.Join(" · ", new[] { local ?? web, broken }.Where(label => label != null));
            }
        }

        public AuditGame(IPlayniteAPI api, Game game, string library, ReviewState review)
        {
            Id = game.Id;
            Name = game.Name;
            Library = library;
            Assets = new[] { new AuditArtwork(api, game.CoverImage, "Cover"), new AuditArtwork(api, game.Icon, "Icon"),
                new AuditArtwork(api, game.BackgroundImage, "Background") };
            Description = game.Description ?? "";
            Installed = game.IsInstalled;
            Size = game.InstallSize;
            Drive = DriveLabel(game.InstallDirectory);
            Added = game.Added;
            State = review;
            manualAddresses = game.Links?.Where(ReferenceLink.IsManual).Select(link => new Uri(link.Url.Trim(), UriKind.Absolute)).ToArray();
        }

        public void Inspect()
        {
            foreach (var item in Assets) item.Inspect();
            NoDescription = string.IsNullOrWhiteSpace(PlainDescription()) && !RichMedia.IsMatch(Description);
            var missing = Assets.Where(item => item.Missing).Select(item => item.Name).ToList();
            if (NoDescription) missing.Add("Description");
            Issues = string.Join(", ", missing);
            if (manualAddresses == null) return;
            foreach (var address in manualAddresses)
                Manuals |= !address.IsFile ? ManualAvailability.Web :
                    File.Exists(address.LocalPath) ? ManualAvailability.Local : ManualAvailability.Broken;
        }

        public string PlainDescription() => PlainDescription(Description);

        public static string PlainDescription(string description)
        {
            if (string.IsNullOrWhiteSpace(description)) return "";
            var text = HiddenMarkup.Replace(description, "");
            text = Paragraph.Replace(text, Environment.NewLine);
            return WebUtility.HtmlDecode(Markup.Replace(text, "")).Replace('\u200b', ' ').Trim();
        }

        private static string DriveLabel(string path)
        {
            if (string.IsNullOrEmpty(path)) return "Unknown";
            if (path.StartsWith(@"\\", StringComparison.Ordinal)) return "Network";
            return path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/')
                ? char.ToUpperInvariant(path[0]) + ":" : "Unknown";
        }

        internal static string FormatSize(decimal bytes)
        {
            var value = bytes;
            var units = new[] { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }
            return value.ToString(unit == 0 ? "N0" : "0.##", CultureInfo.CurrentCulture) + " " + units[unit];
        }
    }

    internal sealed class AuditArtwork
    {
        private enum Availability { Unassigned, External, Invalid, Missing, Present }
        private readonly string path;
        private Availability state;
        public string Name { get; }
        public bool IsLocal => state == Availability.Present;
        public bool Missing => state == Availability.Unassigned || state == Availability.Invalid || state == Availability.Missing;
        public string Label
        {
            get
            {
                switch (state)
                {
                    case Availability.Unassigned: return "No " + Name.ToLowerInvariant() + " assigned.";
                    case Availability.External: return "External artwork reference.";
                    case Availability.Invalid: return "Invalid artwork path.";
                    case Availability.Missing: return "Artwork file missing.";
                    default: return "";
                }
            }
        }

        public AuditArtwork(IPlayniteAPI api, string value, string name)
        {
            Name = name;
            if (string.IsNullOrWhiteSpace(value)) return;
            try
            {
                var uri = Uri.TryCreate(value, UriKind.Absolute, out var absolute)
                    ? absolute : new Uri(api.Database.GetFullFilePath(value), UriKind.Absolute);
                state = uri.IsFile && !uri.IsUnc ? Availability.Present : Availability.External;
                if (state == Availability.Present) path = uri.LocalPath;
            }
            catch (Exception error) when (error is ArgumentException || error is FormatException || error is NotSupportedException)
            {
                state = Availability.Invalid;
            }
        }

        public void Inspect()
        {
            if (state == Availability.Present && !File.Exists(path)) state = Availability.Missing;
        }

        public ArtworkPreview Preview(IPlayniteAPI api, bool actualSize)
        {
            if (state != Availability.Present) return new ArtworkPreview { Error = Label };
            try
            {
                int width;
                int height;
                using (var file = File.OpenRead(path))
                {
                    var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
                    width = frame.PixelWidth;
                    height = frame.PixelHeight;
                }
                var image = LocalArtwork.Read(api, path, actualSize ? 0 : Math.Min(width, 1100));
                return new ArtworkPreview { Image = image, Width = width, Height = height,
                    Error = image == null ? "Artwork could not be decoded." : null };
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is FormatException || error is NotSupportedException ||
                                          error is ArgumentException || error is InvalidOperationException)
            {
                return new ArtworkPreview { Error = "Artwork could not be decoded." };
            }
        }
    }

    internal sealed class ArtworkPreview
    {
        public BitmapSource Image { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public string Error { get; set; }
    }
}
