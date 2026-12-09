using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed partial class NoticeBoard
    {
        private const int RoutineReminderLimit = 5;
        private readonly RoutineStore routineStore;
        private readonly DispatcherTimer routineRollover;
        private (Game Game, GameRoutine Routine)[] routineReminders = Array.Empty<(Game, GameRoutine)>();
        private DateTime lastRoutineDate;
        private int pendingRoutineUpdate;
        private bool showAllReminders;

        private void InvalidateRoutineReminders()
        {
            if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref pendingRoutineUpdate, 1) != 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                Interlocked.Exchange(ref pendingRoutineUpdate, 0);
                if (open) ReadRoutineReminders();
            }));
        }

        private void ReadRoutineReminders()
        {
            lastRoutineDate = routineStore.Today;
            var next = new List<(Game Game, GameRoutine Routine)>();
            foreach (var id in routineStore.SavedGames())
            {
                var game = api.Database.Games[id];
                if (game == null || game.Hidden || routineStore.Read(id, out var saved) != null) continue;
                foreach (var routine in saved.Routines.Where(item => item.NextReset.HasValue && item.Steps.Any(step => !step.Done)))
                    next.Add((game, routine));
            }
            routineReminders = next.OrderBy(item => item.Routine.NextReset)
                .ThenBy(item => item.Game.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Routine.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(item => item.Game.Id).ThenBy(item => item.Routine.Id).ToArray();
            RenderRoutineReminders();
        }

        private void RenderRoutineReminders()
        {
            var count = routineReminders.Length;
            Find<ContentControl>("RoutineReminderSection").Visibility = PanelVisibility(NoticePanel.Reminders, count > 0);
            ArrangeQueueSections(ActualWidth);
            Find<TextBlock>("RoutineReminderCount").Text = $"{count:N0} unfinished";
            var toggle = Find<Button>("ToggleRoutineReminders");
            toggle.Visibility = count > RoutineReminderLimit ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = showAllReminders ? "Show fewer" : "Show all";
            var rows = Find<StackPanel>("RoutineReminderItems");
            rows.Children.Clear();
            foreach (var entry in routineReminders.Take(showAllReminders ? count : RoutineReminderLimit))
            {
                var row = new DockPanel { Margin = new Thickness(6, 4, 6, 4) };
                var openRoutine = ActionButton("Open checklist", $"Open {entry.Routine.Name} for {entry.Game.Name}",
                    () => OpenReminder(entry.Game.Id, entry.Routine.Id));
                openRoutine.VerticalAlignment = VerticalAlignment.Center;
                openRoutine.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(openRoutine, Dock.Right);
                row.Children.Add(openRoutine);

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var title = Heading(entry.Routine.Name, 14);
                title.TextWrapping = TextWrapping.NoWrap;
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.ToolTip = title.Text;
                text.Children.Add(title);
                var remaining = entry.Routine.Steps.Count(step => !step.Done);
                text.Children.Add(Body($"{entry.Game.Name} · {remaining} left · Resets {entry.Routine.NextReset:d}"));
                row.Children.Add(text);

                var strip = new Border { Margin = new Thickness(0, 0, 0, 4), BorderThickness = new Thickness(1), Child = row };
                strip.SetResourceReference(Border.BackgroundProperty, "ReliquaryMeterWellBrush");
                strip.SetResourceReference(Border.BorderBrushProperty, "ReliquaryBrassShadowBrush");
                rows.Children.Add(strip);
            }
        }

        private void OpenReminder(Guid gameId, Guid routineId)
        {
            var game = api.Database.Games[gameId];
            if (game == null || game.Hidden)
            {
                ReadRoutineReminders();
                return;
            }

            var window = JournalUi.Window(api, "Routine checklist", Window.GetWindow(this), 755, 580);
            var checklist = new GameRoutines(api, routineStore, routineId) { GameContext = game };
            window.Content = new ScrollViewer
            {
                Content = checklist, Margin = new Thickness(10),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            window.ShowDialog();
        }
    }
}
