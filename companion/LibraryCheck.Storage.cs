using Playnite.SDK;
using Playnite.SDK.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace ReliquaryCobblestone
{
    internal sealed partial class LibraryCheck
    {
        private const string AllDrives = "All drives";
        private DriveSpace[] driveSpace = Array.Empty<DriveSpace>();
        private int storageRevision;
        private bool updatingDriveChoices;

        private bool IsStorage => view.SelectedIndex == (int)View.Storage;
        private ComboBox StorageDrive => Get<ComboBox>("StorageDrive");
        private CheckBox UnknownSizeOnly => Get<CheckBox>("StorageUnknown");
        private string SelectedDrive => StorageDrive.SelectedItem as string ?? AllDrives;

        public void ShowStorage() => view.SelectedIndex = (int)View.Storage;

        private void ConnectStorageTools()
        {
            StorageDrive.ItemsSource = new[] { AllDrives };
            StorageDrive.SelectedIndex = 0;
            StorageDrive.SelectionChanged += (_, __) =>
            {
                if (IsStorage && !updatingDriveChoices) ApplyFilters();
            };
            UnknownSizeOnly.Click += (_, __) => ApplyFilters();
            Get<Button>("StorageUninstall").Click += (_, __) => UninstallSelected();
        }

        private void UpdateStorageControls()
        {
            StorageDrive.Visibility = UnknownSizeOnly.Visibility = Get<Button>("StorageUninstall").Visibility =
                IsStorage ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("StorageFeedback").Text = "";
            if (IsStorage)
            {
                UpdateDriveChoices();
                if (open) RefreshStorageDrives();
            }
            else storageRevision++;
        }

        private IEnumerable<AuditGame> FilterStorage(IEnumerable<AuditGame> matching)
        {
            var drive = SelectedDrive;
            var onlyUnknown = UnknownSizeOnly.IsChecked == true;
            return matching.Where(game => (drive == AllDrives || game.Drive == drive) && (!onlyUnknown || !game.Size.HasValue));
        }

        private void UpdateDriveChoices()
        {
            var previous = SelectedDrive;
            var choices = DriveNames();
            updatingDriveChoices = true;
            try
            {
                StorageDrive.ItemsSource = new[] { AllDrives }.Concat(choices).ToArray();
                StorageDrive.SelectedItem = choices.Contains(previous) ? previous : AllDrives;
            }
            finally { updatingDriveChoices = false; }
        }

        private string[] DriveNames() => driveSpace.Select(drive => drive.Name)
            .Concat(results.Where(game => game.Installed).Select(game => game.Drive))
            .Distinct().OrderBy(name => name, StringComparer.Ordinal).ToArray();

        private async void RefreshStorageDrives()
        {
            var revision = ++storageRevision;
            var capacity = await Task.Run(ReadDriveSpace);
            if (!open || !IsStorage || revision != storageRevision) return;
            driveSpace = capacity;
            if (scan == null)
            {
                UpdateDriveChoices();
                ApplyFilters();
            }
        }

        private static DriveSpace[] ReadDriveSpace()
        {
            var drives = new List<DriveSpace>();
            try
            {
                foreach (var drive in DriveInfo.GetDrives())
                {
                    try
                    {
                        var type = drive.DriveType;
                        if ((type == DriveType.Fixed || type == DriveType.Removable) && drive.IsReady)
                            drives.Add(new DriveSpace(drive.Name.TrimEnd('\\', '/'), drive.TotalSize, drive.TotalFreeSpace));
                    }
                    catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                                  error is System.Security.SecurityException)
                    {
                        // A removable or restricted drive can become unavailable while queried.
                    }
                }
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                                          error is System.Security.SecurityException)
            {
                LogManager.GetLogger().Warn("Library Check could not enumerate local drives.");
            }
            return drives.ToArray();
        }

        private void UpdateStorageSummary(IReadOnlyCollection<AuditGame> rows)
        {
            var unknown = rows.Count(game => !game.Size.HasValue);
            Get<HeaderedContentControl>("StorageTotal").Content = unknown == rows.Count && unknown > 0 ? "Unknown" :
                AuditGame.FormatSize(rows.Sum(game => (decimal)(game.Size ?? 0)));
            Get<HeaderedContentControl>("StorageCount").Content = rows.Count.ToString("N0");
            Get<HeaderedContentControl>("StorageUnknownCount").Content = unknown.ToString("N0");
            var byDrive = rows.ToLookup(game => game.Drive);
            var selected = SelectedDrive;
            var shownDrives = DriveNames().Where(name => selected == AllDrives || name == selected).ToArray();
            Get<ItemsControl>("StorageVolumes").ItemsSource = shownDrives.Select(name =>
                new StorageDriveRow(name, byDrive[name], driveSpace.FirstOrDefault(drive => drive.Name == name))).ToArray();
            Get<TextBlock>("StorageEmpty").Visibility = shownDrives.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ShowStorageInspector(AuditGame selected, TextBlock summary)
        {
            var game = selected == null ? null : api.Database.Games[selected.Id];
            Get<Button>("StorageUninstall").IsEnabled = CanUninstall(game);
            summary.Text = selected == null ? "Select an installed game to inspect it." :
                $"{selected.Drive} · {selected.ReportedSize} reported · {selected.Library}";
            Get<TextBlock>("StorageFeedback").Text = "";
            ShowPreview(Get<ScrollViewer>("StorageInspector"));
        }

        private void ScheduleStorageActionUpdate()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (open && IsStorage) Get<Button>("StorageUninstall").IsEnabled =
                    Selected != null && CanUninstall(api.Database.Games[Selected.Id]);
            }));
        }

        private static bool CanUninstall(Game game) => game != null && game.IsInstalled && !game.Hidden &&
            !game.IsRunning && !game.IsLaunching && !game.IsInstalling && !game.IsUninstalling;

        private void UninstallSelected()
        {
            if (!IsStorage || Selected == null) return;
            var id = Selected.Id;
            var game = api.Database.Games[id];
            if (!CanUninstall(game))
            {
                Get<TextBlock>("StorageFeedback").Text = "This game is no longer ready to uninstall.";
                return;
            }
            var confirmed = api.Dialogs.ShowMessage($"Uninstall “{game.Name}” through Playnite?", "Uninstall game",
                MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (confirmed != MessageBoxResult.Yes || !open || !IsStorage || Selected?.Id != id) return;
            if (!CanUninstall(api.Database.Games[id]))
            {
                Get<TextBlock>("StorageFeedback").Text = "This game is no longer ready to uninstall.";
                return;
            }
            try
            {
                api.UninstallGame(id);
                Get<TextBlock>("StorageFeedback").Text = "Uninstall requested in Playnite.";
            }
            catch (Exception error)
            {
                LogManager.GetLogger().Error(error, "Could not request a Playnite uninstall from Library Check.");
                Get<TextBlock>("StorageFeedback").Text = "Playnite could not start the uninstall.";
            }
        }

        private sealed class DriveSpace
        {
            public string Name { get; }
            public long Capacity { get; }
            public long Free { get; }

            public DriveSpace(string name, long capacity, long free)
            {
                Name = name;
                Capacity = capacity;
                Free = free;
            }
        }

        private sealed class StorageDriveRow
        {
            public string Name { get; }
            public string GameSizes { get; }
            public string CapacityText { get; }
            public bool HasCapacity { get; }
            public Visibility MeterVisibility => HasCapacity ? Visibility.Visible : Visibility.Collapsed;
            public double UsedPercent { get; }

            public StorageDriveRow(string name, IEnumerable<AuditGame> games, DriveSpace drive)
            {
                Name = name == "Unknown" ? "Unknown drive" : name;
                var rows = games.ToArray();
                var unknown = rows.Count(game => !game.Size.HasValue);
                var sizes = unknown == rows.Length && unknown > 0 ? " · Unknown size" :
                    rows.Length == 0 ? "" : $" · {AuditGame.FormatSize(rows.Sum(game => (decimal)(game.Size ?? 0)))} reported";
                GameSizes = $"{rows.Length:N0} shown{sizes}" + (unknown == 0 || unknown == rows.Length ? "" : $" · {unknown:N0} without size");
                HasCapacity = drive != null && drive.Capacity > 0 && drive.Free >= 0 && drive.Free <= drive.Capacity;
                CapacityText = HasCapacity ? $"{AuditGame.FormatSize(drive.Free)} free of {AuditGame.FormatSize(drive.Capacity)}" : "Drive capacity unavailable";
                UsedPercent = HasCapacity ? 100.0 * (drive.Capacity - drive.Free) / drive.Capacity : 0;
            }
        }
    }
}
