using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal enum LibraryField { Cover, Icon, Background, Description }

    internal sealed partial class LibraryMedia
    {
        public ArtworkUndo LatestEdit { get; set; }
        private const int MaxImageBytes = 32 * 1024 * 1024;
        private const long MaxImagePixels = 40_000_000;
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        private readonly IPlayniteAPI api;
        private readonly Func<string> dataDirectory;
        public MetadataSources Sources { get; }

        public LibraryMedia(IPlayniteAPI api, Func<string> dataDirectory)
        {
            this.api = api;
            this.dataDirectory = dataDirectory;
            Sources = new MetadataSources(api);
        }

        public MetadataPlugin[] MediaSources(LibraryField field) => Sources.For(MetadataFieldFor(field));

        public async Task<MediaDraft> Find(MetadataPlugin source, Game game, LibraryField field, CancellationToken token)
        {
            var response = await Sources.Read<object>(source, game, token, (provider, args) =>
            {
                if (provider.AvailableFields?.Contains(MetadataFieldFor(field)) != true) return null;
                switch (field)
                {
                    case LibraryField.Cover: return provider.GetCoverImage(args);
                    case LibraryField.Icon: return provider.GetIcon(args);
                    case LibraryField.Background: return provider.GetBackgroundImage(args);
                    default: return provider.GetDescription(args);
                }
            }).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (response is string html)
            {
                var text = AuditGame.PlainDescription(html);
                return text.Length == 0 ? null : new MediaDraft(source.Name, text);
            }
            if (!(response is MetadataFile file) || !file.HasImageData) return null;
            var image = await LoadImage(file, token).ConfigureAwait(false);
            return new MediaDraft(source.Name, image);
        }

        public static async Task<BitmapSource> LoadImage(MetadataFile file, CancellationToken token)
        {
            if (file.HasContent)
            {
                if (file.Content.Length > MaxImageBytes) throw new InvalidDataException("The artwork file is too large.");
                using (var stream = new MemoryStream(file.Content, false)) return Decode(stream);
            }
            if (!Uri.TryCreate(file.Path, UriKind.Absolute, out var uri))
                throw new InvalidDataException("The artwork source did not return a usable file path.");
            if (uri.IsFile)
            {
                using (var stream = File.OpenRead(uri.LocalPath))
                {
                    if (stream.Length > MaxImageBytes) throw new InvalidDataException("The artwork file is too large.");
                    return Decode(stream);
                }
            }
            if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The artwork source returned an unsupported link.");

            using (var deadline = CancellationTokenSource.CreateLinkedTokenSource(token))
            {
                deadline.CancelAfter(Http.Timeout);
                using (var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.Content.Headers.ContentLength > MaxImageBytes) throw new InvalidDataException("The artwork file is too large.");
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new MemoryStream())
                    {
                        var buffer = new byte[32 * 1024];
                        int count;
                        while ((count = await stream.ReadAsync(buffer, 0, buffer.Length, deadline.Token).ConfigureAwait(false)) > 0)
                        {
                            if (output.Length + count > MaxImageBytes) throw new InvalidDataException("The artwork file is too large.");
                            output.Write(buffer, 0, count);
                        }
                        output.Position = 0;
                        return Decode(output);
                    }
                }
            }
        }

        private static BitmapSource Decode(Stream stream)
        {
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.DelayCreation,
                BitmapCacheOption.OnDemand);
            var frame = decoder.Frames.OrderByDescending(item => (long)item.PixelWidth * item.PixelHeight).FirstOrDefault();
            return SnapshotImage(frame);
        }

        private static BitmapSource SnapshotImage(BitmapSource source)
        {
            if (source == null || (long)source.PixelWidth * source.PixelHeight > MaxImagePixels)
                throw new InvalidDataException("The artwork has unsupported dimensions.");
            var bitmap = new WriteableBitmap(source);
            bitmap.Freeze();
            return bitmap;
        }

        public static string Value(Game game, LibraryField field)
        {
            switch (field)
            {
                case LibraryField.Cover: return game.CoverImage;
                case LibraryField.Icon: return game.Icon;
                case LibraryField.Background: return game.BackgroundImage;
                default: return game.Description;
            }
        }

        public bool Apply(Guid id, LibraryField field, string expected, MediaDraft draft, string text)
        {
            var game = api.Database.Games[id];
            if (game == null || game.Hidden || !string.Equals(Value(game, field), expected, StringComparison.Ordinal)) return false;
            if (field == LibraryField.Description)
            {
                if (string.IsNullOrWhiteSpace(text)) return false;
                var copy = game.GetCopy();
                copy.Description = "<p>" + System.Net.WebUtility.HtmlEncode(text.Trim()).Replace("\r\n", "\n")
                    .Replace('\r', '\n').Replace("\n", "<br />") + "</p>";
                api.Database.Games.Update(copy);
                return true;
            }

            return SaveArtwork(id, field, expected, ".png", path => PostCardRenderer.Save(draft.Image, path)) != null;
        }

        public EditableArtwork ReadEditable(string value)
        {
            var path = LocalPath(value);
            if (path == null) throw new InvalidDataException("Only local artwork can be edited.");
            var bytes = ReadLocalBytes(path);
            var extension = Path.GetExtension(path);
            // Playnite may store extensionless paths. A PNG extension is safe for
            // the staged backup in that case because decoding uses the file header.
            if (extension.Length < 2 || extension.Length > 8 || !extension.Skip(1).All(char.IsLetterOrDigit))
                extension = ".png";
            using (var stream = new MemoryStream(bytes, false))
                return new EditableArtwork(Decode(stream), bytes, extension);
        }

        public ArtworkUndo ApplyEdit(Guid id, LibraryField field, string expected, MediaDraft draft)
        {
            if (!SameArtwork(id, field, expected)) return null;
            var original = draft.OriginalArtwork;
            var path = LocalPath(expected);
            if (path == null || !ReadLocalBytes(path).SequenceEqual(original.Bytes)) return null;
            var saved = SaveArtwork(id, field, expected, ".png", staging => PostCardRenderer.Save(draft.Image, staging));
            return saved == null ? null : new ArtworkUndo(id, field, expected, saved, original.Bytes, original.Extension);
        }

        public bool UndoEdit(ArtworkUndo undo)
        {
            if (!SameArtwork(undo.GameId, undo.Field, undo.Applied)) return false;
            var originalPath = LocalPath(undo.Previous);
            var reuseOriginal = false;
            try
            {
                reuseOriginal = originalPath != null && ReadLocalBytes(originalPath).SequenceEqual(undo.Bytes);
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                // Playnite can remove unused media. Restore from the original bytes.
            }
            if (reuseOriginal) return AssignArtwork(undo.GameId, undo.Field, undo.Applied, undo.Previous);
            return SaveArtwork(undo.GameId, undo.Field, undo.Applied, undo.Extension,
                path => File.WriteAllBytes(path, undo.Bytes)) != null;
        }

        public bool SameArtwork(Guid id, LibraryField field, string path)
        {
            var game = api.Database.Games[id];
            return game != null && !game.Hidden && string.Equals(Value(game, field), path, StringComparison.Ordinal);
        }

        private string LocalPath(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var uri = Uri.TryCreate(value, UriKind.Absolute, out var absolute)
                ? absolute : new Uri(api.Database.GetFullFilePath(value), UriKind.Absolute);
            return uri.IsFile && !uri.IsUnc ? uri.LocalPath : null;
        }

        private static byte[] ReadLocalBytes(string path)
        {
            using (var stream = File.OpenRead(path))
            {
                if (stream.Length > MaxImageBytes) throw new InvalidDataException("The artwork file is too large.");
                var buffer = new byte[(int)stream.Length];
                var offset = 0;
                while (offset < buffer.Length)
                {
                    var count = stream.Read(buffer, offset, buffer.Length - offset);
                    if (count == 0) throw new IOException("The artwork changed while it was being read.");
                    offset += count;
                }
                return buffer;
            }
        }

        private string SaveArtwork(Guid id, LibraryField field, string expected, string extension, Action<string> write)
        {
            var directory = dataDirectory();
            Directory.CreateDirectory(directory);
            var stage = Path.Combine(directory, "library-art-" + Guid.NewGuid().ToString("N") + extension);
            string added = null;
            try
            {
                write(stage);
                added = api.Database.AddFile(stage, id);
                if (string.IsNullOrEmpty(added)) throw new IOException("Playnite did not store the artwork.");
                if (!AssignArtwork(id, field, expected, added)) return null;
                var saved = added;
                added = null;
                return saved;
            }
            finally
            {
                if (added != null)
                {
                    var current = api.Database.Games[id];
                    if (current == null || Value(current, field) != added) api.Database.RemoveFile(added);
                }
                if (File.Exists(stage)) File.Delete(stage);
            }
        }

        private bool AssignArtwork(Guid id, LibraryField field, string expected, string target)
        {
            var game = api.Database.Games[id];
            if (game == null || game.Hidden || !string.Equals(Value(game, field), expected, StringComparison.Ordinal)) return false;
            var copy = game.GetCopy();
            switch (field)
            {
                case LibraryField.Cover: copy.CoverImage = target; break;
                case LibraryField.Icon: copy.Icon = target; break;
                case LibraryField.Background: copy.BackgroundImage = target; break;
            }
            api.Database.Games.Update(copy);
            return true;
        }

        private static MetadataField MetadataFieldFor(LibraryField field)
        {
            switch (field)
            {
                case LibraryField.Cover: return MetadataField.CoverImage;
                case LibraryField.Icon: return MetadataField.Icon;
                case LibraryField.Background: return MetadataField.BackgroundImage;
                default: return MetadataField.Description;
            }
        }
    }

    internal sealed class MetadataSources
    {
        private readonly IPlayniteAPI api;
        private readonly SemaphoreSlim requests = new SemaphoreSlim(1);

        public MetadataSources(IPlayniteAPI api) { this.api = api; }

        public MetadataPlugin[] For(params MetadataField[] fields) => (api.Addons?.Plugins?.OfType<MetadataPlugin>() ??
            Enumerable.Empty<MetadataPlugin>()).Where(source => source.SupportedFields?.Any(fields.Contains) == true)
            .OrderBy(source => source.Name).ToArray();

        public async Task<T> Read<T>(MetadataPlugin source, Game game, CancellationToken token,
            Func<OnDemandMetadataProvider, GetMetadataFieldArgs, T> read) where T : class
        {
            await requests.WaitAsync(token).ConfigureAwait(false);
            try
            {
                return await Task.Run(() =>
                {
                    token.ThrowIfCancellationRequested();
                    using (var provider = source.GetMetadataProvider(new MetadataRequestOptions(game, false)))
                    {
                        return provider == null ? null : read(provider, new GetMetadataFieldArgs());
                    }
                }, token).ConfigureAwait(false);
            }
            finally { requests.Release(); }
        }
    }

    internal sealed class MediaDraft
    {
        public string Source { get; }
        public string Text { get; }
        public BitmapSource Image { get; }
        public EditableArtwork OriginalArtwork { get; }

        public MediaDraft(string source, string text) { Source = source; Text = text; }
        public MediaDraft(string source, BitmapSource image) { Source = source; Image = image; }
        public MediaDraft(string source, BitmapSource image, EditableArtwork original)
            : this(source, image) => OriginalArtwork = original;
    }

    internal sealed class EditableArtwork
    {
        public EditableArtwork(BitmapSource image, byte[] bytes, string extension)
        {
            Image = image;
            Bytes = bytes;
            Extension = extension;
        }

        public BitmapSource Image { get; }
        public byte[] Bytes { get; }
        public string Extension { get; }
    }

    internal sealed class ArtworkUndo
    {
        public ArtworkUndo(Guid gameId, LibraryField field, string previous, string applied, byte[] bytes, string extension)
        {
            GameId = gameId;
            Field = field;
            Previous = previous;
            Applied = applied;
            Bytes = bytes;
            Extension = extension;
        }

        public Guid GameId { get; }
        public LibraryField Field { get; }
        public string Previous { get; }
        public string Applied { get; }
        public byte[] Bytes { get; }
        public string Extension { get; }
    }
}
