using System.ComponentModel;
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
                var hasMedia = false;
                try { hasMedia = WindowsOpticalDrive.HasMedia(drive.Name); }
                catch (Win32Exception) { }
                catch (IOException) { }
                return new OpticalDrive(drive.Name, hasMedia);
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
            ScanStatusText.Text = $"{selectedDrive.Name} is empty or Windows cannot access its media.";
        else
            ScanStatusText.Text = $"{selectedDrive.Name} reports media inserted. Select Scan to read its CD table of contents.";
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveComboBox.SelectedItem is not OpticalDrive selectedDrive)
            return;

        ScanButton.IsEnabled = false;
        RefreshDrivesButton.IsEnabled = false;
        TrackDetailsText.Text = "Reading disc table of contents...";
        ScanStatusText.Text = $"Reading {selectedDrive.Name}...";
        try
        {
            var tracks = await Task.Run(() => WindowsOpticalDrive.ReadCdToc(selectedDrive.Name));
            var audioCount = tracks.Count(track => !track.IsDataTrack);
            var dataCount = tracks.Count(track => track.IsDataTrack);
            var lines = tracks.Select(track =>
                $"Track {track.Number:00}  {(int)track.Start.TotalMinutes:00}:{track.Start.Seconds:00}  {(int)track.Duration.TotalMinutes:00}:{track.Duration.Seconds:00}  {(track.IsDataTrack ? "Data" : "Audio")}");
            TrackDetailsText.Text = string.Join(Environment.NewLine, lines);
            ScanStatusText.Text = $"Read {tracks.Count} track(s): {audioCount} audio, {dataCount} data. Album identification is not yet connected.";
        }
        catch (Exception ex) when (ex is Win32Exception or IOException)
        {
            TrackDetailsText.Text = "No CD track list was returned.";
            ScanStatusText.Text = ex.Message;
        }
        finally
        {
            RefreshDrivesButton.IsEnabled = true;
            RefreshDrives();
        }
    }

    private sealed record OpticalDrive(string Name, bool HasMedia)
    {
        public string DisplayName => HasMedia ? $"{Name} — media inserted" : $"{Name} — empty";
    }
}
