using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using DiscVault.Core.Catalog;
using DiscVault.Core.Identification;
using DiscVault.Core.OpticalDisc;

namespace DiscVault;

public partial class MainWindow : Window
{
    private static readonly HttpClient IdentificationHttpClient = new();
    private const string DiscogsCredentialReference = "DiscVault:Discogs:PersonalAccessToken";
    private const string TmdbCredentialReference = "DiscVault:TMDB:ApiKey";
    private readonly JsonCatalogStore _catalogStore = new();
    private string? _currentDiscId;
    private string? _currentBarcode;
    private string _currentMediaType = "Audio CD";
    private IReadOnlyList<OpticalDrive> _drives = Array.Empty<OpticalDrive>();

    public MainWindow()
    {
        InitializeComponent();
        RefreshDrives();
        Loaded += async (_, _) =>
        {
            await RefreshCatalogAsync();
            DiscogsCredentialStatusText.Text = WindowsCredentialStore.Read(DiscogsCredentialReference) is null
                ? "Discogs is not configured; MusicBrainz will still work."
                : "Discogs token is saved securely in Windows Credential Manager.";
            TmdbCredentialStatusText.Text = WindowsCredentialStore.Read(TmdbCredentialReference) is null
                ? "TMDB is not configured; DVD titles can still be entered manually."
                : "TMDB API key is saved securely in Windows Credential Manager.";
        };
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
            _currentMediaType = "Audio CD";
            var discId = MusicBrainzDiscId.Create(tracks);
            _currentDiscId = discId;
            _currentBarcode = string.IsNullOrWhiteSpace(BarcodeTextBox.Text) ? null : BarcodeTextBox.Text.Trim();
            CandidateComboBox.ItemsSource = null;
            ConfirmCandidateButton.IsEnabled = false;
            TrackDetailsText.Text = string.Join(Environment.NewLine, lines)
                + Environment.NewLine + Environment.NewLine + $"MusicBrainz Disc ID: {discId}";
            ScanStatusText.Text = $"Read {tracks.Count} track(s): {audioCount} audio, {dataCount} data. Looking up the disc...";

            IdentificationResultsText.Text = "Querying MusicBrainz using the CD table of contents...";
            try
            {
                var input = new DiscIdentificationInput
                {
                    MediaType = DiscMediaType.AudioCd,
                    DiscId = discId,
                    Barcode = _currentBarcode,
                    TrackDurationsSeconds = tracks.Where(track => !track.IsDataTrack)
                        .Select(track => (int)Math.Round(track.Duration.TotalSeconds)).ToArray()
                };
                var settings = new IdentificationProviderSettings
                {
                    Id = "musicbrainz-default", Type = IdentificationProviderType.MusicBrainz,
                    Name = "MusicBrainz", Enabled = true
                };
                var provider = new MusicBrainzProvider(IdentificationHttpClient);
                var configuredProviders = new List<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)>
                {
                    (provider, settings)
                };
                if (!string.IsNullOrWhiteSpace(_currentBarcode) &&
                    WindowsCredentialStore.Read(DiscogsCredentialReference) is not null)
                {
                    var discogsProvider = new DiscogsBarcodeProvider(IdentificationHttpClient,
                        (reference, _) => Task.FromResult(WindowsCredentialStore.Read(reference)));
                    var discogsSettings = new IdentificationProviderSettings
                    {
                        Id = "discogs-default", Type = IdentificationProviderType.Discogs,
                        Name = "Discogs", Enabled = true, CredentialReference = DiscogsCredentialReference
                    };
                    configuredProviders.Add((discogsProvider, discogsSettings));
                }
                var report = await new DiscIdentificationCoordinator(configuredProviders).IdentifyAsync(input);
                CandidateComboBox.ItemsSource = report.Candidates;
                CandidateComboBox.SelectedIndex = report.Candidates.Count > 0 ? 0 : -1;
                ConfirmCandidateButton.IsEnabled = report.Candidates.Count > 0;
                if (report.Candidates.Count == 0)
                    IdentificationResultsText.Text = "MusicBrainz returned no release matches. No catalog entry was created.";
                else
                    IdentificationResultsText.Text = string.Join(Environment.NewLine + Environment.NewLine,
                        report.Candidates.Select(candidate =>
                            $"{candidate.Title}{(candidate.ArtistOrDirector is null ? "" : $" — {candidate.ArtistOrDirector}")}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.ResultUri}"));
                if (report.Failures.Count > 0)
                    IdentificationResultsText.Text += Environment.NewLine + Environment.NewLine +
                        string.Join(Environment.NewLine, report.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                ScanStatusText.Text = $"Read {tracks.Count} track(s); found {report.Candidates.Count} candidate release(s) from {configuredProviders.Count} provider(s).";
            }
            catch (Exception lookupError)
            {
                CandidateComboBox.ItemsSource = null;
                ConfirmCandidateButton.IsEnabled = false;
                IdentificationResultsText.Text = $"MusicBrainz lookup failed: {lookupError.Message}";
                ScanStatusText.Text = "The disc was read successfully, but online identification failed.";
            }
        }
        catch (Exception ex)
        {
            WriteScanError(selectedDrive.Name, ex);
            try
            {
                var dvd = await Task.Run(() => WindowsOpticalDrive.ReadDvdMetadata(selectedDrive.Name));
            if (dvd is not null)
            {
                _currentDiscId = null;
                _currentMediaType = dvd.HasVideoTs ? "DVD" : "Optical data disc";
                _currentBarcode = string.IsNullOrWhiteSpace(BarcodeTextBox.Text) ? null : BarcodeTextBox.Text.Trim();
                CandidateComboBox.ItemsSource = null;
                ConfirmCandidateButton.IsEnabled = false;
                TrackDetailsText.Text = $"DVD / optical data disc detected{Environment.NewLine}" +
                    $"Volume label: {dvd.VolumeLabel ?? "(not available)"}{Environment.NewLine}" +
                    $"DVD-Video structure: {(dvd.HasVideoTs ? "VIDEO_TS found" : "not found")}{Environment.NewLine}" +
                    $"IFO files: {dvd.IfoFiles.Count}{Environment.NewLine}" +
                    $"VOB files: {dvd.VobFileCount}{Environment.NewLine}" +
                    $"Video data: {dvd.TotalVideoBytes / (1024d * 1024d):N1} MiB";
                IdentificationResultsText.Text = dvd.HasVideoTs
                    ? "DVD-Video disc recognized. Enter the movie title to search TMDB, or add it manually."
                    : "Optical data disc recognized. It does not contain a standard DVD-Video folder.";
                ScanStatusText.Text = "CD TOC not available; mounted DVD/data-disc filesystem was read instead.";

                if (dvd.HasVideoTs && !string.IsNullOrWhiteSpace(ManualTitleTextBox.Text) &&
                    WindowsCredentialStore.Read(TmdbCredentialReference) is not null)
                {
                    try
                    {
                        var movieInput = new DiscIdentificationInput
                        {
                            MediaType = DiscMediaType.DvdVideo,
                            Barcode = _currentBarcode,
                            VolumeLabel = dvd.VolumeLabel,
                            UserEnteredTitle = ManualTitleTextBox.Text.Trim()
                        };
                        var tmdb = new TmdbMovieProvider(IdentificationHttpClient,
                            (reference, _) => Task.FromResult(WindowsCredentialStore.Read(reference)));
                        var tmdbSettings = new IdentificationProviderSettings
                        {
                            Id = "tmdb-default", Type = IdentificationProviderType.Tmdb,
                            Name = "TMDB", Enabled = true, CredentialReference = TmdbCredentialReference
                        };
                        var movieReport = await new DiscIdentificationCoordinator([(tmdb, tmdbSettings)])
                            .IdentifyAsync(movieInput);
                        CandidateComboBox.ItemsSource = movieReport.Candidates;
                        CandidateComboBox.SelectedIndex = movieReport.Candidates.Count > 0 ? 0 : -1;
                        ConfirmCandidateButton.IsEnabled = movieReport.Candidates.Count > 0;
                        IdentificationResultsText.Text = movieReport.Candidates.Count == 0
                            ? "TMDB returned no movie matches. Use the entered title to add the disc manually."
                            : string.Join(Environment.NewLine + Environment.NewLine, movieReport.Candidates.Select(candidate =>
                                $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.ResultUri}"));
                    }
                    catch (Exception lookupError)
                    {
                        IdentificationResultsText.Text = $"TMDB lookup failed: {lookupError.Message}. You can still add the entered title manually.";
                    }
                }
            }
            else
            {
                TrackDetailsText.Text = "No readable CD TOC or mounted DVD filesystem was found.";
                ScanStatusText.Text = ex.Message;
            }
            }
            catch (Exception fallbackError)
            {
                WriteScanError(selectedDrive.Name, fallbackError);
                TrackDetailsText.Text = "Disc scanning failed. Diagnostic details were saved to the DiscVault log.";
                IdentificationResultsText.Text = fallbackError.Message;
                ScanStatusText.Text = $"Scan failed: {fallbackError.Message}";
            }
        }
        finally
        {
            RefreshDrivesButton.IsEnabled = true;
            var scanResultStatus = ScanStatusText.Text;
            try
            {
                RefreshDrives();
                ScanStatusText.Text = scanResultStatus;
            }
            catch (Exception refreshError)
            {
                WriteScanError(selectedDrive.Name, refreshError);
                ScanStatusText.Text = $"Scan finished, but drive refresh failed: {refreshError.Message}";
            }
        }
    }

    private static void WriteScanError(string driveName, Exception exception)
    {
        try
        {
            var logDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DiscVault", "Logs");
            Directory.CreateDirectory(logDirectory);
            var logPath = Path.Combine(logDirectory, "scan-errors.log");
            File.AppendAllText(logPath,
                $"[{DateTimeOffset.Now:O}] Drive: {driveName}{Environment.NewLine}{exception}{Environment.NewLine}{new string('-', 72)}{Environment.NewLine}");
        }
        catch
        {
            // Diagnostics must never cause the application to fail.
        }
    }

    private void CandidateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => ConfirmCandidateButton.IsEnabled = CandidateComboBox.SelectedItem is DiscIdentificationCandidate;

    private void SaveDiscogsTokenButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsCredentialStore.Save(DiscogsCredentialReference, DiscogsTokenPasswordBox.Password);
            DiscogsTokenPasswordBox.Clear();
            DiscogsCredentialStatusText.Text = "Discogs token saved securely in Windows Credential Manager.";
        }
        catch (Exception ex)
        {
            DiscogsCredentialStatusText.Text = $"Could not save Discogs token: {ex.Message}";
        }
    }

    private void SaveTmdbApiKeyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsCredentialStore.Save(TmdbCredentialReference, TmdbApiKeyPasswordBox.Password);
            TmdbApiKeyPasswordBox.Clear();
            TmdbCredentialStatusText.Text = "TMDB API key saved securely in Windows Credential Manager.";
        }
        catch (Exception ex)
        {
            TmdbCredentialStatusText.Text = $"Could not save TMDB API key: {ex.Message}";
        }
    }

    private void AddManualTitleButton_Click(object sender, RoutedEventArgs e)
    {
        var title = ManualTitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(title))
        {
            IdentificationResultsText.Text = "Enter a title first, then select Use entered title.";
            return;
        }
        var manualCandidate = new DiscIdentificationCandidate
        {
            ProviderId = "manual", ProviderName = "User entered", ExternalId = title,
            Title = title, Confidence = 100, Detail = "Title supplied and confirmed by the user"
        };
        CandidateComboBox.ItemsSource = new[] { manualCandidate };
        CandidateComboBox.SelectedIndex = 0;
        IdentificationResultsText.Text = $"Manual title ready to add: {title}";
    }

    private async void ConfirmCandidateButton_Click(object sender, RoutedEventArgs e)
    {
        if (CandidateComboBox.SelectedItem is not DiscIdentificationCandidate candidate)
            return;
        try
        {
            await _catalogStore.AddAsync(new CatalogEntry
            {
                Title = candidate.Title,
                ArtistOrDirector = candidate.ArtistOrDirector,
                Year = candidate.Year,
                MediaType = _currentMediaType,
                DiscId = _currentDiscId,
                Barcode = _currentBarcode,
                IdentificationProvider = candidate.ProviderName
            });
            await RefreshCatalogAsync();
            ScanStatusText.Text = $"Added \"{candidate.Title}\" to your catalog as a physical copy.";
        }
        catch (Exception ex)
        {
            ScanStatusText.Text = $"Could not save the catalog entry: {ex.Message}";
        }
    }

    private async Task RefreshCatalogAsync()
    {
        var entries = await _catalogStore.LoadAsync();
        MusicCdCountText.Text = entries.Count(entry => entry.MediaType == "Audio CD").ToString();
        DvdCountText.Text = entries.Count(entry => entry.MediaType == "DVD").ToString();
        DuplicateCountText.Text = entries.Where(entry => !string.IsNullOrWhiteSpace(entry.DiscId))
            .GroupBy(entry => entry.DiscId).Sum(group => Math.Max(0, group.Count() - 1)).ToString();
        CatalogItemsText.Text = entries.Count == 0
            ? "Your catalog is empty. Scan a disc and confirm a match to add a physical copy."
            : string.Join(Environment.NewLine, entries.OrderByDescending(entry => entry.AddedAtUtc).Take(6)
                .Select(entry => $"{entry.Title}{(entry.ArtistOrDirector is null ? "" : $" — {entry.ArtistOrDirector}")}"));
    }

    private sealed record OpticalDrive(string Name, bool HasMedia)
    {
        public string DisplayName => HasMedia ? $"{Name} — media inserted" : $"{Name} — empty";
    }
}
