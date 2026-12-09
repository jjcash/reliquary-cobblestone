using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    internal sealed partial class NoticeBoard
    {
        private bool CompactBoard => preferences.Current.Density == NoticeDensity.Compact;
        private double PanelGap => CompactBoard ? 7 : 12;

        private Visibility PanelVisibility(NoticePanel panel, bool available = true) =>
            available && preferences.Current.Shows(panel) ? Visibility.Visible : Visibility.Collapsed;

        private void ApplyBoardPreferences()
        {
            Find<FrameworkElement>("PicksSection").Visibility = Find<FrameworkElement>("PickPools").Visibility = PanelVisibility(NoticePanel.Picks);
            Find<FrameworkElement>("ContinueSection").Visibility = PanelVisibility(NoticePanel.Continue);
            Find<FrameworkElement>("UpNextSection").Visibility = PanelVisibility(NoticePanel.Queue);
            Find<FrameworkElement>("PlayedSection").Visibility = PanelVisibility(NoticePanel.Played);
            Find<FrameworkElement>("AddedSection").Visibility = PanelVisibility(NoticePanel.Added);
            Find<StackPanel>("BoardContents").Margin = new Thickness(CompactBoard ? 7 : 10);
            Find<Grid>("BoardQueues").Margin = new Thickness(0, 0, 0, PanelGap);
            foreach (var name in new[] { "OpenLibrary", "OpenSettings", "Shuffle", "InstalledPool", "UnplayedPool", "AddedPool" })
                Find<FrameworkElement>(name).Height = CompactBoard ? 32 : 38;
            narrow = null;
            ApplyWidth(ActualWidth);
        }

        private void BoardPreferencesChanged()
        {
            dirty = true;
            if (!open) return;
            ApplyBoardPreferences();
            ReadSpotlight();
            RenderRoutineReminders();
            UpdateShelves();
        }
    }
}
