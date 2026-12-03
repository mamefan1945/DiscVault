using System.Windows;

namespace DiscVault;

public partial class SettingsWindow : Window
{
    private const string DiscogsCredentialReference = "DiscVault:Discogs:PersonalAccessToken";
    private const string TmdbCredentialReference = "DiscVault:TMDB:ApiKey";
    private const string OmdbCredentialReference = "DiscVault:OMDb:ApiKey";
    private const string BarcodeLookupCredentialReference = "DiscVault:BarcodeLookup:ApiKey";
    private const string AcoustIdCredentialReference = "DiscVault:AcoustID:AppKey";

    public SettingsWindow()
    {
        InitializeComponent();
        DiscogsCredentialStatusText.Text = WindowsCredentialStore.Read(DiscogsCredentialReference) is null
            ? "Not configured. MusicBrainz lookup remains available without this token."
            : "A token is saved securely in Windows Credential Manager.";
        TmdbCredentialStatusText.Text = WindowsCredentialStore.Read(TmdbCredentialReference) is null
            ? "Not configured. DVD titles can still be entered manually."
            : "An API key is saved securely in Windows Credential Manager.";
        OmdbCredentialStatusText.Text = WindowsCredentialStore.Read(OmdbCredentialReference) is null ? "Not configured." : "API key saved securely.";
        BarcodeLookupCredentialStatusText.Text = WindowsCredentialStore.Read(BarcodeLookupCredentialReference) is null ? "Not configured." : "API key saved securely.";
        AcoustIdCredentialStatusText.Text = WindowsCredentialStore.Read(AcoustIdCredentialReference) is null ? "Not configured." : "Application key saved securely.";
    }

    private void SaveDiscogsTokenButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsCredentialStore.Save(DiscogsCredentialReference, DiscogsTokenPasswordBox.Password);
            DiscogsTokenPasswordBox.Clear();
            DiscogsCredentialStatusText.Text = "Token saved securely in Windows Credential Manager.";
        }
        catch (Exception ex)
        {
            DiscogsCredentialStatusText.Text = $"Could not save token: {ex.Message}";
        }
    }


    private void SaveOmdbApiKeyButton_Click(object sender, RoutedEventArgs e)
        => SaveCredential(OmdbCredentialReference, OmdbApiKeyPasswordBox, OmdbCredentialStatusText);

    private void SaveBarcodeLookupApiKeyButton_Click(object sender, RoutedEventArgs e)
        => SaveCredential(BarcodeLookupCredentialReference, BarcodeLookupApiKeyPasswordBox, BarcodeLookupCredentialStatusText);

    private void SaveAcoustIdApiKeyButton_Click(object sender, RoutedEventArgs e)
        => SaveCredential(AcoustIdCredentialReference, AcoustIdApiKeyPasswordBox, AcoustIdCredentialStatusText);

    private static void SaveCredential(string reference, System.Windows.Controls.PasswordBox box, System.Windows.Controls.TextBlock status)
    {
        try { WindowsCredentialStore.Save(reference, box.Password); box.Clear(); status.Text = "Credential saved securely in Windows Credential Manager."; }
        catch (Exception ex) { status.Text = $"Could not save credential: {ex.Message}"; }
    }

    private void SaveTmdbApiKeyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            WindowsCredentialStore.Save(TmdbCredentialReference, TmdbApiKeyPasswordBox.Password);
            TmdbApiKeyPasswordBox.Clear();
            TmdbCredentialStatusText.Text = "API key saved securely in Windows Credential Manager.";
        }
        catch (Exception ex)
        {
            TmdbCredentialStatusText.Text = $"Could not save API key: {ex.Message}";
        }
    }
}
