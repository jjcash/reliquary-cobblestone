using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace ReliquaryCobblestone
{
    internal sealed partial class LibraryCheck
    {
        private LibraryMedia media;
        private MediaDraft pendingMedia;
        private CancellationTokenSource mediaRequest;
        private Guid? mediaGame;
        private LibraryField mediaField;
        private string initialValue;
        private bool showSources;

        private TextBox DescriptionDraft => Get<TextBox>("DescriptionDraft");
        private ComboBox MetadataSource => Get<ComboBox>("MetadataSource");
        private ComboBox MediaTemplate => Get<ComboBox>("MediaTemplate");

        private void ConnectMediaTools(LibraryMedia libraryMedia)
        {
            media = libraryMedia;
            MediaTemplate.ItemsSource = LibraryMediaTemplate.Names;
            MediaTemplate.SelectedIndex = 0;
            MetadataSource.DisplayMemberPath = nameof(MetadataPlugin.Name);
            Get<Button>("FindAsset").Click += (_, __) => OpenSources();
            Get<Button>("CloseSource").Click += (_, __) => { ClearMediaTools(); UpdatePreview(); };
            Get<Button>("SearchSource").Click += (_, __) =>
            {
                if (MetadataSource.SelectedItem is MetadataPlugin provider)
                    PreviewMedia((game, field, token) => media.Find(provider, game, field, token));
            };
            Get<Button>("ImportAsset").Click += (_, __) => ImportMedia();
            Get<Button>("PasteAsset").Click += (_, __) => PasteMedia();
            CommandBindings.Add(new CommandBinding(ApplicationCommands.Paste,
                (_, args) =>
                {
                    if (!CanPasteMedia()) return;
                    args.Handled = true;
                    PasteMedia();
                },
                (_, args) =>
                {
                    if (!CanPasteMedia()) return;
                    args.CanExecute = true;
                    args.Handled = true;
                }));
            Get<Button>("GenerateAsset").Click += (_, __) => GenerateMedia();
            Get<Button>("CopyAiPrompt").Click += (_, __) => CopyAiPrompt();
            Get<Button>("EditAsset").Click += (_, __) => EditArtwork();
            Get<Button>("UndoAssetEdit").Click += (_, __) => UndoArtworkEdit();
            Get<Button>("DiscardAsset").Click += (_, __) => { ClearMediaTools(); UpdatePreview(); };
            Get<Button>("ApplyAsset").Click += (_, __) => ApplyMedia();
            Get<Button>("CompareMetadata").Click += (_, __) => CompareMetadata();
            DescriptionDraft.TextChanged += (_, __) =>
                Get<Button>("ApplyAsset").IsEnabled = pendingMedia?.Image != null || !string.IsNullOrWhiteSpace(DescriptionDraft.Text);
        }

        private void CompareMetadata()
        {
            var selected = Selected;
            var game = selected == null ? null : api.Database.Games[selected.Id];
            if (game == null || game.Hidden) return;
            if (new MetadataComparison(api, media.Sources, game).Open(Window.GetWindow(this))) StartScan();
        }

        private void UpdateMediaTools(AuditGame game, LibraryField field)
        {
            if (game?.Id != mediaGame || field != mediaField)
            {
                ClearMediaTools();
                mediaGame = game?.Id;
                mediaField = field;
            }

            var description = field == LibraryField.Description;
            var idle = mediaRequest == null && pendingMedia == null;
            var missing = game != null && (description ? game.NoDescription : game.Assets[(int)field].Missing);
            Get<Button>("FindAsset").IsEnabled = idle && missing;
            Get<Button>("ImportAsset").IsEnabled = idle && game != null;
            Get<Button>("ImportAsset").Content = description ? "Write Description" : "Choose File";
            var paste = Get<Button>("PasteAsset");
            paste.Visibility = description ? Visibility.Collapsed : Visibility.Visible;
            paste.IsEnabled = CanPasteMedia();
            Get<Button>("GenerateAsset").IsEnabled = idle && game != null;
            var copy = Get<Button>("CopyAiPrompt");
            copy.Visibility = description ? Visibility.Collapsed : Visibility.Visible;
            copy.IsEnabled = idle && !description && missing;
            var edit = Get<Button>("EditAsset");
            edit.Visibility = description ? Visibility.Collapsed : Visibility.Visible;
            edit.IsEnabled = idle && !description && game != null && game.Assets[(int)field].IsLocal;
            var undo = Get<Button>("UndoAssetEdit");
            var editToUndo = media.LatestEdit;
            var canUndo = editToUndo != null && editToUndo.GameId == game?.Id && editToUndo.Field == field &&
                media.SameArtwork(editToUndo.GameId, field, editToUndo.Applied);
            undo.Visibility = canUndo ? Visibility.Visible : Visibility.Collapsed;
            undo.IsEnabled = idle && canUndo;
            MediaTemplate.Visibility = description ? Visibility.Collapsed : Visibility.Visible;
            MediaTemplate.IsEnabled = idle && game != null;
            Get<Border>("ProviderBar").Visibility = showSources ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("SearchSource").IsEnabled = idle && MetadataSource.SelectedItem != null;
            MetadataSource.IsEnabled = idle;
            Get<Border>("CandidateBar").Visibility = pendingMedia == null ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("ApplyAsset").Content = missing ? "Apply to Game" : "Replace in Game";
            Get<Button>("ApplyAsset").IsEnabled = pendingMedia != null && (!description || !string.IsNullOrWhiteSpace(DescriptionDraft.Text));
        }

        private void ClearMediaTools()
        {
            mediaRequest?.Cancel();
            mediaRequest = null;
            pendingMedia = null;
            DescriptionDraft.Clear();
            showSources = false;
            MediaMessage(null);
        }

        private void OpenSources()
        {
            try
            {
                var sources = media.MediaSources(mediaField);
                if (sources.Length == 0)
                {
                    MediaMessage("No installed Playnite metadata source supports this field.");
                    return;
                }
                var previous = (MetadataSource.SelectedItem as MetadataPlugin)?.Id;
                MetadataSource.ItemsSource = sources;
                MetadataSource.SelectedItem = sources.FirstOrDefault(item => item.Id == previous) ?? sources[0];
                showSources = true;
                MediaMessage("Choose a metadata source. Results stay in preview until you apply them.");
                UpdatePreview();
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not list Library Check metadata sources.");
                MediaMessage("Playnite could not list installed metadata sources.");
            }
        }

        private void ImportMedia()
        {
            if (mediaField == LibraryField.Description)
            {
                PreviewMedia((game, _, __) => Task.FromResult(new MediaDraft("Manual edit", AuditGame.PlainDescription(game.Description))));
                return;
            }
            var path = api.Dialogs.SelectFile("Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico;*.webp;*.tif;*.tiff|All files|*.*");
            if (string.IsNullOrEmpty(path)) return;
            PreviewMedia(async (_, __, token) => new MediaDraft("Local file",
                await Task.Run(() => LibraryMedia.LoadImage(new MetadataFile(path), token), token)));
        }

        private void GenerateMedia()
        {
            var template = Math.Max(0, MediaTemplate.SelectedIndex);
            var libraryName = Selected?.Library;
            PreviewMedia(async (game, field, token) =>
            {
                if (field == LibraryField.Description) return new MediaDraft("Library metadata", LibraryMediaTemplate.Describe(api, game));
                var paths = new[] { LibraryMedia.Value(game, field), game.BackgroundImage, game.CoverImage, game.Icon }
                    .Where(path => !string.IsNullOrWhiteSpace(path)).Distinct().ToArray();
                var art = await Task.Run(() => paths.Select(path => LocalArtwork.Read(api, path, 1280)).FirstOrDefault(image => image != null), token);
                token.ThrowIfCancellationRequested();
                return new MediaDraft(LibraryMediaTemplate.Names[template], LibraryMediaTemplate.Draw(game, field, template, libraryName, art));
            });
        }

        private bool CanPasteMedia() => open && !IsStorage && !ShowingManual &&
            mediaField != LibraryField.Description && mediaGame.HasValue && Selected?.Id == mediaGame &&
            mediaRequest == null && pendingMedia == null;

        private void PasteMedia()
        {
            if (!CanPasteMedia()) return;
            var id = mediaGame.Value;
            var field = mediaField;
            var game = api.Database.Games[id];
            if (game == null || game.Hidden) return;
            try
            {
                var expected = LibraryMedia.Value(game, field);
                var bitmap = LibraryMedia.ReadClipboardImage(readClipboard());
                if (!CanPasteMedia() || mediaGame != id || mediaField != field) return;
                if (!media.SameArtwork(id, field, expected))
                {
                    MediaMessage("The artwork changed while pasting. Check the selected game and try again.");
                    return;
                }
                showSources = false;
                PreviewMedia((_, __, ___) => Task.FromResult(new MediaDraft("Clipboard image", bitmap)));
            }
            catch (InvalidDataException error) { MediaMessage(error.Message); }
            catch (ExternalException) { MediaMessage("The clipboard is busy. Try Paste Image again."); }
        }

        private void CopyAiPrompt()
        {
            var selected = Selected;
            var field = mediaField;
            if (!open || IsStorage || ShowingManual ||
                field == LibraryField.Description || mediaRequest != null || pendingMedia != null ||
                selected == null || selected.Id != mediaGame || !selected.Assets[(int)field].Missing) return;

            var game = api.Database.Games[selected.Id];
            if (game == null || game.Hidden) return;
            var kind = field.ToString().ToLowerInvariant();
            var current = new AuditArtwork(api, LibraryMedia.Value(game, field), kind);
            current.Inspect();
            if (!current.Missing)
            {
                MediaMessage($"This game already has a {kind}.");
                StartScan();
                return;
            }

            try
            {
                copyArtworkPrompt(LibraryArtworkPrompt.Build(api, game, field));
                MediaMessage($"Copied the {kind} prompt for “{game.Name}”.");
            }
            catch (ExternalException)
            {
                MediaMessage("The clipboard is busy. Try Copy AI Prompt again.");
            }
        }

        private void EditArtwork()
        {
            PreviewMedia(async (game, field, token) =>
            {
                var expected = LibraryMedia.Value(game, field);
                var original = await Task.Run(() => media.ReadEditable(expected), token);
                token.ThrowIfCancellationRequested();
                if (!open || !media.SameArtwork(game.Id, field, expected))
                    throw new InvalidDataException("The selected artwork changed. Refresh before editing it.");
                var image = new ArtworkEditor(api, Window.GetWindow(this), game.Name, field, original.Image).Show();
                return image == null ? null : new MediaDraft("Edited artwork", image, original);
            }, editing: true);
        }

        private void UndoArtworkEdit()
        {
            var editToUndo = media.LatestEdit;
            if (editToUndo == null || editToUndo.GameId != mediaGame || editToUndo.Field != mediaField
                || mediaRequest != null || pendingMedia != null) return;
            try
            {
                if (!media.UndoEdit(editToUndo))
                {
                    UpdatePreview();
                    MediaMessage("The artwork changed after this edit. Refresh to see the current image.");
                    return;
                }
                media.LatestEdit = null;
                UpdatePreview();
                MediaMessage("Original artwork restored.");
                StartScan();
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not restore Library Check artwork.");
                MediaMessage("Playnite could not restore the original image. You can retry Undo.");
            }
        }

        private async void PreviewMedia(Func<Game, LibraryField, CancellationToken, Task<MediaDraft>> prepare, bool editing = false)
        {
            if (!mediaGame.HasValue || mediaRequest != null || pendingMedia != null) return;
            var game = api.Database.Games[mediaGame.Value];
            if (game == null || game.Hidden) return;
            var request = new CancellationTokenSource();
            mediaRequest = request;
            var field = mediaField;
            initialValue = LibraryMedia.Value(game, field);
            MediaMessage(showSources ? "Searching the selected source…" : "Preparing a local preview…");
            UpdatePreview();
            try
            {
                var draft = await prepare(game.GetCopy(), field, request.Token);
                if (mediaRequest != request || !open) return;
                pendingMedia = draft;
                DescriptionDraft.Text = draft?.Text ?? "";
                if (draft != null) showSources = false;
                var noResult = editing ? "Artwork edit canceled." :
                    "This source returned no usable result. Try another source or choose local media.";
                MediaMessage(draft == null ? noResult :
                    "Preview only. Apply to save this field to Playnite.");
            }
            catch (OperationCanceledException)
            {
                if (mediaRequest == request) MediaMessage("The request timed out or was canceled.");
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not prepare a Library Check media preview.");
                if (mediaRequest == request)
                    MediaMessage(error is InvalidDataException ? error.Message : "The preview could not be loaded. Try another source or file.");
            }
            finally
            {
                if (mediaRequest == request)
                {
                    mediaRequest = null;
                    UpdatePreview();
                    if (field == LibraryField.Description && pendingMedia != null) DescriptionDraft.Focus();
                }
                request.Dispose();
            }
        }

        private void ApplyMedia()
        {
            if (!mediaGame.HasValue || pendingMedia == null) return;
            try
            {
                var isEdit = pendingMedia.OriginalArtwork != null;
                var savedEdit = isEdit ? media.ApplyEdit(mediaGame.Value, mediaField, initialValue, pendingMedia) : null;
                var saved = isEdit ? savedEdit != null : media.Apply(mediaGame.Value, mediaField, initialValue, pendingMedia, DescriptionDraft.Text);
                if (!saved)
                {
                    MediaMessage("The game or field changed. Discard this preview and refresh before trying again.");
                    return;
                }
                if (isEdit) media.LatestEdit = savedEdit;
                ClearMediaTools();
                MediaMessage("Saved to Playnite.");
                UpdatePreview();
                StartScan();
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not apply Library Check media to Playnite.");
                MediaMessage("Playnite could not save this field. Your preview is still available.");
            }
        }

        private void MediaMessage(string message)
        {
            var label = Get<TextBlock>("AssetMessage");
            label.Text = message;
            label.Visibility = message == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
