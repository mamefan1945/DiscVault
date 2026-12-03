using System.Windows;

namespace DiscVault;

public partial class SettingsWindow : Window
{
    private const string DiscogsCredentialReference = "DiscVault:Discogs:PersonalAccessToken";
    private const string TmdbCredentialReference = "DiscVault:TMDB:ApiKey";

    public SettingsWindow()
    {
        InitializeComponent();
        DiscogsCredentialStatusText.Text = WindowsCredentialStore.Read(DiscogsCredentialReference) is null
            ? "Not configured. MusicBrainz lookup remains available without this token."
            : "A token is saved securely in Windows Credential Manager.";
        TmdbCredentialStatusText.Text = WindowsCredentialStore.Read(TmdbCredentialReference) is null
            ? "Not configured. DVD titles can still be entered manually."
            : "An API key is saved securely in Windows Credential Manager.";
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
