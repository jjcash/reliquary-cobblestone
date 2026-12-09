using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace ReliquaryCobblestone
{
    internal sealed class GameRoutines : PluginUserControl
    {
        private static readonly (string Name, string[] Steps)[] Templates =
        {
            ("Blank checklist", Array.Empty<string>()),
            ("Pre-session setup", new[] { "Check my notes from last session", "Verify settings and controls", "Choose today’s objective" }),
            ("Daily objectives", new[] { "Check the daily objectives", "Complete the tasks I picked", "Note anything to come back to" }),
            ("Completion cleanup", new[] { "Finish remaining objectives", "Archive my save or screenshots", "Set my completion status and personal score" })
        };

        private readonly IPlayniteAPI api;
        private readonly RoutineStore store;
        private readonly Grid layout;
        private readonly ComboBox routines;
        private readonly ComboBox schedule;
        private readonly ListBox steps;
        private readonly TextBox input;
        private readonly DispatcherTimer rollover;
        private readonly Guid? initialRoutine;
        private DateTime currentDate;
        private Guid? gameId;
        private RoutineFile file;
        private ResetSnapshot undo;
        private bool rendering;

        public GameRoutines(IPlayniteAPI api, RoutineStore store, Guid? initialRoutine = null)
        {
            this.api = api;
            this.store = store;
            this.initialRoutine = initialRoutine;
            layout = JournalUi.LoadLayout("GameRoutines");
            Content = layout;
            Visibility = Visibility.Collapsed;
            routines = Get<ComboBox>("RoutineChoices");
            schedule = Get<ComboBox>("ResetSchedule");
            schedule.ItemsSource = new[] { "Manual only", "Daily", "Weekly (Monday)" };
            schedule.SelectionChanged += (_, __) => ChangeSchedule();
            steps = Get<ListBox>("Steps");
            input = Get<TextBox>("StepText");
            rollover = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
            rollover.Tick += (_, __) => { if (currentDate != store.Today) Load(); };
            IsVisibleChanged += (_, args) =>
            {
                if ((bool)args.NewValue && gameId.HasValue) Load();
                else rollover.Stop();
            };
            routines.SelectionChanged += (_, __) =>
            {
                if (rendering) return;
                input.Clear();
                Status("");
                ShowRoutine();
            };
            steps.SelectionChanged += (_, __) => SetActions();
            steps.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(ToggleStep));
            input.TextChanged += (_, __) => SetActions();
            input.PreviewKeyDown += (_, args) =>
            {
                if (args.Key != Key.Enter) return;
                args.Handled = true;
                AddStep();
            };
            Get<Button>("CreateRoutine").Click += (_, __) => CreateRoutine();
            Get<Button>("RenameRoutine").Click += (_, __) => RenameRoutine();
            Get<Button>("DeleteRoutine").Click += (_, __) => DeleteRoutine();
            Get<Button>("ResetRoutine").Click += (_, __) => Reset();
            Get<Button>("UndoReset").Click += (_, __) => Undo();
            Get<Button>("AddStep").Click += (_, __) => AddStep();
            Get<Button>("EditStep").Click += (_, __) => EditStep();
            Get<Button>("DeleteStep").Click += (_, __) => ChangeStep((list, index) => list.RemoveAt(index), selected: false);
            Get<Button>("MoveStepUp").Click += (_, __) => MoveStep(-1);
            Get<Button>("MoveStepDown").Click += (_, __) => MoveStep(1);
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            var next = newContext?.Id;
            if (gameId == next) return;
            var alreadyVisible = IsVisible;
            gameId = next;
            file = null;
            input.Clear();
            Render();
            Status("");
            Visibility = next.HasValue ? Visibility.Visible : Visibility.Collapsed;
            if (next.HasValue && alreadyVisible) Load();
        }

        private GameRoutine Active => routines.SelectedItem as GameRoutine;
        private RoutineStep SelectedStep => steps.SelectedItem as RoutineStep;

        private void Load(Guid? routineId = null, Guid? stepId = null)
        {
            if (!gameId.HasValue) return;
            currentDate = store.Today;
            routineId = routineId ?? Active?.Id ?? initialRoutine;
            stepId = stepId ?? SelectedStep?.Id;
            Status(store.Read(gameId.Value, out file));
            Render(routineId, stepId);
        }

        private void Render(Guid? routineId = null, Guid? stepId = null)
        {
            rendering = true;
            routines.ItemsSource = file?.Routines;
            routines.SelectedItem = file?.Routines.Find(item => item.Id == routineId) ?? file?.Routines.FirstOrDefault();
            rendering = false;
            ShowRoutine(stepId);
        }

        private void ShowRoutine(Guid? stepId = null)
        {
            var routine = Active;
            Get<FrameworkElement>("RoutinePanel").Visibility = routine == null ? Visibility.Collapsed : Visibility.Visible;
            Get<FrameworkElement>("Empty").Visibility = file != null && routine == null ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("CreateRoutine").IsEnabled = file != null;
            routines.IsEnabled = routine != null;
            rendering = true;
            schedule.SelectedIndex = routine == null ? -1 : (int)routine.Frequency;
            rendering = false;
            var reset = Get<TextBlock>("NextReset");
            reset.Text = routine?.NextReset is DateTime date ? $"Next reset · {date:d} {date:t}" : "";
            if (IsVisible && file?.Routines.Any(item => item.Frequency != RoutineFrequency.Manual) == true)
                rollover.Start();
            else rollover.Stop();
            steps.ItemsSource = routine?.Steps;
            steps.SelectedItem = routine?.Steps.Find(item => item.Id == stepId);
            SetActions();
        }

        private void ChangeSchedule()
        {
            var routine = Active;
            if (rendering || routine == null || !gameId.HasValue || schedule.SelectedIndex < 0) return;
            var next = (RoutineFrequency)schedule.SelectedIndex;
            if (routine.Frequency == next) return;
            if (Save(gameId.Value, file.Revision, data =>
            {
                var saved = data.Routines.Find(item => item.Id == routine.Id);
                saved.Frequency = next;
                saved.PeriodStart = null;
            }, routine.Id, SelectedStep?.Id) == null)
            {
                Status(next == RoutineFrequency.Manual ? "Automatic resets turned off." : "Reset schedule saved.");
            }
        }

        private void SetActions()
        {
            var routine = Active;
            var selected = SelectedStep;
            var index = routine?.Steps.IndexOf(selected) ?? -1;
            var done = routine?.Steps.Count(step => step.Done) ?? 0;
            Get<TextBlock>("Progress").Text = $"{done} / {routine?.Steps.Count ?? 0} complete";
            Get<Button>("RenameRoutine").IsEnabled = routine != null;
            Get<Button>("DeleteRoutine").IsEnabled = routine != null;
            Get<Button>("ResetRoutine").IsEnabled = done > 0;
            Get<Button>("UndoReset").IsEnabled = CanUndo();
            Get<Button>("EditStep").IsEnabled = index >= 0;
            Get<Button>("DeleteStep").IsEnabled = index >= 0;
            Get<Button>("MoveStepUp").IsEnabled = index > 0;
            Get<Button>("MoveStepDown").IsEnabled = index >= 0 && index + 1 < routine.Steps.Count;
            Get<Button>("AddStep").IsEnabled = routine != null && !string.IsNullOrWhiteSpace(input.Text);
        }

        private void CreateRoutine()
        {
            if (file == null || !gameId.HasValue) return;
            var id = gameId.Value;
            var revision = file.Revision;
            EditText("New routine", "Routine name", "", RoutineStore.TitleLength, true, (name, template) =>
            {
                var routine = new GameRoutine { Name = name, Steps = Templates[template].Steps
                    .Select(text => new RoutineStep { Text = text }).ToList() };
                return Save(id, revision, data => data.Routines.Add(routine), routine.Id);
            });
        }

        private void RenameRoutine()
        {
            var routine = Active;
            if (routine == null || !gameId.HasValue) return;
            var id = gameId.Value;
            var revision = file.Revision;
            EditText("Rename routine", "Routine name", routine.Name, RoutineStore.TitleLength, false,
                (name, _) => Save(id, revision, data => data.Routines.Find(item => item.Id == routine.Id).Name = name, routine.Id));
        }

        private void DeleteRoutine()
        {
            var routine = Active;
            if (routine == null || !gameId.HasValue) return;
            var id = gameId.Value;
            var revision = file.Revision;
            var dialog = JournalUi.Window(api, "Delete routine", Window.GetWindow(this), 460, 215);
            var fields = JournalUi.LoadLayout("RoutineDelete");
            ((TextBlock)fields.FindName("DeleteMessage")).Text = $"Delete “{routine.Name}” and its checklist?";
            ((Button)fields.FindName("CancelDelete")).Click += (_, __) => dialog.DialogResult = false;
            ((Button)fields.FindName("ConfirmDelete")).Click += (_, __) => dialog.DialogResult = true;
            dialog.Loaded += (_, __) =>
            {
                ((Button)fields.FindName("CancelDelete")).Focus();
            };
            dialog.Content = fields;
            if (dialog.ShowDialog() == true)
                Save(id, revision, data => data.Routines.RemoveAll(item => item.Id == routine.Id));
        }

        private void AddStep()
        {
            var routine = Active;
            var text = input.Text.Trim();
            if (routine == null || text.Length == 0 || !gameId.HasValue) return;
            var step = new RoutineStep { Text = text };
            if (Save(gameId.Value, file.Revision, data => data.Routines.Find(item => item.Id == routine.Id).Steps.Add(step),
                routine.Id, step.Id) == null)
            {
                input.Clear();
                input.Focus();
            }
        }

        private void EditStep()
        {
            var routine = Active;
            var step = SelectedStep;
            if (routine == null || step == null || !gameId.HasValue) return;
            var id = gameId.Value;
            var revision = file.Revision;
            EditText("Edit step", "Step text", step.Text, RoutineStore.StepLength, false, (text, _) =>
                Save(id, revision, data => data.Routines.Find(item => item.Id == routine.Id)
                    .Steps.Find(item => item.Id == step.Id).Text = text, routine.Id, step.Id));
        }

        private void MoveStep(int direction)
        {
            var routine = Active;
            var index = routine?.Steps.IndexOf(SelectedStep) ?? -1;
            if (index < 0 || index + direction < 0 || index + direction >= routine.Steps.Count) return;
            ChangeStep((list, at) =>
            {
                var step = list[at];
                list.RemoveAt(at);
                list.Insert(at + direction, step);
            });
        }

        private void ChangeStep(Action<System.Collections.Generic.List<RoutineStep>, int> change, bool selected = true)
        {
            var routine = Active;
            var step = SelectedStep;
            if (routine == null || step == null || !gameId.HasValue) return;
            Save(gameId.Value, file.Revision, data =>
            {
                var list = data.Routines.Find(item => item.Id == routine.Id).Steps;
                change(list, list.FindIndex(item => item.Id == step.Id));
            }, routine.Id, selected ? (Guid?)step.Id : null);
        }

        private void ToggleStep(object sender, RoutedEventArgs args)
        {
            if (!(args.OriginalSource is CheckBox box) || !(box.DataContext is RoutineStep step)) return;
            var focus = box.IsKeyboardFocusWithin;
            var done = box.IsChecked == true;
            steps.SelectedItem = step;
            ChangeStep((list, index) => list[index].Done = done);
            if (focus && steps.SelectedItem != null)
            {
                steps.UpdateLayout();
                if (steps.ItemContainerGenerator.ContainerFromItem(steps.SelectedItem) is ListBoxItem row)
                    row.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
            }
        }

        private void Reset()
        {
            var routine = Active;
            if (routine == null || !gameId.HasValue) return;
            var id = gameId.Value;
            var checkedSteps = routine.Steps.Where(step => step.Done).Select(step => step.Id).ToArray();
            if (checkedSteps.Length == 0) return;
            if (Save(id, file.Revision, data =>
                data.Routines.Find(item => item.Id == routine.Id).Steps.ForEach(step => step.Done = false), routine.Id,
                SelectedStep?.Id) == null)
            {
                undo = new ResetSnapshot { Game = id, Routine = routine.Id, Revision = file.Revision, Completed = checkedSteps };
                Status("Checklist reset.");
                SetActions();
            }
        }

        private bool CanUndo() => undo != null && undo.Game == gameId && undo.Routine == Active?.Id && undo.Revision == file?.Revision;

        private void Undo()
        {
            if (!CanUndo()) return;
            var snapshot = undo;
            if (Save(snapshot.Game, snapshot.Revision, data => data.Routines.Find(item => item.Id == snapshot.Routine)
                .Steps.ForEach(step => step.Done = snapshot.Completed.Contains(step.Id)), snapshot.Routine, SelectedStep?.Id) == null)
            {
                undo = null;
                Status("Checklist progress restored.");
            }
        }

        private string Save(Guid id, long revision, Action<RoutineFile> change, Guid? routineId = null, Guid? stepId = null)
        {
            if (id != gameId || api.Database.Games[id] == null) return "The selected game changed.";
            var problem = store.Update(id, revision, change, out var updated);
            if (problem == null)
            {
                file = updated;
                Render(routineId, stepId);
            }
            else
            {
                Load(routineId, stepId);
            }
            Status(problem);
            return problem;
        }

        private void EditText(string title, string label, string original, int limit, bool showTemplates, Func<string, int, string> save)
        {
            var dialog = JournalUi.Window(api, title, Window.GetWindow(this), 470, showTemplates ? 260 : 197);
            var fields = JournalUi.LoadLayout("RoutineEditor");
            var entry = (TextBox)fields.FindName("Entry");
            entry.MaxLength = limit;
            entry.Text = original;
            AutomationProperties.SetName(entry, label);
            ((TextBlock)fields.FindName("FieldLabel")).Text = label;
            var starter = (ComboBox)fields.FindName("StarterTemplate");
            starter.ItemsSource = Templates.Select(template => template.Name).ToArray();
            starter.SelectedIndex = 0;
            if (showTemplates)
            {
                ((FrameworkElement)fields.FindName("StarterOptions")).Visibility = Visibility.Visible;
                var suggested = "";
                starter.SelectionChanged += (_, __) =>
                {
                    var next = starter.SelectedIndex > 0 ? Templates[starter.SelectedIndex].Name : "";
                    if (entry.Text == suggested) entry.Text = next;
                    suggested = next;
                };
            }
            var validation = (TextBlock)fields.FindName("Validation");
            ((Button)fields.FindName("SaveEntry")).Click += (_, __) =>
            {
                var value = entry.Text.Trim();
                var error = value.Length == 0 ? "Enter a name or step to save." : save(value, starter.SelectedIndex);
                if (error == null) dialog.DialogResult = true;
                else validation.Text = error;
            };
            dialog.Content = fields;
            dialog.Loaded += (_, __) =>
            {
                entry.Focus();
                entry.SelectAll();
            };
            dialog.ShowDialog();
        }

        private void Status(string message) => Get<TextBlock>("Status").Text = message ?? "";
        private T Get<T>(string name) where T : class => (T)layout.FindName(name);

        private sealed class ResetSnapshot
        {
            public Guid Game { get; set; }
            public Guid Routine { get; set; }
            public long Revision { get; set; }
            public Guid[] Completed { get; set; }
        }
    }
}
