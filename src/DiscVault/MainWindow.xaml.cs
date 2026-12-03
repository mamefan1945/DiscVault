using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace DiscVault;

public partial class MainWindow : Window
{
    private IReadOnlyList<OpticalDrive> _drives = Array.Empty<OpticalDrive>();

    public MainWindow()
    {
        InitializeComponent();
        RefreshDrives();
    }

    private void RefreshDrivesButton_Click(object sender, RoutedEventArgs e) => RefreshDrives();

    private void RefreshDrives()
    {
        var previousName = (DriveComboBox.SelectedItem as OpticalDrive)?.Name;

        _drives = DriveInfo.GetDrives()
            .Where(drive => drive.DriveType == DriveType.CDRom)
            .Select(drive =>
            {
                var ready = false;
                try { ready = drive.IsReady; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }

                return new OpticalDrive(drive.Name, ready);
            })
            .OrderBy(drive => drive.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        DriveComboBox.ItemsSource = _drives;
        DriveComboBox.SelectedItem = _drives.FirstOrDefault(drive => drive.Name == previousName)
                                     ?? _drives.FirstOrDefault(drive => drive.HasMedia);

        if (_drives.Count == 0)
        {
            DriveStatusText.Text = "No optical drives detected. Connect a CD/DVD drive and refresh.";
            ScanStatusText.Text = "No optical drive is currently available.";
        }
        else
        {
            var readyCount = _drives.Count(drive => drive.HasMedia);
            DriveStatusText.Text = $"{_drives.Count} optical drive(s) detected; {readyCount} with media inserted.";
        }

        UpdateScanAvailability();
    }

    private void DriveComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateScanAvailability();

    private void UpdateScanAvailability()
    {
        var selectedDrive = DriveComboBox.SelectedItem as OpticalDrive;
        ScanButton.IsEnabled = selectedDrive?.HasMedia == true;

        if (selectedDrive is null)
            ScanStatusText.Text = "Select a drive containing a disc.";
        else if (!selectedDrive.HasMedia)
            ScanStatusText.Text = $"{selectedDrive.Name} is ready, but no readable disc is detected.";
        else
            ScanStatusText.Text = $"{selectedDrive.Name} has media inserted. Disc reading and identification are the next implementation step.";
    }

    private void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        var selectedDrive = DriveComboBox.SelectedItem as OpticalDrive;
        if (selectedDrive?.HasMedia != true)
        {
            UpdateScanAvailability();
            return;
        }

        MessageBox.Show(
            $"DiscVault detected media in {selectedDrive.Name}, but optical-disc reading and identification are not implemented in this preview yet.",
            "Disc detected",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private sealed record OpticalDrive(string Name, bool HasMedia)
    {
        public string DisplayName => HasMedia ? $"{Name} — media inserted" : $"{Name} — empty";
    }
}