using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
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
    private string? _currentDiscDriveName;
    private bool _isScanning;
    private string? _mciAlias;
    private string? _dvdVolumeLabel;
    private IReadOnlyList<int> _currentTrackDurationsSeconds = Array.Empty<int>();
    private readonly DispatcherTimer _driveMonitor = new() { Interval = TimeSpan.FromSeconds(2) };
    private IReadOnlyList<OpticalDrive> _drives = Array.Empty<OpticalDrive>();

    public MainWindow()
    {
        InitializeComponent();
        RefreshDrives();
        _driveMonitor.Tick += (_, _) => { if (!_isScanning) RefreshDrives(); };
        Loaded += async (_, _) =>
        {
            await RefreshCatalogAsync();
            _driveMonitor.Start();
        };
        Closed += (_, _) => _driveMonitor.Stop();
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
        var selected = DriveComboBox.SelectedItem as OpticalDrive;
        EjectButton.IsEnabled = selected is not null && selected.HasMedia;
        LoadTrayButton.IsEnabled = selected is not null && !selected.HasMedia;
        PlayButton.IsEnabled = selected?.HasMedia == true && _currentMediaType == "Audio CD";
        PauseButton.IsEnabled = PlayButton.IsEnabled;
        StopButton.IsEnabled = PlayButton.IsEnabled;
        if (_currentDiscDriveName is not null &&
            string.Equals(_currentDiscDriveName, selected?.Name, StringComparison.OrdinalIgnoreCase) &&
            selected?.HasMedia != true)
        {
            ClearCurrentDisc();
            ScanStatusText.Text = (selected?.Name ?? "The selected drive") + " is empty. Previous disc data cleared.";
        }
    }

    private void ClearCurrentDisc()
    {
        _currentDiscId = null;
        _currentBarcode = null;
        _currentMediaType = "Audio CD";
        _currentDiscDriveName = null;
        BarcodeTextBox.Clear();
        ManualTitleTextBox.Clear();
        TrackDetailsText.Text = "No disc inserted. Insert a disc and select Scan to read its contents.";
        IdentificationResultsText.Text = "No identification has been attempted.";
        CandidateComboBox.ItemsSource = null;
        CandidateComboBox.SelectedIndex = -1;
        ConfirmCandidateButton.IsEnabled = false;
        IdentifyButton.IsEnabled = false;
        _currentTrackDurationsSeconds = Array.Empty<int>();
        EditTitleTextBox.Clear();
        EditArtistTextBox.Clear();
        EditYearTextBox.Clear();
        _dvdVolumeLabel = null;
        CloseAudioPlayback();
    }

    private void DriveComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => UpdateScanAvailability();

    private void UpdateScanAvailability()
    {
        var selectedDrive = DriveComboBox.SelectedItem as OpticalDrive;
        ScanButton.IsEnabled = selectedDrive?.HasMedia == true && !_isScanning;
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

        _isScanning = true;
        _currentDiscDriveName = selectedDrive.Name;
        // A new scan starts a new disc session. Never leave the previous
        // disc's TOC, ID, or lookup candidates visible if this read fails.
        _currentDiscId = null;
        _currentBarcode = null;
        _currentMediaType = "Audio CD";
        CandidateComboBox.ItemsSource = null;
        CandidateComboBox.SelectedIndex = -1;
        ConfirmCandidateButton.IsEnabled = false;
        IdentificationResultsText.Text = "Identification has not been attempted for this disc.";
        TrackDetailsText.Text = "Reading disc table of contents...";
        ScanButton.IsEnabled = false;
        RefreshDrivesButton.IsEnabled = false;
        ScanStatusText.Text = $"Reading {selectedDrive.Name}...";
        try
        {
            // A mounted DVD-Video filesystem is authoritative. Some DVD drives
            // return a syntactically valid one-track data TOC, which must not be
            // mistaken for an audio CD or sent to MusicBrainz.
            var mountedDvd = await Task.Run(() => WindowsOpticalDrive.ReadDvdMetadata(selectedDrive.Name));
            if (mountedDvd?.HasVideoTs == true)
            {
                _currentDiscId = null;
                _currentMediaType = "DVD";
                _dvdVolumeLabel = mountedDvd.VolumeLabel;
                IdentifyButton.IsEnabled = true;
                _currentBarcode = string.IsNullOrWhiteSpace(BarcodeTextBox.Text) ? null : BarcodeTextBox.Text.Trim();
                CandidateComboBox.ItemsSource = null;
                CandidateComboBox.SelectedIndex = -1;
                ConfirmCandidateButton.IsEnabled = false;
                var ifoList = mountedDvd.IfoFiles.Count == 0
                    ? "(none found)"
                    : string.Join(", ", mountedDvd.IfoFiles.OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
                TrackDetailsText.Text = $"DVD-Video disc detected{Environment.NewLine}" +
                    $"Volume label: {mountedDvd.VolumeLabel ?? "(not available)"}{Environment.NewLine}" +
                    $"DVD-Video structure: VIDEO_TS found{Environment.NewLine}" +
                    $"IFO files: {mountedDvd.IfoFiles.Count} — {ifoList}{Environment.NewLine}" +
                    $"VOB files: {mountedDvd.VobFileCount}{Environment.NewLine}" +
                    $"Video data: {mountedDvd.TotalVideoBytes / (1024d * 1024d):N1} MiB";
                IdentificationResultsText.Text = "DVD-Video detected. Enter the movie title for a TMDB lookup, or add it manually. Audio-CD track identification is not applicable.";
                ScanStatusText.Text = "DVD filesystem read successfully; skipped CD TOC identification.";

                {
                    var movieInput = new DiscIdentificationInput
                    {
                        MediaType = DiscMediaType.DvdVideo,
                        Barcode = _currentBarcode,
                        VolumeLabel = mountedDvd.VolumeLabel,
                        UserEnteredTitle = ManualTitleTextBox.Text.Trim()
                    };
                    var dvdProviders = new List<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)>();
                    var localProvider = new LocalDiscMetadataProvider();
                    dvdProviders.Add((localProvider, new IdentificationProviderSettings
                    {
                        Id = "local-disc-default", Type = IdentificationProviderType.LocalDiscMetadata,
                        Name = "Local disc metadata", Enabled = true
                    }));
                    if (!string.IsNullOrWhiteSpace(movieInput.UserEnteredTitle) &&
                        WindowsCredentialStore.Read(TmdbCredentialReference) is not null)
                    {
                        var tmdb = new TmdbMovieProvider(IdentificationHttpClient,
                            (reference, _) => Task.FromResult(WindowsCredentialStore.Read(reference)));
                        dvdProviders.Add((tmdb, new IdentificationProviderSettings
                        {
                            Id = "tmdb-default", Type = IdentificationProviderType.Tmdb,
                            Name = "TMDB", Enabled = true, CredentialReference = TmdbCredentialReference
                        }));
                    }
                    var movieReport = await new DiscIdentificationCoordinator(dvdProviders).IdentifyAsync(movieInput);
                    CandidateComboBox.ItemsSource = movieReport.Candidates;
                    CandidateComboBox.SelectedIndex = movieReport.Candidates.Count > 0 ? 0 : -1;
                    ConfirmCandidateButton.IsEnabled = movieReport.Candidates.Count > 0;
                    IdentificationResultsText.Text = movieReport.Candidates.Count == 0
                        ? "No local title or TMDB match was found. Enter a title and configure TMDB, or add it manually."
                        : string.Join(Environment.NewLine + Environment.NewLine, movieReport.Candidates.Select(candidate =>
                            $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.Detail ?? candidate.ResultUri?.ToString() ?? candidate.ProviderName}"));
                    if (movieReport.Failures.Count > 0)
                        IdentificationResultsText.Text += Environment.NewLine + string.Join(Environment.NewLine,
                            movieReport.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                }
                return;
            }                return;
            }

            var tracks = await Task.Run(() => WindowsOpticalDrive.ReadCdToc(selectedDrive.Name));
            var audioCount = tracks.Count(track => !track.IsDataTrack);
            var dataCount = tracks.Count(track => track.IsDataTrack);
            var lines = tracks.Select(track =>
                $"Track {track.Number:00}  {(int)track.Start.TotalMinutes:00}:{track.Start.Seconds:00}  {(int)track.Duration.TotalMinutes:00}:{track.Duration.Seconds:00}  {(track.IsDataTrack ? "Data" : "Audio")}");
            _currentMediaType = "Audio CD";
            _currentTrackDurationsSeconds = tracks.Where(track => !track.IsDataTrack)
                .Select(track => (int)Math.Round(track.Duration.TotalSeconds)).ToArray();
            IdentifyButton.IsEnabled = true;
            PlayButton.IsEnabled = PauseButton.IsEnabled = StopButton.IsEnabled = true;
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

                if (dvd.HasVideoTs)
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
                        var dvdProviders = new List<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)>();
                        var localProvider = new LocalDiscMetadataProvider();
                        dvdProviders.Add((localProvider, new IdentificationProviderSettings
                        {
                            Id = "local-disc-default", Type = IdentificationProviderType.LocalDiscMetadata,
                            Name = "Local disc metadata", Enabled = true
                        }));
                        if (!string.IsNullOrWhiteSpace(movieInput.UserEnteredTitle) &&
                            WindowsCredentialStore.Read(TmdbCredentialReference) is not null)
                        {
                            var tmdb = new TmdbMovieProvider(IdentificationHttpClient,
                                (reference, _) => Task.FromResult(WindowsCredentialStore.Read(reference)));
                            dvdProviders.Add((tmdb, new IdentificationProviderSettings
                            {
                                Id = "tmdb-default", Type = IdentificationProviderType.Tmdb,
                                Name = "TMDB", Enabled = true, CredentialReference = TmdbCredentialReference
                            }));
                        }
                        var movieReport = await new DiscIdentificationCoordinator(dvdProviders).IdentifyAsync(movieInput);
                        CandidateComboBox.ItemsSource = movieReport.Candidates;
                        CandidateComboBox.SelectedIndex = movieReport.Candidates.Count > 0 ? 0 : -1;
                        ConfirmCandidateButton.IsEnabled = movieReport.Candidates.Count > 0;
                        IdentificationResultsText.Text = movieReport.Candidates.Count == 0
                            ? "No local title or TMDB match was found. Enter a title and configure TMDB, or add it manually."
                            : string.Join(Environment.NewLine + Environment.NewLine, movieReport.Candidates.Select(candidate =>
                                $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.Detail ?? candidate.ResultUri?.ToString() ?? candidate.ProviderName}"));
                        if (movieReport.Failures.Count > 0)
                            IdentificationResultsText.Text += Environment.NewLine + string.Join(Environment.NewLine,
                                movieReport.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                    }
                    catch (Exception lookupError)
                    {
                        IdentificationResultsText.Text = $"DVD metadata lookup failed: {lookupError.Message}. You can still add the disc manually.";
                    }
                }
            }
            else
            {            }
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
            _isScanning = false;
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

    private async void IdentifyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_currentMediaType == "DVD")
            {
                var title = ManualTitleTextBox.Text.Trim();
                var input = new DiscIdentificationInput
                {
                    MediaType = DiscMediaType.DvdVideo,
                    Barcode = _currentBarcode,
                    VolumeLabel = _dvdVolumeLabel,
                    UserEnteredTitle = string.IsNullOrWhiteSpace(title) ? null : title
                };
                var providers = new List<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)>();
                var localProvider = new LocalDiscMetadataProvider();
                providers.Add((localProvider, new IdentificationProviderSettings
                {
                    Id = "local-disc-default", Type = IdentificationProviderType.LocalDiscMetadata,
                    Name = "Local disc metadata", Enabled = true
                }));
                if (!string.IsNullOrWhiteSpace(title) &&
                    WindowsCredentialStore.Read(TmdbCredentialReference) is not null)
                {
                    var tmdb = new TmdbMovieProvider(IdentificationHttpClient,
                        (reference, _) => Task.FromResult(WindowsCredentialStore.Read(reference)));
                    providers.Add((tmdb, new IdentificationProviderSettings
                    {
                        Id = "tmdb-default", Type = IdentificationProviderType.Tmdb,
                        Name = "TMDB", Enabled = true, CredentialReference = TmdbCredentialReference
                    }));
                }
                var report = await new DiscIdentificationCoordinator(providers).IdentifyAsync(input);
                CandidateComboBox.ItemsSource = report.Candidates;
                CandidateComboBox.SelectedIndex = report.Candidates.Count > 0 ? 0 : -1;
                ConfirmCandidateButton.IsEnabled = report.Candidates.Count > 0;
                IdentificationResultsText.Text = report.Candidates.Count == 0
                    ? "No local title or TMDB match was found. Enter a title and configure TMDB, or add it manually."
                    : string.Join(Environment.NewLine + Environment.NewLine, report.Candidates.Select(candidate =>
                        $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.Detail ?? candidate.ResultUri?.ToString() ?? candidate.ProviderName}"));
                if (report.Failures.Count > 0)
                    IdentificationResultsText.Text += Environment.NewLine + string.Join(Environment.NewLine,
                        report.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                return;
            }
            IdentificationResultsText.Text = "Audio CD identification is submitted automatically after the disc TOC is read. Select a candidate to review or edit it.";            IdentificationResultsText.Text = "Audio CD identification is submitted automatically after the disc TOC is read. Select a candidate to review or edit it.";
        }
        catch (Exception ex)
        {
            IdentificationResultsText.Text = $"Identification failed: {ex.Message}";
        }
    }

    private void CandidateComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidateComboBox.SelectedItem is not DiscIdentificationCandidate candidate)
        {
            ConfirmCandidateButton.IsEnabled = false;
            return;
        }
        EditTitleTextBox.Text = candidate.Title;
        EditArtistTextBox.Text = candidate.ArtistOrDirector ?? "";
        EditYearTextBox.Text = candidate.Year?.ToString() ?? "";
        if (candidate.MusicBrainzArtistId is not null || candidate.Tracks.Count > 0)
        {
            var metadata = new List<string>();
            if (candidate.ExternalId.Length > 0)
                metadata.Add($"MusicBrainz release: {candidate.ExternalId}");
            if (candidate.MusicBrainzArtistId is not null)
                metadata.Add($"Artist ID: {candidate.MusicBrainzArtistId}");
            if (candidate.Tracks.Count > 0)
                metadata.Add("Track recordings:" + Environment.NewLine + string.Join(Environment.NewLine,
                    candidate.Tracks.Select(track =>
                        $"{track.Position,2}. {track.Title ?? "(untitled)"}  [{track.RecordingId ?? "no recording ID"}]")));
            IdentificationResultsText.Text += Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, metadata);
        }
        ConfirmCandidateButton.IsEnabled = true;
    }

    private void EjectButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveComboBox.SelectedItem is not OpticalDrive drive) return;
        try
        {
            CloseAudioPlayback();
            WindowsOpticalDrive.Eject(drive.Name);
            ClearCurrentDisc();
            ScanStatusText.Text = $"Eject requested for {drive.Name}.";
            RefreshDrives();
        }
        catch (Exception ex) { ScanStatusText.Text = $"Eject failed: {ex.Message}"; }
    }

    private void LoadTrayButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveComboBox.SelectedItem is not OpticalDrive drive) return;
        try { WindowsOpticalDrive.Load(drive.Name); ScanStatusText.Text = $"Close-tray request sent to {drive.Name}."; RefreshDrives(); }
        catch (Exception ex) { ScanStatusText.Text = $"Could not close tray: {ex.Message}"; }
    }

    private void PlayButton_Click(object sender, RoutedEventArgs e)
    {
        if (DriveComboBox.SelectedItem is not OpticalDrive drive || _currentMediaType != "Audio CD") return;
        try
        {
            if (_mciAlias is null)
            {
                _mciAlias = "discVaultCd";
                MciSendString($"open {drive.Name.TrimEnd('\\')} type cdaudio alias {_mciAlias}", null, 0, IntPtr.Zero);
                MciSendString($"set {_mciAlias} time format tmsf", null, 0, IntPtr.Zero);
            }
            MciSendString($"play {_mciAlias}", null, 0, IntPtr.Zero);
        }
        catch (Exception ex) { ScanStatusText.Text = $"CD playback could not start: {ex.Message}"; }
    }

    private void PauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_mciAlias is not null) MciSendString($"pause {_mciAlias}", null, 0, IntPtr.Zero);
    }

    private void StopButton_Click(object sender, RoutedEventArgs e) => CloseAudioPlayback();

    private void CloseAudioPlayback()
    {
        if (_mciAlias is not null)
        {
            MciSendString($"stop {_mciAlias}", null, 0, IntPtr.Zero);
            MciSendString($"close {_mciAlias}", null, 0, IntPtr.Zero);
            _mciAlias = null;
        }
    }

    [System.Runtime.InteropServices.DllImport("winmm.dll", EntryPoint = "mciSendStringW", ExactSpelling = true, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int MciSendString(string command, System.Text.StringBuilder? returnValue, int returnLength, IntPtr callback);

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        var settings = new SettingsWindow { Owner = this };
        settings.ShowDialog();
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
        var editedTitle = EditTitleTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(editedTitle))
        {
            ScanStatusText.Text = "A title is required before saving.";
            return;
        }
        int? editedYear = null;
        if (!string.IsNullOrWhiteSpace(EditYearTextBox.Text))
        {
            if (!int.TryParse(EditYearTextBox.Text.Trim(), out var parsedYear) || parsedYear < 1888 || parsedYear > DateTime.Now.Year + 5)
            {
                ScanStatusText.Text = "Enter a valid four-digit year, or leave the year blank.";
                return;
            }
            editedYear = parsedYear;
        }
        try
        {
            await _catalogStore.AddAsync(new CatalogEntry
            {
                Title = editedTitle,
                ArtistOrDirector = string.IsNullOrWhiteSpace(EditArtistTextBox.Text) ? null : EditArtistTextBox.Text.Trim(),
                Year = editedYear,
                MediaType = _currentMediaType,
                DiscId = _currentDiscId,
                Barcode = _currentBarcode,
                IdentificationProvider = candidate.ProviderName,
                MusicBrainzReleaseId = candidate.ProviderName == "MusicBrainz" ? candidate.ExternalId : null,
                MusicBrainzArtistId = candidate.MusicBrainzArtistId,
                Tracks = candidate.Tracks.Select(track => new CatalogTrackMetadata
                {
                    Position = track.Position, Title = track.Title,
                    RecordingId = track.RecordingId, ArtistId = track.ArtistId
                }).ToArray()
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
