using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace ReliquaryCobblestone
{
    internal sealed partial class NoticeBoard
    {
        private readonly HowLongToBeatEstimates estimates;
        private IReadOnlyDictionary<Guid, long> mainEstimates = new Dictionary<Guid, long>();

        private void LoadPickEstimates()
        {
            try
            {
                mainEstimates = estimates.Load().Estimates.Where(row => row.Main > 0)
                    .ToDictionary(row => row.GameId, row => row.Main);
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
            {
                mainEstimates = new Dictionary<Guid, long>();
                LogManager.GetLogger().Warn(error, "Could not read saved HowLongToBeat estimates for the Notice Board.");
            }
        }

        private Border PickCard(Game game)
        {
            var coverWidth = CompactBoard ? 132 : 164;
            var art = Artwork(game.CoverImage, "DefaultGameCover", coverWidth * 1.5, 328, Stretch.Uniform);
            art.Width = coverWidth;
            art.BorderThickness = new Thickness(2);
            art.SetResourceReference(Border.BorderBrushProperty, "ReliquaryPewterBrush");
            var cover = new Grid();
            cover.Children.Add(art);
            foreach (var horizontal in new[] { HorizontalAlignment.Left, HorizontalAlignment.Right })
            foreach (var vertical in new[] { VerticalAlignment.Top, VerticalAlignment.Bottom })
            {
                var corner = new Image { HorizontalAlignment = horizontal, VerticalAlignment = vertical,
                    Style = (Style)layout.FindResource("NoticeRivet") };
                cover.Children.Add(corner);
            }

            var content = new DockPanel { Margin = new Thickness(8) };
            var actions = new UniformGrid { Columns = 2, Margin = new Thickness(0, 6, 0, 0) };
            var play = ActionButton("Play", "Play " + game.Name, () =>
            {
                if (CanLaunch(api.Database.Games[game.Id])) api.StartGame(game.Id);
            }, true);
            play.IsEnabled = CanLaunch(game);
            play.Margin = new Thickness(0, 0, 3, 0);
            play.SetResourceReference(Control.BackgroundProperty, "ReliquarySelectionBrush");
            actions.Children.Add(play);
            var details = Details(game, "Picks", true);
            details.Margin = new Thickness(3, 0, 0, 0);
            actions.Children.Add(details);
            DockPanel.SetDock(actions, Dock.Bottom);
            content.Children.Add(actions);

            var info = new StackPanel();
            info.Children.Add(new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = cover
            });
            var title = Heading(game.Name, 15);
            title.Margin = new Thickness(0, 6, 0, 2);
            title.TextWrapping = TextWrapping.NoWrap;
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = game.Name;
            info.Children.Add(title);

            var platforms = (game.PlatformIds ?? Enumerable.Empty<Guid>()).Select(id => api.Database.Platforms?[id]?.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name)).Distinct(StringComparer.CurrentCultureIgnoreCase);
            info.Children.Add(Body(string.Join(" · ", platforms.Append(LibraryLabel(game)))));
            var genre = (game.GenreIds ?? Enumerable.Empty<Guid>()).Select(id => api.Database.Genres?[id]?.Name)
                .FirstOrDefault(name => !string.IsNullOrWhiteSpace(name));
            var release = game.ReleaseDate?.Year.ToString(CultureInfo.CurrentCulture);
            var mainStory = mainEstimates.TryGetValue(game.Id, out var seconds) ? $"Main story {TimeLabel((ulong)seconds)}" : null;
            var metadata = string.Join(" · ", new[] { release, genre, mainStory }.Where(value => !string.IsNullOrEmpty(value)));
            if (metadata.Length > 0) info.Children.Add(Body(metadata));
            content.Children.Add(info);

            var frame = new Border { BorderThickness = new Thickness(1), Margin = new Thickness(3), Child = content };
            frame.SetResourceReference(Border.BackgroundProperty, "ReliquaryMeterWellBrush");
            frame.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
            return frame;
        }
    }
}
