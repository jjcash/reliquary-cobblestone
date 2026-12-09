using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using SessionRecord = ReliquaryCobblestone.ActivityHistory.ActivityRecord;

namespace ReliquaryCobblestone
{
    internal sealed partial class StatisticsPage
    {
        private SessionRecord[] recordedSessions;
        private SessionRecord lastExcludedSession;
        private bool showingExcluded;

        private void ConnectSessionExclusions()
        {
            Get<Button>("ToggleExcludedSessions").Click += (_, __) =>
            {
                showingExcluded = !showingExcluded;
                page = 0;
                RenderTimeline();
                SessionChangeMessage(showingExcluded ? "These sessions are excluded from Cobblestone’s totals and recaps." : "");
            };
            Get<Button>("UndoSessionExclusion").Click += (_, __) =>
            {
                if (lastExcludedSession != null) ChangeSession(lastExcludedSession, false);
            };
        }

        private Button SessionAction(SessionRecord record, DateTimeOffset timestamp)
        {
            var action = record.Excluded ? "Restore" : "Exclude";
            var name = ActivityStatistics.GameName(api.Database.Games[record.GameId]);
            var button = JournalUi.Button(action, () => ChangeSession(record, !record.Excluded));
            button.SetResourceReference(StyleProperty, "ReliquaryBrassAction");
            button.Margin = new Thickness(6, 1, 0, 1);
            button.ToolTip = record.Excluded ? "Restore this session to Cobblestone’s totals." : "Exclude this session from Cobblestone’s totals.";
            AutomationProperties.SetName(button, $"{action} session for {name} at {timestamp:g}");
            return button;
        }

        private void ChangeSession(SessionRecord record, bool excluded)
        {
            var error = history.SetSessionExcluded(record, excluded);
            if (error != null)
            {
                SessionChangeMessage(error);
                return;
            }
            lastExcludedSession = excluded ? record : null;
            SessionChanged?.Invoke(record.GameId);
            Refresh(false);
            Get<Button>("ToggleExcludedSessions").Focus();
            SessionChangeMessage(excluded ? "Session excluded from Cobblestone’s activity and recaps." :
                "Session restored to Cobblestone’s activity and recaps.");
        }

        private void UpdateSessionControls()
        {
            var toggle = Get<Button>("ToggleExcludedSessions");
            toggle.Content = showingExcluded ? "View included" : "View excluded";
            toggle.IsEnabled = summary.HistoryAvailable;
            Get<HeaderedContentControl>("TimelinePanel").Header = showingExcluded ? "Excluded sessions" : "Session timeline";
            Get<Button>("UndoSessionExclusion").Visibility = lastExcludedSession != null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void SessionChangeMessage(string message)
        {
            var status = Get<TextBlock>("SessionChangeStatus");
            status.Text = message;
            status.Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
