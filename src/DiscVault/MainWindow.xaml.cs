using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
    private const string OmdbCredentialReference = "DiscVault:OMDb:ApiKey";
    private const string BarcodeLookupCredentialReference = "DiscVault:BarcodeLookup:ApiKey";
    private const string AcoustIdCredentialReference = "DiscVault:AcoustID:AppKey";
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
    private bool _refreshingCatalog;
    private readonly Dictionary<string, bool> _lastDriveMediaStates = new(StringComparer.OrdinalIgnoreCase);

    public MainWindow()
    {
        InitializeComponent();
        _driveMonitor.Tick += (_, _) => { if (!_isScanning) RefreshDrives(); };
        Loaded += async (_, _) =>
        {
            await RefreshCatalogAsync();
            RefreshDrives();
            _driveMonitor.Start();
        };
        Closed += (_, _) => _driveMonitor.Stop();
    }

    private void RefreshDrivesButton_Click(object sender, RoutedEventArgs e) => RefreshDrives();

    private void RefreshDrives()
    {
        var previousName = (DriveComboBox.SelectedItem as OpticalDrive)?.Name;
        var previousMediaStates = new Dictionary<string, bool>(_lastDriveMediaStates, StringComparer.OrdinalIgnoreCase);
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
        _lastDriveMediaStates.Clear();
        foreach (var drive in _drives) _lastDriveMediaStates[drive.Name] = drive.HasMedia;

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
        if (selected?.HasMedia == true &&
            (!previousMediaStates.TryGetValue(selected.Name, out var wasPresent) || !wasPresent) &&
            !_isScanning)
        {
            ScanStatusText.Text = $"Disc detected in {selected.Name}. Reading and identifying automatically...";
            _ = Dispatcher.BeginInvoke(new Action(() => ScanButton_Click(this, new RoutedEventArgs())));
        }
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
        CandidateListBox.ItemsSource = null;
        CandidateListBox.IsEnabled = false;
        CandidateListBox.SelectedIndex = -1;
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
            ScanStatusText.Text = "Insert a disc to start automatic identification.";
        else if (!selectedDrive.HasMedia)
            ScanStatusText.Text = $"{selectedDrive.Name} is empty or Windows cannot access its media.";
        else
            ScanStatusText.Text = $"{selectedDrive.Name} disc detected. Reading and identifying automatically.";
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
        CandidateListBox.ItemsSource = null;
        CandidateListBox.SelectedIndex = -1;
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
                CandidateListBox.ItemsSource = null;
                CandidateListBox.SelectedIndex = -1;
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
                IdentificationResultsText.Text = "DVD-Video detected. Checking the disc label and available identifiers against movie databases.";
                ScanStatusText.Text = "DVD filesystem read successfully; skipped CD TOC identification.";

                {
                    var movieInput = new DiscIdentificationInput
                    {
                        MediaType = DiscMediaType.DvdVideo,
                        Barcode = _currentBarcode,
                        VolumeLabel = mountedDvd.VolumeLabel,
                        UserEnteredTitle = GetAutomaticDvdSearchTitle(mountedDvd.VolumeLabel, ManualTitleTextBox.Text)
                    };
                    var dvdProviders = CreateDvdProviders(movieInput);
                    var movieReport = await new DiscIdentificationCoordinator(dvdProviders).IdentifyAsync(movieInput);
                    CandidateListBox.ItemsSource = movieReport.Candidates;
                    CandidateListBox.IsEnabled = movieReport.Candidates.Count > 0;
                    CandidateListBox.SelectedIndex = movieReport.Candidates.Count == 1 ? 0 : -1;
                    ConfirmCandidateButton.IsEnabled = movieReport.Candidates.Count == 1;
                    IdentificationResultsText.Text = movieReport.Candidates.Count == 0
                        ? "No local title or TMDB match was found. Enter a title and configure TMDB, or add it manually."
                        : string.Join(Environment.NewLine + Environment.NewLine, movieReport.Candidates.Select(candidate =>
                            $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.Detail ?? candidate.ResultUri?.ToString() ?? candidate.ProviderName}"));
                    if (movieReport.Candidates.Count == 1)
                        await SaveCandidateToCatalogAsync(movieReport.Candidates[0], automatic: true);
                    if (movieReport.Failures.Count > 0)
                        IdentificationResultsText.Text += Environment.NewLine + string.Join(Environment.NewLine,
                            movieReport.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                }
                return;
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
            CandidateListBox.ItemsSource = null;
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
                    MusicBrainzToc = MusicBrainzDiscId.CreateToc(tracks),
                    Barcode = _currentBarcode,
                    TrackDurationsSeconds = tracks.Where(track => !track.IsDataTrack)
                        .Select(track => (int)Math.Round(track.Duration.TotalSeconds)).ToArray()
                };
                var configuredProviders = CreateAudioCdProviders(input);
                var report = await new DiscIdentificationCoordinator(configuredProviders).IdentifyAsync(input);
                CandidateListBox.ItemsSource = report.Candidates;
                CandidateListBox.IsEnabled = report.Candidates.Count > 0;
                CandidateListBox.SelectedIndex = report.Candidates.Count == 1 ? 0 : -1;
                ConfirmCandidateButton.IsEnabled = report.Candidates.Count == 1;
                if (report.Candidates.Count == 0)
                    IdentificationResultsText.Text = "No matches were found. Check the connection, enter a title or barcode if available, then retry."; 
                else if (report.Candidates.Count > 1)
                    IdentificationResultsText.Text = $"Found {report.Candidates.Count} possible matches from {configuredProviders.Count} lookup provider(s). Select the correct release in the MATCHES list below."; 
                else
                    IdentificationResultsText.Text = $"One possible match: {report.Candidates[0].Title}. Reviewing and adding the single result automatically."; 
                if (report.Failures.Count > 0)
                    IdentificationResultsText.Text += Environment.NewLine + Environment.NewLine +
                        string.Join(Environment.NewLine, report.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                ScanStatusText.Text = $"Read {tracks.Count} track(s); found {report.Candidates.Count} candidate release(s) from {configuredProviders.Count} provider(s).";
                if (report.Candidates.Count == 1)
                    await SaveCandidateToCatalogAsync(report.Candidates[0], automatic: true);
            }
            catch (Exception lookupError)
            {
                CandidateListBox.ItemsSource = null;
                CandidateListBox.IsEnabled = false;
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
                CandidateListBox.ItemsSource = null;
                ConfirmCandidateButton.IsEnabled = false;
                TrackDetailsText.Text = $"DVD / optical data disc detected{Environment.NewLine}" +
                    $"Volume label: {dvd.VolumeLabel ?? "(not available)"}{Environment.NewLine}" +
                    $"DVD-Video structure: {(dvd.HasVideoTs ? "VIDEO_TS found" : "not found")}{Environment.NewLine}" +
                    $"IFO files: {dvd.IfoFiles.Count}{Environment.NewLine}" +
                    $"VOB files: {dvd.VobFileCount}{Environment.NewLine}" +
                    $"Video data: {dvd.TotalVideoBytes / (1024d * 1024d):N1} MiB";
                IdentificationResultsText.Text = dvd.HasVideoTs
                    ? "DVD-Video disc recognized. Checking the disc label and available identifiers against movie databases."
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
                            UserEnteredTitle = GetAutomaticDvdSearchTitle(dvd.VolumeLabel, ManualTitleTextBox.Text)
                        };
                        var dvdProviders = CreateDvdProviders(movieInput);
                        var movieReport = await new DiscIdentificationCoordinator(dvdProviders).IdentifyAsync(movieInput);
                        CandidateListBox.ItemsSource = movieReport.Candidates;
                        CandidateListBox.IsEnabled = movieReport.Candidates.Count > 0;
                        CandidateListBox.SelectedIndex = movieReport.Candidates.Count == 1 ? 0 : -1;
                        ConfirmCandidateButton.IsEnabled = movieReport.Candidates.Count == 1;
                        IdentificationResultsText.Text = movieReport.Candidates.Count == 0
                            ? "No local title or TMDB match was found. Enter a title and configure TMDB, or add it manually."
                            : string.Join(Environment.NewLine + Environment.NewLine, movieReport.Candidates.Select(candidate =>
                                $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.Detail ?? candidate.ResultUri?.ToString() ?? candidate.ProviderName}"));
                        if (movieReport.Candidates.Count == 1)
                            await SaveCandidateToCatalogAsync(movieReport.Candidates[0], automatic: true);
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
                var providers = CreateDvdProviders(input);
                var report = await new DiscIdentificationCoordinator(providers).IdentifyAsync(input);
                CandidateListBox.ItemsSource = report.Candidates;
                CandidateListBox.IsEnabled = report.Candidates.Count > 0;
                CandidateListBox.SelectedIndex = report.Candidates.Count == 1 ? 0 : -1;
                ConfirmCandidateButton.IsEnabled = report.Candidates.Count == 1;
                IdentificationResultsText.Text = report.Candidates.Count == 0
                    ? "No DVD match was found automatically. Enter the movie title or barcode, then retry the lookup."
                    : string.Join(Environment.NewLine + Environment.NewLine, report.Candidates.Select(candidate =>
                        $"{candidate.Title}{(candidate.Year is null ? "" : $" ({candidate.Year})")}{Environment.NewLine}{candidate.Detail ?? candidate.ResultUri?.ToString() ?? candidate.ProviderName}"));
                if (report.Failures.Count > 0)
                    IdentificationResultsText.Text += Environment.NewLine + string.Join(Environment.NewLine,
                        report.Failures.Select(failure => $"{failure.Provider}: {failure.Message}"));
                return;
            }
            ScanButton_Click(sender, e);
            return;
        }
        catch (Exception ex)
        {
            IdentificationResultsText.Text = $"Identification failed: {ex.Message}";
        }
    }

    private void CandidateListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CandidateListBox.SelectedItem is not DiscIdentificationCandidate candidate)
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


    private static Func<string, CancellationToken, Task<string?>> CredentialResolver
        => (reference, _) => Task.FromResult(WindowsCredentialStore.Read(reference));

    private static string? GetAutomaticDvdSearchTitle(string? volumeLabel, string? userOverride)
    {
        if (!string.IsNullOrWhiteSpace(userOverride)) return userOverride.Trim();
        if (string.IsNullOrWhiteSpace(volumeLabel)) return null;
        var value = volumeLabel.Trim();
        var generic = new[] { "DVD_VIDEO", "VIDEO_TS", "DVD", "DISC", "DISK", "MOVIE", "VOLUME" };
        return generic.Contains(value, StringComparer.OrdinalIgnoreCase) ? null : value;
    }

    private static List<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)> CreateAudioCdProviders(
        DiscIdentificationInput input)
    {
        var providers = new List<(IDiscIdentificationProvider, IdentificationProviderSettings)>
        {
            (new MusicBrainzProvider(IdentificationHttpClient), new()
            {
                Id = "musicbrainz-default", Type = IdentificationProviderType.MusicBrainz, Name = "MusicBrainz", Enabled = true
            }),
            (new GnuDbProvider(IdentificationHttpClient), new()
            {
                Id = "gnudb-default", Type = IdentificationProviderType.GnuDb, Name = "gnudb", Enabled = true
            })
        };
        if (!string.IsNullOrWhiteSpace(input.Barcode))
        {
            if (WindowsCredentialStore.Read(DiscogsCredentialReference) is not null)
                providers.Add((new DiscogsBarcodeProvider(IdentificationHttpClient, CredentialResolver), new()
                {
                    Id = "discogs-default", Type = IdentificationProviderType.Discogs, Name = "Discogs",
                    Enabled = true, CredentialReference = DiscogsCredentialReference
                }));
            if (WindowsCredentialStore.Read(BarcodeLookupCredentialReference) is not null)
                providers.Add((new BarcodeLookupProvider(IdentificationHttpClient, CredentialResolver), new()
                {
                    Id = "barcodelookup-default", Type = IdentificationProviderType.BarcodeLookup, Name = "BarcodeLookup",
                    Enabled = true, CredentialReference = BarcodeLookupCredentialReference
                }));
        }
        if (!string.IsNullOrWhiteSpace(input.AcoustIdFingerprint) &&
            WindowsCredentialStore.Read(AcoustIdCredentialReference) is not null)
            providers.Add((new AcoustIdProvider(IdentificationHttpClient, CredentialResolver), new()
            {
                Id = "acoustid-default", Type = IdentificationProviderType.AcoustId, Name = "AcoustID",
                Enabled = true, CredentialReference = AcoustIdCredentialReference
            }));
        return providers;
    }

    private static List<(IDiscIdentificationProvider Provider, IdentificationProviderSettings Settings)> CreateDvdProviders(
        DiscIdentificationInput input)
    {
        var providers = new List<(IDiscIdentificationProvider, IdentificationProviderSettings)>
        {
            (new LocalDiscMetadataProvider(), new()
            {
                Id = "local-disc-default", Type = IdentificationProviderType.LocalDiscMetadata,
                Name = "Local disc metadata", Enabled = true
            })
        };
        if (!string.IsNullOrWhiteSpace(input.UserEnteredTitle))
        {
            if (WindowsCredentialStore.Read(TmdbCredentialReference) is not null)
                providers.Add((new TmdbMovieProvider(IdentificationHttpClient, CredentialResolver), new()
                {
                    Id = "tmdb-default", Type = IdentificationProviderType.Tmdb, Name = "TMDB",
                    Enabled = true, CredentialReference = TmdbCredentialReference
                }));
            if (WindowsCredentialStore.Read(OmdbCredentialReference) is not null)
                providers.Add((new OmdbMovieProvider(IdentificationHttpClient, CredentialResolver), new()
                {
                    Id = "omdb-default", Type = IdentificationProviderType.Omdb, Name = "OMDb",
                    Enabled = true, CredentialReference = OmdbCredentialReference
                }));
        }
        if (!string.IsNullOrWhiteSpace(input.Barcode) &&
            WindowsCredentialStore.Read(BarcodeLookupCredentialReference) is not null)
            providers.Add((new BarcodeLookupProvider(IdentificationHttpClient, CredentialResolver), new()
            {
                Id = "barcodelookup-default", Type = IdentificationProviderType.BarcodeLookup, Name = "BarcodeLookup",
                Enabled = true, CredentialReference = BarcodeLookupCredentialReference
            }));
        return providers;
    }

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
        CandidateListBox.ItemsSource = new[] { manualCandidate };
        CandidateListBox.SelectedIndex = 0;
        IdentificationResultsText.Text = $"Manual title ready to add: {title}";
    }

    private async void ConfirmCandidateButton_Click(object sender, RoutedEventArgs e)
    {
        if (CandidateListBox.SelectedItem is not DiscIdentificationCandidate candidate) return;
        await SaveCandidateToCatalogAsync(candidate, automatic: false);
    }

    private async Task SaveCandidateToCatalogAsync(DiscIdentificationCandidate candidate, bool automatic)
    {
        var editedTitle = automatic ? candidate.Title : EditTitleTextBox.Text.Trim();
        var artist = automatic ? candidate.ArtistOrDirector :
            (string.IsNullOrWhiteSpace(EditArtistTextBox.Text) ? null : EditArtistTextBox.Text.Trim());
        var yearText = automatic ? candidate.Year?.ToString() : EditYearTextBox.Text;
        if (string.IsNullOrWhiteSpace(editedTitle))
        {
            ScanStatusText.Text = "A title is required before saving.";
            return;
        }
        int? editedYear = null;
        if (!string.IsNullOrWhiteSpace(yearText))
        {
            if (!int.TryParse(yearText.Trim(), out var parsedYear) || parsedYear < 1888 || parsedYear > DateTime.Now.Year + 5)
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
                ArtistOrDirector = artist,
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
            ScanStatusText.Text = automatic
                ? $"Automatically identified and added \"{candidate.Title}\" to your catalog."
                : $"Added \"{candidate.Title}\" to your catalog as a physical copy.";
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

        _refreshingCatalog = true;
        var selectedId = (CatalogListBox.SelectedItem as CatalogEntry)?.Id;
        var orderedEntries = entries.OrderBy(entry => entry.ArtistOrDirector, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase).ThenBy(entry => entry.Year).ToArray();
        CatalogListBox.ItemsSource = orderedEntries;
        CatalogListBox.SelectedItem = orderedEntries.FirstOrDefault(entry => entry.Id == selectedId);
        _refreshingCatalog = false;
        CatalogItemsText.Text = entries.Count == 0
            ? "Your catalog is empty. Scan a disc and confirm a match to add a physical copy."
            : $"{entries.Count} saved physical item(s). Select one above to edit or delete it.";
    }

    private void CatalogListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Inline actions appear on the hovered or selected catalog row.
    }

    private static T? FindVisualChild<T>(DependencyObject parent, string? tag = null) where T : FrameworkElement
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match && (tag is null || string.Equals(match.Tag?.ToString(), tag, StringComparison.Ordinal)))
                return match;
            var nested = FindVisualChild<T>(child, tag);
            if (nested is not null) return nested;
        }
        return null;
    }

    private DataGridRow? GetCatalogRow(object sender)
        => sender is DependencyObject element
            ? ItemsControl.ContainerFromElement(CatalogListBox, element) as DataGridRow
            : null;

    private void CatalogInlineEditButton_Click(object sender, RoutedEventArgs e)
    {
        var row = GetCatalogRow(sender);
        if (row?.DataContext is not CatalogEntry entry) return;
        CatalogListBox.SelectedItem = entry;
        row.DetailsVisibility = Visibility.Visible;
        row.UpdateLayout();
        var editor = FindVisualChild<Border>(row, "InlineEditor");
        if (editor is null) return;
        var title = FindVisualChild<TextBox>(editor, "EditTitle");
        var artist = FindVisualChild<TextBox>(editor, "EditArtist");
        var year = FindVisualChild<TextBox>(editor, "EditYear");
        if (title is null || artist is null || year is null) return;
        title.Text = entry.Title;
        artist.Text = entry.ArtistOrDirector ?? "";
        year.Text = entry.Year?.ToString() ?? "";
        title.Focus();
        title.SelectAll();
    }

    private void CatalogInlineCancelButton_Click(object sender, RoutedEventArgs e)
    {
        var row = GetCatalogRow(sender);
        if (row is null) return;
        var editor = FindVisualChild<Border>(row, "InlineEditor");
        row.DetailsVisibility = Visibility.Collapsed;
    }

    private async void CatalogInlineSaveButton_Click(object sender, RoutedEventArgs e)
    {
        var row = GetCatalogRow(sender);
        if (row?.DataContext is not CatalogEntry entry) return;
        var editor = FindVisualChild<Border>(row, "InlineEditor");
        if (editor is null) return;
        var titleBox = FindVisualChild<TextBox>(editor, "EditTitle");
        var artistBox = FindVisualChild<TextBox>(editor, "EditArtist");
        var yearBox = FindVisualChild<TextBox>(editor, "EditYear");
        var title = titleBox?.Text.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(title))
        {
            CatalogItemsText.Text = "A title is required.";
            titleBox?.Focus();
            return;
        }
        int? year = null;
        if (!string.IsNullOrWhiteSpace(yearBox?.Text))
        {
            if (!int.TryParse(yearBox.Text.Trim(), out var parsedYear) ||
                parsedYear < 1888 || parsedYear > DateTime.Now.Year + 5)
            {
                CatalogItemsText.Text = "Enter a valid four-digit year, or leave the year blank.";
                yearBox.Focus();
                return;
            }
            year = parsedYear;
        }
        try
        {
            var updated = entry with
            {
                Title = title,
                ArtistOrDirector = string.IsNullOrWhiteSpace(artistBox?.Text) ? null : artistBox.Text.Trim(),
                Year = year
            };
            await _catalogStore.UpdateAsync(updated);
            await RefreshCatalogAsync();
            CatalogItemsText.Text = $"Saved changes to \"{updated.Title}\".";
        }
        catch (Exception ex)
        {
            CatalogItemsText.Text = $"Could not update item: {ex.Message}";
        }
    }

    private async void CatalogInlineDeleteButton_Click(object sender, RoutedEventArgs e)
    {
        var row = GetCatalogRow(sender);
        if (row?.DataContext is not CatalogEntry entry) return;
        var answer = MessageBox.Show(
            $"Delete \"{entry.Title}\" from your DiscVault catalog? This cannot be undone. The physical disc and files on your PC will not be affected.",
            "Delete catalog item", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            await _catalogStore.DeleteAsync(entry.Id);
            await RefreshCatalogAsync();
            CatalogItemsText.Text = $"Deleted \"{entry.Title}\" from the catalog.";
        }
        catch (Exception ex)
        {
            CatalogItemsText.Text = $"Could not delete item: {ex.Message}";
        }
    }

    private sealed record OpticalDrive(string Name, bool HasMedia)
    {
        public string DisplayName => HasMedia ? $"{Name} — media inserted" : $"{Name} — empty";
    }
}
