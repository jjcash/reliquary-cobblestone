using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PixelGlyph = System.Windows.Shapes.Path;

namespace ReliquaryCobblestone
{
    internal sealed partial class NoticeBoard
    {
        private readonly UpNextQueue upNext;
        private const string QueueShelf = "UpNext";
        private static readonly Geometry MoveEarlier = Geometry.Parse("M0,7 V5 H2 V3 H4 V1 H6 V3 H8 V5 H10 V7 H8 V6 H6 V11 H4 V6 H2 V7 Z");
        private static readonly Geometry MoveLater = Geometry.Parse("M0,5 V7 H2 V9 H4 V11 H6 V9 H8 V7 H10 V5 H8 V6 H6 V1 H4 V6 H2 V5 Z");

        private void RefreshUpNext()
        {
            if (open) RenderUpNext();
        }

        private void RenderUpNext()
        {
            foreach (var key in detailsButtons.Keys.Where(key => key.Item1 == QueueShelf).ToArray())
                detailsButtons.Remove(key);
            var cards = Find<WrapPanel>("UpNextCards");
            var count = Find<TextBlock>("UpNextCount");
            cards.Children.Clear();
            count.Text = "";
            IReadOnlyList<Guid> ids;
            try
            {
                ids = upNext.Read();
            }
            catch (Exception error) when (error is InvalidDataException || error is IOException || error is UnauthorizedAccessException)
            {
                QueueMessage("Couldn’t read the saved Up Next queue.");
                return;
            }

            count.Text = $"{ids.Count} / {UpNextQueue.Capacity}";
            QueueMessage(ids.Count == 0 ? "Right-click a game in the library and choose Add to Up Next." : "");
            for (var index = 0; index < ids.Count; index++)
            {
                var id = ids[index];
                Action earlier = index > 0 ? () => ChangeQueue(upNext.Move(id, -1), id) : (Action)null;
                Action later = index < ids.Count - 1 ? () => ChangeQueue(upNext.Move(id, 1), id) : (Action)null;
                cards.Children.Add(ShelfCard(id, QueueShelf, index + 1, earlier, later,
                    name => ShelfIcon("Remove from Up Next", name, () => ChangeQueue(upNext.Remove(id), id), "ReliquaryPixelClose")));
            }
        }

        private Border ShelfCard(Guid id, string shelf, int position, Action earlier, Action later, Func<string, Button> finalAction)
        {
            var game = api.Database.Games[id];
            var name = game == null ? "Game removed from library" : game.Hidden ? "Hidden game" : game.Name;
            if (game?.Hidden == true) game = null;
            var iconSize = CompactBoard ? 32 : 38;
            var content = new StackPanel { Margin = new Thickness(CompactBoard ? 4 : 6) };
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, CompactBoard ? 4 : 6) };
            var artwork = Artwork(game?.Icon, "DefaultGameIcon", iconSize, 76);
            artwork.Width = iconSize;
            artwork.Margin = new Thickness(0, 0, 7, 0);
            header.Children.Add(artwork);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Heading($"{position:00}  {name}", 14);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = name;
            text.Children.Add(title);
            if (game != null)
            {
                var library = Body(LibraryLabel(game));
                library.TextWrapping = TextWrapping.NoWrap;
                library.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(library);
            }
            header.Children.Add(text);
            content.Children.Add(header);

            var buttons = new DockPanel();
            var controls = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(controls, Dock.Right);
            buttons.Children.Add(controls);
            controls.Children.Add(ShelfIcon("Move earlier", name, earlier, geometry: MoveEarlier));
            controls.Children.Add(ShelfIcon("Move later", name, later, geometry: MoveLater));
            controls.Children.Add(finalAction(name));

            if (game != null)
            {
                var play = ShelfIcon("Play", name, () =>
                {
                    var latest = api.Database.Games[id];
                    if (CanLaunch(latest)) api.StartGame(id);
                }, "ReliquaryPixelLaunchPlay");
                play.IsEnabled = CanLaunch(game);
                play.Margin = new Thickness(0, 0, 3, 0);
                buttons.Children.Add(play);
                var details = Details(game, shelf);
                details.Padding = new Thickness(3, 4, 3, 4);
                buttons.Children.Add(details);
            }
            else
            {
                buttons.LastChildFill = false;
            }
            content.Children.Add(buttons);

            var card = new Border { Margin = new Thickness(2.5, 0, 2.5, 5), BorderThickness = new Thickness(1), Child = content };
            card.SetResourceReference(Border.BackgroundProperty, "ReliquaryMeterWellBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            return card;
        }

        private Button ShelfIcon(string label, string game, Action action, string resource = null, Geometry geometry = null)
        {
            var description = label + " · " + game;
            var button = ActionButton("", description, () => action?.Invoke());
            button.IsEnabled = action != null;
            button.Width = 30;
            button.Padding = new Thickness(5);
            button.Margin = new Thickness(3, 0, 0, 0);
            button.ToolTip = description;
            var glyph = new PixelGlyph { Width = 12, Height = 12, Stretch = Stretch.Uniform, Data = geometry };
            if (resource != null) glyph.SetResourceReference(PixelGlyph.DataProperty, resource);
            glyph.SetResourceReference(PixelGlyph.FillProperty, "ReliquaryBrassLightBrush");
            RenderOptions.SetEdgeMode(glyph, EdgeMode.Aliased);
            button.Content = glyph;
            return button;
        }

        private void ChangeQueue(string error, Guid id)
        {
            if (error != null)
            {
                QueueMessage(error);
                return;
            }
            if (detailsButtons.TryGetValue(Tuple.Create(QueueShelf, id), out var button)) Keyboard.Focus(button);
        }

        private void QueueMessage(string message)
        {
            var feedback = Find<TextBlock>("UpNextMessage");
            feedback.Text = message;
            feedback.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private static bool CanLaunch(Game game) => game?.IsInstalled == true && !game.Hidden &&
            !game.IsLaunching && !game.IsRunning && !game.IsInstalling && !game.IsUninstalling;
    }
}
