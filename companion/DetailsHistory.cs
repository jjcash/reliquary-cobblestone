using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class DetailsHistory
    {
        private const int VisitLimit = 64;
        private readonly IPlayniteAPI api;
        private readonly Action<Game> reveal;
        private readonly List<Guid> visits = new List<Guid>();
        private volatile Dispatcher dispatcher;
        private int cursor = -1;
        private bool moving;

        public event EventHandler Changed;

        public DetailsHistory(IPlayniteAPI api, Action<Game> reveal)
        {
            this.api = api;
            this.reveal = reveal;
        }

        public void Start()
        {
            if (dispatcher != null) return;
            dispatcher = api.MainView.UIDispatcher;
            api.Database.Games.ItemCollectionChanged += GamesChanged;
            api.Database.Games.ItemUpdated += GamesUpdated;
            Observe(api.MainView.SelectedGames?.Take(2).ToList());
        }

        public void Stop()
        {
            var ui = dispatcher;
            if (ui == null) return;
            if (!ui.CheckAccess())
            {
                if (!ui.HasShutdownStarted) ui.Invoke(Stop);
                return;
            }
            dispatcher = null;
            api.Database.Games.ItemCollectionChanged -= GamesChanged;
            api.Database.Games.ItemUpdated -= GamesUpdated;
            visits.Clear();
            cursor = -1;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Observe(IReadOnlyList<Game> games)
        {
            var ui = dispatcher;
            if (ui == null || games?.Count != 1) return;
            var id = games[0]?.Id;
            if (!id.HasValue) return;
            if (ui.CheckAccess()) Record(id.Value);
            else if (!ui.HasShutdownStarted) ui.BeginInvoke(new Action(() => Record(id.Value)));
        }

        private void Record(Guid id)
        {
            if (dispatcher == null || moving || FindVisible(id) == null || (cursor >= 0 && visits[cursor] == id)) return;
            visits.RemoveRange(cursor + 1, visits.Count - cursor - 1);
            visits.Add(id);
            if (visits.Count > VisitLimit) visits.RemoveAt(0);
            cursor = visits.Count - 1;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private Game FindVisible(Guid id)
        {
            var game = api.Database.Games[id];
            return game != null && !game.Hidden ? game : null;
        }

        private int FindDestination(int direction)
        {
            for (var index = cursor + direction; index >= 0 && index < visits.Count; index += direction)
            {
                if (visits[index] != visits[cursor] && FindVisible(visits[index]) != null) return index;
            }
            return -1;
        }

        public Game Destination(int direction)
        {
            var index = FindDestination(direction);
            return index < 0 ? null : FindVisible(visits[index]);
        }

        public void Move(int direction)
        {
            if (moving) return;
            var index = FindDestination(direction);
            if (index < 0) return;
            var game = FindVisible(visits[index]);
            if (game == null) return;
            moving = true;
            try
            {
                reveal(game);
                var selection = api.MainView.SelectedGames?.Take(2).ToList();
                if (selection?.Count == 1 && selection[0].Id == game.Id) cursor = index;
            }
            finally
            {
                moving = false;
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        private void GamesChanged(object sender, ItemCollectionChangedEventArgs<Game> args) =>
            RefreshDestinations(args.RemovedItems?.Select(game => game.Id));

        private void GamesUpdated(object sender, ItemUpdatedEventArgs<Game> args) =>
            RefreshDestinations(args.UpdatedItems.Where(change => change.OldData?.Hidden != change.NewData?.Hidden ||
                change.OldData?.Name != change.NewData?.Name).Select(change => change.NewData?.Id ?? change.OldData.Id));

        private void RefreshDestinations(IEnumerable<Guid> games)
        {
            var ids = games?.ToArray();
            var ui = dispatcher;
            if (ids == null || ids.Length == 0 || ui == null || ui.HasShutdownStarted) return;
            ui.BeginInvoke(new Action(() =>
            {
                if (dispatcher != null && visits.Any(ids.Contains)) Changed?.Invoke(this, EventArgs.Empty);
            }));
        }
    }

    internal sealed class DetailsHistoryControl : PluginUserControl
    {
        private readonly DetailsHistory history;
        private readonly Button back;
        private readonly Button forward;

        public DetailsHistoryControl(DetailsHistory history)
        {
            this.history = history;
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            back = AddButton(buttons, -1, "Back", "ReliquaryHistoryBack");
            forward = AddButton(buttons, 1, "Forward", "ReliquaryHistoryForward");
            Content = buttons;
            Loaded += (_, __) =>
            {
                history.Changed += UpdateButtons;
                UpdateButtons(this, EventArgs.Empty);
            };
            Unloaded += (_, __) => history.Changed -= UpdateButtons;
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            UpdateButtons(this, EventArgs.Empty);
        }

        private Button AddButton(Panel owner, int direction, string caption, string icon)
        {
            var arrow = new Path { Width = 16, Height = 16, Stretch = Stretch.Uniform, IsHitTestVisible = false };
            RenderOptions.SetEdgeMode(arrow, EdgeMode.Aliased);
            arrow.SetResourceReference(Path.DataProperty, icon);
            arrow.SetResourceReference(Shape.FillProperty, "ReliquaryBrassLightBrush");
            var button = new Button { Width = 36, Height = 42, Margin = new Thickness(0, 0, 5, 3),
                Content = arrow, IsEnabled = false, ToolTip = caption };
            button.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
            System.Windows.Automation.AutomationProperties.SetName(button, caption);
            ToolTipService.SetShowOnDisabled(button, true);
            button.Click += (_, __) => history.Move(direction);
            owner.Children.Add(button);
            return button;
        }

        private void UpdateButtons(object sender, EventArgs args)
        {
            SetDestination(back, "Back", GameContext == null ? null : history.Destination(-1));
            SetDestination(forward, "Forward", GameContext == null ? null : history.Destination(1));
        }

        private static void SetDestination(Button button, string caption, Game destination)
        {
            button.IsEnabled = destination != null;
            button.ToolTip = destination == null ? caption : $"{caption} · {destination.Name}";
        }
    }
}
