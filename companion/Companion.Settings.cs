using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    public sealed partial class Companion
    {
        private static readonly (NoticePanel Panel, string Name)[] BoardOptions =
        {
            (NoticePanel.Milestone, "Recent completion"), (NoticePanel.Picks, "Pick Something to Play"),
            (NoticePanel.Continue, "Continue Playing"), (NoticePanel.Spotlight, "Playlist Spotlight"),
            (NoticePanel.Queue, "Up Next"), (NoticePanel.Reminders, "Routine Reminders"),
            (NoticePanel.Played, "Recently Played"), (NoticePanel.Added, "Recently Added")
        };
        private bool settingsOpen;

        private void OpenCompanionSettings(Window owner = null)
        {
            PlayniteApi.MainView.UIDispatcher.Invoke(() =>
            {
                if (settingsOpen || !IsCobblestoneDesktop || !HasCobblestoneStyles) return;
                settingsOpen = true;
                try { ShowCompanionSettings(owner); }
                finally { settingsOpen = false; }
            });
        }

        private void ShowCompanionSettings(Window owner)
        {
            var layout = JournalUi.LoadLayout("CompanionSettings");
            var density = (ComboBox)layout.FindName("BoardDensity");
            density.ItemsSource = new[] { "Comfortable", "Compact" };
            var panels = (WrapPanel)layout.FindName("BoardPanels");
            var panelChoices = BoardOptions.Select(option => new { option.Panel, Check = PreferenceCheck(option.Name) }).ToArray();
            foreach (var choice in panelChoices) panels.Children.Add(choice.Check);

            var statuses = (WrapPanel)layout.FindName("TrackingStatuses");
            var statusChoices = (journal.Statuses ?? Enumerable.Empty<CompletionStatus>()).OrderBy(status => status.Name)
                .Select(status => new { status.Id, Check = PreferenceCheck(status.Name) }).ToArray();
            foreach (var choice in statusChoices) statuses.Children.Add(choice.Check);
            if (statusChoices.Length == 0) statuses.Children.Add(JournalUi.Label("Playnite has no completion statuses."));
            var knownIds = new HashSet<Guid>(statusChoices.Select(choice => choice.Id));
            var area = SystemParameters.WorkArea;
            var window = JournalUi.Window(PlayniteApi, "Companion Settings", owner, Math.Min(730, area.Width - 28), Math.Min(600, area.Height - 40));
            window.Content = layout;
            var save = (Button)layout.FindName("SaveSettings");
            var message = (TextBlock)layout.FindName("SettingsError");
            LoadSavedSettings();
            ((Button)layout.FindName("OpenBackupDiagnostics")).Click += (_, __) =>
            {
                if (OpenBackupDiagnostics(window)) LoadSavedSettings();
            };
            ((Button)layout.FindName("CancelSettings")).Click += (_, __) => window.DialogResult = false;
            save.Click += (_, __) =>
            {
                var previousSelection = new HashSet<Guid>(journal.CompletionSelection);
                var selection = statusChoices.Where(choice => choice.Check.IsChecked == true).Select(choice => choice.Id)
                    .Concat(previousSelection.Where(id => !knownIds.Contains(id))).ToArray();
                var changedStatuses = !previousSelection.SetEquals(selection);
                var chosen = new CompanionPreferences
                {
                    HiddenPanels = panelChoices.Where(choice => choice.Check.IsChecked != true)
                        .Aggregate(NoticePanel.None, (hidden, choice) => hidden | choice.Panel),
                    Density = (NoticeDensity)density.SelectedIndex,
                    CompletionStatuses = changedStatuses ? selection : preferences.Current.CompletionStatuses
                };
                var error = preferences.Save(chosen);
                if (error != null) { message.Text = error; return; }
                if (changedStatuses) journal.SetCompletionStatuses(selection);
                window.DialogResult = true;
            };
            window.ShowDialog();

            void LoadSavedSettings()
            {
                var current = preferences.Current;
                density.SelectedIndex = (int)current.Density;
                foreach (var choice in panelChoices) choice.Check.IsChecked = current.Shows(choice.Panel);
                foreach (var choice in statusChoices) choice.Check.IsChecked = journal.Tracks(choice.Id);
                save.IsEnabled = preferences.Error == null;
                message.Text = preferences.Error ?? "";
            }
        }

        private static CheckBox PreferenceCheck(string name)
        {
            var text = JournalUi.Label(name);
            text.MaxWidth = 190;
            var check = new CheckBox { Content = text, Margin = new Thickness(0, 0, 8, 5), Width = 224 };
            check.SetResourceReference(Control.StyleProperty, "ReliquaryPixelCheckBox");
            AutomationProperties.SetName(check, name);
            return check;
        }
    }
}
