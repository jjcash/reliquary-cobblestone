using Playnite.SDK;
using System;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    internal sealed partial class LibraryCheck
    {
        private enum ManualFilter { Missing, WebOnly, Local, Broken, Excluded, All }

        private ComboBox manualFilter;
        private CheckBox noManualExpected;
        private GameReferences manualReferences;
        private ScrollViewer manualInspector;
        private bool IsLastImport => view.SelectedIndex == (int)View.LastImport;
        private bool ShowingManual => view.SelectedIndex == (int)View.Manuals || (IsLastImport && asset.SelectedIndex == ManualAsset);

        private void ConnectManualTools(Func<string> dataDirectory)
        {
            manualFilter = Get<ComboBox>("ManualFilter");
            manualFilter.ItemsSource = new[] { "Missing manual", "Web link only", "Local manual available", "Broken file path", "No manual expected", "All manual statuses" };
            manualFilter.SelectedIndex = (int)ManualFilter.Missing;
            manualFilter.SelectionChanged += (_, __) => ApplyFilters();
            noManualExpected = Get<CheckBox>("NoManualExpected");
            noManualExpected.Click += (_, __) => ChangeManualExpectation();
            manualReferences = new GameReferences(api, dataDirectory, manualsOnly: true);
            manualInspector = new ScrollViewer
            {
                Content = manualReferences,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        private void UpdateViewControls()
        {
            var showManuals = view.SelectedIndex == (int)View.Manuals;
            manualFilter.Visibility = showManuals ? Visibility.Visible : Visibility.Collapsed;
            var artworkVisibility = showManuals || IsStorage ? Visibility.Collapsed : Visibility.Visible;
            Get<WrapPanel>("IssueButtons").Visibility = artworkVisibility;
            UpdateReviewSummaryVisibility(ActualWidth);
            Get<WrapPanel>("ArtworkSelectors").Visibility = artworkVisibility;
            Get<Button>("CompareMetadata").Visibility = Get<Button>("ReviewGame").Visibility = Get<Button>("QueueGame").Visibility =
                Get<CheckBox>("TagGame").Visibility = artworkVisibility;
            UpdateInspectorControls();
            UpdateStorageControls();
        }

        private void UpdateInspectorControls()
        {
            var manual = ShowingManual;
            noManualExpected.Visibility = manual ? Visibility.Visible : Visibility.Collapsed;
            size.Visibility = manual ? Visibility.Collapsed : Visibility.Visible;
            Get<Border>("ArtworkActions").Visibility = manual || IsStorage ? Visibility.Collapsed : Visibility.Visible;
            if (manual || IsStorage)
            {
                ClearMediaTools();
                Get<Border>("ProviderBar").Visibility = Get<Border>("CandidateBar").Visibility = Visibility.Collapsed;
            }
            if (!manual)
            {
                manualReferences.GameContext = null;
                SetManualFeedback("");
            }
        }

        private bool MatchesManualFilter(AuditGame game)
        {
            switch ((ManualFilter)manualFilter.SelectedIndex)
            {
                case ManualFilter.Missing: return game.Manuals == ManualAvailability.Missing && !game.NoManualExpected;
                case ManualFilter.WebOnly: return game.Manuals.HasFlag(ManualAvailability.Web) && !game.Manuals.HasFlag(ManualAvailability.Local);
                case ManualFilter.Local: return game.Manuals.HasFlag(ManualAvailability.Local);
                case ManualFilter.Broken: return game.Manuals.HasFlag(ManualAvailability.Broken);
                case ManualFilter.Excluded: return game.NoManualExpected;
                default: return true;
            }
        }

        private void ShowManualInspector(AuditGame selected, TextBlock summary)
        {
            var game = selected == null ? null : api.Database.Games[selected.Id];
            noManualExpected.IsEnabled = game != null;
            noManualExpected.IsChecked = selected?.NoManualExpected == true;
            summary.Text = selected?.ManualLabel ?? "";
            if (game == null)
            {
                manualReferences.GameContext = null;
                ShowPreviewHint("Select a game to review its manuals.");
                return;
            }
            if (manualReferences.GameContext?.Id != game.Id)
            {
                manualReferences.GameContext = game;
                manualInspector.ScrollToHome();
            }
            ShowPreview(manualInspector);
        }

        private void ChangeManualExpectation()
        {
            var game = Selected;
            if (game == null) return;
            var excluded = noManualExpected.IsChecked == true;
            var index = list.SelectedIndex;
            try
            {
                if (reviews.SetNoManualExpected(game.Id, excluded))
                {
                    game.NoManualExpected = excluded;
                    ApplyFilters(index);
                    SetManualFeedback(excluded
                        ? $"“{game.Name}” marked No manual expected."
                        : $"Manual expected for “{game.Name}”.");
                    return;
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                LogManager.GetLogger().Error(error, "Could not save a manual review state.");
            }
            noManualExpected.IsChecked = game.NoManualExpected;
            SetManualFeedback($"Couldn’t save the manual review state for “{game.Name}”.");
        }

        private void SetManualFeedback(string message)
        {
            Get<Border>("ManualFeedbackBar").Visibility = message.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            var feedback = Get<TextBlock>("ManualFeedback");
            feedback.Text = message;
            if (message.Length > 0)
                UIElementAutomationPeer.CreatePeerForElement(feedback)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }
}
