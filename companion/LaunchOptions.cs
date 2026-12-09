using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;

namespace ReliquaryCobblestone
{
    internal sealed class LaunchOptions : PluginUserControl
    {
        private readonly IPlayniteAPI api;
        private readonly Button button;
        private readonly ContextMenu menu;
        private volatile Game selectedGame;

        public LaunchOptions(IPlayniteAPI api)
        {
            this.api = api;
            Visibility = Visibility.Collapsed;
            button = new Button { Width = 36, Height = 42, Content = Glyph("ReliquaryPixelLaunchOptions", 16), ToolTip = "Launch options" };
            button.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
            AutomationProperties.SetName(button, "Launch options");
            menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, MinWidth = 218, MaxWidth = 380, MaxHeight = 420 };
            menu.SetResourceReference(StyleProperty, "ReliquaryLaunchMenu");
            button.ContextMenu = menu;
            button.Click += (_, __) => menu.IsOpen = true;
            menu.Opened += (_, __) => PopulateMenu();
            Content = button;

            Loaded += (_, __) =>
            {
                api.Database.Games.ItemUpdated += GameUpdated;
                Refresh();
            };
            Unloaded += (_, __) =>
            {
                api.Database.Games.ItemUpdated -= GameUpdated;
                menu.IsOpen = false;
            };
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            selectedGame = newContext;
            Refresh();
        }

        private void GameUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            var id = selectedGame?.Id;
            if (!id.HasValue || !args.UpdatedItems.Any(item => item.NewData?.Id == id) || Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (IsLoaded && selectedGame?.Id == id) Refresh();
            }));
        }

        private Game CurrentGame() => selectedGame is Game game ? api.Database.Games[game.Id] : null;

        private static bool CanLaunch(Game game) => game != null && game.IsInstalled &&
            !game.IsLaunching && !game.IsRunning && !game.IsInstalling && !game.IsUninstalling;

        private static bool MayHaveMultiplePlayActions(Game game)
        {
            var play = game.GameActions?.Where(action => action?.IsPlayAction == true).Take(2).ToArray();
            if (play == null || play.Length == 0) return false;
            if (play.Length == 2 || (game.IncludeLibraryPluginAction && game.PluginId != Guid.Empty)) return true;
            var onlyAction = play[0];
            return onlyAction.Type == GameActionType.Emulator &&
                (onlyAction.EmulatorId == Guid.Empty || onlyAction.EmulatorProfileId == null || game.Roms?.Count > 1);
        }

        private void Refresh()
        {
            menu.IsOpen = false;
            menu.Items.Clear();
            var game = CurrentGame();
            Visibility = CanLaunch(game) && (MayHaveMultiplePlayActions(game) ||
                game.GameActions?.Any(action => action != null && !action.IsPlayAction) == true)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PopulateMenu()
        {
            var game = CurrentGame();
            if (!CanLaunch(game))
            {
                menu.IsOpen = false;
                return;
            }

            menu.Items.Clear();
            AddItem(MayHaveMultiplePlayActions(game) ? "Choose play action…" : "Play in Playnite", "ReliquaryPixelLaunchPlay",
                () => { if (CanLaunchSelection(game.Id)) api.StartGame(game.Id); });

            var utilities = game.GameActions?.Where(action => action != null && !action.IsPlayAction).ToList();
            if (utilities == null || utilities.Count == 0) return;
            menu.Items.Add(new Separator());
            foreach (var action in utilities)
            {
                var name = string.IsNullOrWhiteSpace(action.Name) ? "Unnamed game action" : action.Name;
                var shownAction = action.GetCopy();
                AddItem(name, "ReliquaryPixelLaunchUtility", () =>
                {
                    var current = CurrentGame();
                    if (current?.Id != game.Id || !CanLaunch(current)) return;
                    var registered = current.GameActions?.FirstOrDefault(existing => existing != null && !existing.IsPlayAction && shownAction.Equals(existing));
                    if (registered != null) api.StartGameAction(game.Id, registered);
                });
            }
        }

        private bool CanLaunchSelection(Guid id)
        {
            var game = CurrentGame();
            return game?.Id == id && CanLaunch(game);
        }

        private void AddItem(string text, string icon, Action invoke)
        {
            var label = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            var item = new MenuItem { Header = label, Icon = Glyph(icon, 15) };
            AutomationProperties.SetName(item, text);
            item.SetResourceReference(StyleProperty, "ReliquaryLaunchMenuItem");
            item.Click += (_, __) => invoke();
            menu.Items.Add(item);
        }

        private static Path Glyph(string geometry, double size)
        {
            var glyph = new Path { Width = size, Height = size, Stretch = Stretch.Uniform, IsHitTestVisible = false };
            glyph.SetResourceReference(Path.DataProperty, geometry);
            glyph.SetResourceReference(Shape.FillProperty, "ReliquaryBrassLightBrush");
            RenderOptions.SetEdgeMode(glyph, EdgeMode.Aliased);
            return glyph;
        }
    }
}
