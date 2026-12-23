using System.Windows;
using FourFoldAccountManager.Core.Models;
using FourFoldAccountManager.Core.Tracking;
using FourFoldAccountManager.Desktop.Services;

namespace FourFoldAccountManager.Desktop.Views;

public partial class AddAccountDialog : Window
{
    private readonly Func<int, string, Task<PlayerProfileReadStatus>>? _verifyPlayer;
    private readonly string? _initialResolvedUsername;
    private readonly int? _initialPlayerId;

    public AddAccountDialog(
        string heading,
        string prompt,
        string initialLabel = "",
        string initialUsername = "",
        string initialPassword = "",
        string? initialRankingUsername = null,
        int? initialPlayerId = null,
        Func<int, string, Task<PlayerProfileReadStatus>>? verifyPlayer = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowAppearance.Apply(this);
        DialogHeading.Text = heading;
        DialogPrompt.Text = prompt;
        LabelBox.Text = initialLabel;
        UsernameBox.Text = initialUsername;
        PasswordBox.Password = initialPassword;
        RankingUsernameBox.Text = initialRankingUsername ?? string.Empty;
        PlayerProfileBox.Text = initialPlayerId?.ToString() ?? string.Empty;
        _verifyPlayer = verifyPlayer;
        _initialResolvedUsername = initialRankingUsername ?? (initialUsername.Length > 0 ? initialUsername : null);
        _initialPlayerId = initialPlayerId;
        LabelBox.SelectAll();
        Loaded += (_, _) => LabelBox.Focus();
        Closed += (_, _) => PasswordBox.Clear();
    }

    public string AccountLabel { get; private set; } = string.Empty;

    public string Username { get; private set; } = string.Empty;

    public string Password { get; private set; } = string.Empty;

    public string? RankingUsername { get; private set; }

    public int? RankingPlayerId { get; private set; }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LabelBox.Text))
        {
            ValidationText.Text = "Enter a profile name.";
            LabelBox.Focus();
            return;
        }

        Username = UsernameBox.Text.Trim();
        Password = PasswordBox.Password;
        if ((Username.Length == 0) != (Password.Length == 0))
        {
            ValidationText.Text = "Enter both a username and password, or leave both blank.";
            if (Username.Length == 0)
            {
                UsernameBox.Focus();
            }
            else
            {
                PasswordBox.Focus();
            }

            return;
        }

        try
        {
            AccountLabel = AccountProfileRules.NormalizeLabel(LabelBox.Text);
            RankingUsername = string.IsNullOrWhiteSpace(RankingUsernameBox.Text)
                ? null : RankingUsernameBox.Text.Trim();
            var effectiveUsername = RankingUsername ?? (Username.Length > 0 ? Username : null);
            RankingPlayerId = null;
            if (!string.IsNullOrWhiteSpace(PlayerProfileBox.Text))
            {
                var playerId = RankingIdentityResolver.ParsePlayerProfileReference(PlayerProfileBox.Text);
                if (playerId is null)
                {
                    ValidationText.Text = "Enter a positive player ID or a FourFold HTTPS profile URL, or leave the field blank.";
                    PlayerProfileBox.Focus();
                    return;
                }

                if (string.IsNullOrWhiteSpace(effectiveUsername))
                {
                    ValidationText.Text = "Enter a ranking username or leave the player profile field blank.";
                    RankingUsernameBox.Focus();
                    return;
                }

                if (playerId == _initialPlayerId &&
                    string.Equals(effectiveUsername, _initialResolvedUsername, StringComparison.OrdinalIgnoreCase))
                {
                    RankingPlayerId = playerId;
                }
                else
                {
                    if (_verifyPlayer is null)
                    {
                        ValidationText.Text = "Verification is unavailable. Leave the player profile field blank to save without it.";
                        return;
                    }

                    ProfileFields.IsEnabled = SaveButton.IsEnabled = false;
                    ValidationText.Text = "Checking public player profile…";
                    PlayerProfileReadStatus status;
                    try
                    {
                        status = await _verifyPlayer(playerId.Value, effectiveUsername);
                    }
                    catch
                    {
                        status = PlayerProfileReadStatus.ProfileUnavailable;
                    }
                    finally
                    {
                        ProfileFields.IsEnabled = SaveButton.IsEnabled = true;
                    }

                    if (!IsVisible) return;
                    if (status != PlayerProfileReadStatus.Success)
                    {
                        ValidationText.Text = status == PlayerProfileReadStatus.ProfileMismatch
                            ? "The ranking username doesn't match the player profile. Check both fields or clear the profile URL or ID."
                            : "Could not verify the player profile. Try again later or clear the profile URL or ID to save now.";
                        PlayerProfileBox.Focus();
                        return;
                    }

                    RankingPlayerId = playerId;
                }
            }

            DialogResult = true;
        }
        catch (ArgumentException exception)
        {
            ValidationText.Text = exception.Message;
            LabelBox.Focus();
            LabelBox.SelectAll();
        }
    }
}
