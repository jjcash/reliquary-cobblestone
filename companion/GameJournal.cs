using Playnite.SDK;
using Playnite.SDK.Controls;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ReliquaryCobblestone
{
    internal sealed class GameJournal
    {
        private readonly IPlayniteAPI api;
        private readonly ActivityHistory history;
        private readonly HashSet<Guid> restoring = new HashSet<Guid>();
        private Guid[] completionStatuses = Array.Empty<Guid>();

        public GameJournal(IPlayniteAPI api, ActivityHistory history)
        {
            this.api = api;
            this.history = history;
        }

        public event Action<Guid> Refreshed;
        public event Action CompletionTrackingChanged;
        public IEnumerable<CompletionStatus> Statuses => api.Database.CompletionStatuses;
        public Game Find(Guid gameId) => api.Database.Games[gameId];
        public bool Tracks(Guid statusId) => Array.IndexOf(completionStatuses, statusId) >= 0;
        public string StatusName(Guid id) => api.Database.CompletionStatuses?[id]?.Name ?? "No status";
        public ActivityHistory.ActivityRecord LastSession(Guid gameId) => history.LastSession(gameId);
        public ActivityHistory.ActivityRecord CompletionFor(Game game) => history.CompletionFor(game.Id, game.CompletionStatusId);

        public void Start(Guid[] configured)
        {
            completionStatuses = configured ?? (Statuses ?? Enumerable.Empty<CompletionStatus>())
                .Where(status => string.Equals(status.Name, "Beaten", StringComparison.OrdinalIgnoreCase) ||
                                 string.Equals(status.Name, "Completed", StringComparison.OrdinalIgnoreCase))
                .Select(status => status.Id).ToArray();
            api.Database.Games.ItemUpdated += OnGamesUpdated;
        }

        public void Stop() => api.Database.Games.ItemUpdated -= OnGamesUpdated;

        public void Announce(Guid gameId) => Refreshed?.Invoke(gameId);

        private void OnGamesUpdated(object sender, ItemUpdatedEventArgs<Game> args)
        {
            foreach (var item in args.UpdatedItems)
            {
                if (item.NewData != null)
                {
                    var game = item.NewData;
                    if (item.OldData != null && item.OldData.CompletionStatusId != game.CompletionStatusId &&
                        Tracks(game.CompletionStatusId))
                    {
                        lock (restoring)
                        {
                            if (!restoring.Contains(game.Id))
                            {
                                history.Complete(game);
                            }
                        }
                    }

                    Announce(game.Id);
                }
            }
        }

        public ActivityHistory.ActivityRecord LatestMilestone() => history.RecentCompletions()
            .FirstOrDefault(record =>
            {
                var game = Find(record.GameId);
                return game != null && !game.Hidden && game.CompletionStatusId == record.StatusId;
            });

        public IReadOnlyList<Guid> CompletionSelection => completionStatuses;

        public void SetCompletionStatuses(Guid[] statuses)
        {
            if (new HashSet<Guid>(completionStatuses).SetEquals(statuses)) return;
            completionStatuses = statuses;
            CompletionTrackingChanged?.Invoke();
        }

        public StatusUndo ChangeStatus(Guid gameId, Guid value)
        {
            var game = Find(gameId);
            if (game == null || game.CompletionStatusId == value)
            {
                return null;
            }

            var previousStatus = game.CompletionStatusId;
            var prior = history.CompletionFor(gameId, value)?.EventId;
            var edited = game.GetCopy();
            edited.CompletionStatusId = value;
            api.Database.Games.Update(edited);
            var recorded = history.CompletionFor(gameId, value)?.EventId;
            return new StatusUndo(gameId, previousStatus, value, recorded != prior ? recorded.GetValueOrDefault() : Guid.Empty);
        }

        public void UndoStatus(StatusUndo change)
        {
            var game = Find(change.GameId);
            if (game?.CompletionStatusId != change.ChangedStatus)
            {
                return;
            }

            lock (restoring)
            {
                restoring.Add(game.Id);
            }

            try
            {
                var edited = game.GetCopy();
                edited.CompletionStatusId = change.PreviousStatus;
                api.Database.Games.Update(edited);
                history.Revert(game.Id, change.CompletionEvent);
                Announce(game.Id);
            }
            finally
            {
                lock (restoring)
                {
                    restoring.Remove(game.Id);
                }
            }
        }

        public void Rate(Guid id, int? value)
        {
            if (value < 0 || value > 100)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            var game = Find(id);
            if (game != null && game.UserScore != value)
            {
                var edited = game.GetCopy();
                edited.UserScore = value;
                api.Database.Games.Update(edited);
            }
        }

        public bool SaveNote(Guid id, string original, string note)
        {
            var game = Find(id);
            if (game == null || game.Notes != original)
            {
                return false;
            }

            if (game.Notes != note)
            {
                var edited = game.GetCopy();
                edited.Notes = note;
                api.Database.Games.Update(edited);
            }

            return true;
        }

        public void EditNote(Guid id, Window owner)
        {
            var game = Find(id);
            if (game == null)
            {
                return;
            }

            var dialog = JournalUi.Window(api, "Where I left off", owner, 520, 345);
            var fields = JournalUi.LoadLayout("NoteEditor");
            ((TextBlock)fields.FindName("GameTitle")).Text = game.Name;
            var original = game.Notes;
            var editor = (TextBox)fields.FindName("NoteText");
            editor.Text = original ?? "";
            ((Button)fields.FindName("SaveNote")).Click += (_, __) =>
            {
                if (editor.Text == (original ?? "") || SaveNote(id, original, editor.Text))
                {
                    dialog.DialogResult = true;
                }
                else
                {
                    api.Dialogs.ShowMessage("This game’s notes changed while the editor was open. Copy any edits you want to keep and reopen the note.");
                }
            };
            dialog.Content = fields;
            dialog.Loaded += (_, __) =>
            {
                editor.Focus();
            };
            dialog.ShowDialog();
        }

        public void EditScore(Guid id, Window owner)
        {
            var game = Find(id);
            if (game == null)
            {
                return;
            }

            var dialog = JournalUi.Window(api, "Personal score", owner, 440, 246);
            dialog.MinWidth = 400;
            dialog.MinHeight = 228;
            var fields = JournalUi.LoadLayout("ScoreEditor");
            ((TextBlock)fields.FindName("GameTitle")).Text = game.Name;
            var input = (TextBox)fields.FindName("ScoreInput");
            var feedback = (TextBlock)fields.FindName("ScoreFeedback");
            input.Text = game.UserScore?.ToString(CultureInfo.CurrentCulture) ?? "";
            input.TextChanged += (_, __) => feedback.Text = "";
            ((Button)fields.FindName("SaveScore")).Click += (_, __) =>
            {
                if (int.TryParse(input.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out var score) && score >= 0 && score <= 100)
                {
                    Rate(id, score);
                    dialog.DialogResult = true;
                }
                else
                {
                    feedback.Text = "Enter a whole number from 0 to 100.";
                    input.Focus();
                    input.SelectAll();
                }
            };
            ((Button)fields.FindName("ClearScore")).Click += (_, __) =>
            {
                Rate(id, null);
                dialog.DialogResult = true;
            };
            dialog.Content = fields;
            dialog.Loaded += (_, __) =>
            {
                input.Focus();
                input.SelectAll();
            };
            dialog.ShowDialog();
        }

        internal sealed class StatusUndo
        {
            public StatusUndo(Guid gameId, Guid previousStatus, Guid changedStatus, Guid completionEvent)
            {
                GameId = gameId;
                PreviousStatus = previousStatus;
                ChangedStatus = changedStatus;
                CompletionEvent = completionEvent;
            }

            public Guid GameId { get; }
            public Guid PreviousStatus { get; }
            public Guid ChangedStatus { get; }
            public Guid CompletionEvent { get; }
        }
    }

    internal sealed class JournalSettings
    {
        public Guid[] CompletionStatuses { get; set; }
    }

    internal static class JournalUi
    {
        public static Grid LoadLayout(string name)
        {
            using (var resource = typeof(JournalUi).Assembly.GetManifestResourceStream($"ReliquaryCobblestone.{name}.xaml"))
            {
                return (Grid)System.Windows.Markup.XamlReader.Load(resource);
            }
        }

        public static Window Window(IPlayniteAPI api, string title, Window owner, double width, double height)
        {
            var window = api.Dialogs.CreateWindow(new WindowCreationOptions { ShowCloseButton = true });
            window.Owner = owner ?? api.Dialogs.GetCurrentAppWindow();
            window.Title = title;
            window.Width = width;
            window.Height = height;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            if (window.TryFindResource("ReliquaryStoneBrush") is Brush)
            {
                window.SetResourceReference(Control.BackgroundProperty, "ReliquaryStoneBrush");
            }
            window.Loaded += (_, __) => StyleCaption(window);
            return window;
        }

        private static void StyleCaption(Window window)
        {
            var caption = window.Template?.FindName("PART_TextTitle", window) as TextBlock;
            if (caption == null || !(window.TryFindResource("ReliquaryActionFont") is FontFamily)) return;

            caption.Margin = new Thickness(13, 2, 8, 0);
            caption.FontSize = 16;
            caption.Opacity = 1;
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            caption.SetResourceReference(TextBlock.FontFamilyProperty, "ReliquaryActionFont");
            caption.SetResourceReference(TextBlock.ForegroundProperty, "ReliquaryBrassLightBrush");
        }

        public static StackPanel DialogBody() => new StackPanel { Margin = new Thickness(16) };

        public static TextBlock Label(string text)
        {
            var label = new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return label;
        }

        public static Button Button(string caption, Action click)
        {
            var button = new Button { Content = caption, MinHeight = 30, Margin = new Thickness(0, 3, 6, 3),
                Padding = new Thickness(9, 4, 9, 4) };
            button.Click += (_, __) => click();
            return button;
        }

        public static string Duration(ulong seconds)
        {
            var hours = seconds / 3600;
            var minutes = seconds / 60 % 60;
            return hours > 0 ? $"{hours:N0}h {minutes}m" : minutes > 0 ? $"{minutes}m" : $"{seconds}s";
        }

        public static int Stars(int? score) => score.HasValue ? (Math.Max(0, Math.Min(100, score.Value)) + 10) / 20 : 0;

        public static string Excerpt(string note)
        {
            var text = (note ?? "").Trim();
            return text.Length > 240 ? text.Substring(0, 240).TrimEnd() + "…" : text;
        }
    }

    internal abstract class GameJournalElement : PluginUserControl
    {
        protected GameJournal Journal { get; }
        private volatile Game boundGame;

        protected GameJournalElement(GameJournal journal)
        {
            Journal = journal;
            Visibility = Visibility.Collapsed;
            Loaded += (_, __) => { Journal.Refreshed += OnRefreshed; Refresh(); };
            Unloaded += (_, __) => Journal.Refreshed -= OnRefreshed;
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            base.GameContextChanged(oldContext, newContext);
            boundGame = newContext;
            Refresh();
        }

        private void OnRefreshed(Guid id)
        {
            if (boundGame?.Id == id && !Dispatcher.HasShutdownStarted)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (IsLoaded && GameContext?.Id == id) Refresh();
                }));
            }
        }

        protected void Refresh()
        {
            var game = GameContext == null ? null : Journal.Find(GameContext.Id);
            Visibility = game != null && Display(game) ? Visibility.Visible : Visibility.Collapsed;
        }

        protected abstract bool Display(Game game);
    }

    internal sealed class GameJournalControl : GameJournalElement
    {
        private readonly ComboBox status;
        private readonly Button score;
        private readonly Button undo;
        private readonly Button[] stars = new Button[5];
        private GameJournal.StatusUndo undoChange;
        private bool updating;

        public GameJournalControl(GameJournal journal) : base(journal)
        {
            var actions = new WrapPanel();
            Content = actions;
            var completion = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 3) };
            status = new ComboBox { Width = 151, Height = 42, DisplayMemberPath = "Name", SelectedValuePath = "Id" };
            status.SetResourceReference(StyleProperty, "ReliquaryJournalStatus");
            AutomationProperties.SetName(status, "Completion status");
            status.SelectionChanged += (_, change) =>
            {
                if (!updating && GameContext != null && change.AddedItems.Count == 1 &&
                    change.AddedItems[0] is CompletionStatus selected)
                {
                    undoChange = journal.ChangeStatus(GameContext.Id, selected.Id);
                    UpdateStatusActions(selected.Id);
                }
            };
            completion.Children.Add(status);
            undo = JournalUi.Button("Undo status", () =>
            {
                var change = undoChange;
                undoChange = null;
                if (change != null) journal.UndoStatus(change);
                Refresh();
            });
            undo.Height = 42;
            undo.Margin = new Thickness(6, 0, 0, 0);
            undo.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
            completion.Children.Add(undo);
            actions.Children.Add(completion);

            var rating = new ContentControl
            {
                Height = 42,
                Margin = new Thickness(0, 0, 6, 3),
                Focusable = false
            };
            rating.SetResourceReference(StyleProperty, "ReliquaryJournalRatingFrame");
            var starButtons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rating.Content = starButtons;
            actions.Children.Add(rating);
            for (var index = 0; index < stars.Length; index++)
            {
                var number = index + 1;
                var star = JournalUi.Button("☆", () =>
                {
                    if (GameContext != null) journal.Rate(GameContext.Id, number * 20);
                    Refresh();
                });
                star.SetResourceReference(StyleProperty, "ReliquaryJournalRatingStar");
                star.Margin = new Thickness(0);
                star.Padding = new Thickness(0);
                star.Width = 25;
                AutomationProperties.SetName(star, $"Rate {number} of 5 stars");
                star.ToolTip = $"Set score to {number * 20}/100";
                stars[index] = star;
                starButtons.Children.Add(star);
            }

            score = JournalUi.Button("Set score", () =>
            {
                if (GameContext != null) journal.EditScore(GameContext.Id, Window.GetWindow(this));
                Refresh();
            });
            score.SetResourceReference(StyleProperty, "ReliquaryJournalRatingScore");
            score.Margin = new Thickness(0);
            score.Padding = new Thickness(8, 0, 4, 0);
            score.ToolTip = "Edit exact score";
            starButtons.Children.Add(score);
        }

        public override void GameContextChanged(Game oldContext, Game newContext)
        {
            if (oldContext?.Id != newContext?.Id) undoChange = null;
            base.GameContextChanged(oldContext, newContext);
        }

        protected override bool Display(Game game)
        {
            updating = true;
            try
            {
                status.ItemsSource = new[] { new CompletionStatus("No status") { Id = Guid.Empty } }
                    .Concat((Journal.Statuses ?? Enumerable.Empty<CompletionStatus>()).OrderBy(item => item.Name)).ToList();
                status.SelectedValue = game.CompletionStatusId;
                UpdateStatusActions(game.CompletionStatusId);
                var filled = JournalUi.Stars(game.UserScore);
                for (var index = 0; index < stars.Length; index++) stars[index].Content = index < filled ? "★" : "☆";
                score.Content = game.UserScore.HasValue ? $"{game.UserScore}/100" : "Set score";
                AutomationProperties.SetName(score, "Edit personal score · " + score.Content);
            }
            finally { updating = false; }

            return true;
        }

        private void UpdateStatusActions(Guid current)
        {
            status.ToolTip = "Completion status · " + Journal.StatusName(current);
            undo.Visibility = undoChange?.ChangedStatus == current ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    internal sealed class GameJournalNote : GameJournalElement
    {
        private readonly Button note;

        public GameJournalNote(GameJournal journal) : base(journal)
        {
            var glyph = new System.Windows.Shapes.Path { Width = 17, Height = 17, Stretch = Stretch.Uniform,
                IsHitTestVisible = false };
            glyph.SetResourceReference(System.Windows.Shapes.Path.DataProperty, "ReliquaryPixelScroll");
            glyph.SetResourceReference(System.Windows.Shapes.Path.FillProperty, "ReliquaryBrassLightBrush");
            RenderOptions.SetEdgeMode(glyph, EdgeMode.Aliased);
            note = new Button { Content = glyph, Width = 42, Height = 42 };
            note.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
            note.Click += (_, __) =>
            {
                if (GameContext != null) journal.EditNote(GameContext.Id, Window.GetWindow(this));
            };
            Content = note;
        }

        protected override bool Display(Game game)
        {
            var title = string.IsNullOrWhiteSpace(game.Notes) ? "Add game notes" : "Open game notes";
            note.ToolTip = title;
            AutomationProperties.SetName(note, title);
            return true;
        }
    }

    internal sealed class GameJournalSession : GameJournalElement
    {
        private readonly TextBlock duration;
        private readonly TextBlock date;

        public GameJournalSession(GameJournal journal) : base(journal)
        {
            var layout = JournalUi.LoadLayout("SessionSummary");
            duration = (TextBlock)layout.FindName("SessionDuration");
            date = (TextBlock)layout.FindName("SessionDate");
            Content = layout;
        }

        protected override bool Display(Game game)
        {
            var last = Journal.LastSession(game.Id);
            if (last == null) return false;
            duration.Text = JournalUi.Duration(last.ElapsedSeconds.GetValueOrDefault());
            date.Text = last.AtUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
            return true;
        }
    }
}
