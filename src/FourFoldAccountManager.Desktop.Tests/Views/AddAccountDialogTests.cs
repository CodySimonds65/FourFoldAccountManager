using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using FourFoldAccountManager.Desktop.Services;
using FourFoldAccountManager.Desktop.Views;
using Xunit;

namespace FourFoldAccountManager.Desktop.Tests.Views;

public sealed class AddAccountDialogTests
{
    [Fact]
    public void ProfileFieldsStayInSyncWithThePendingVerification() => WpfTestHost.Run(() =>
    {
        var check = new TaskCompletionSource<PlayerProfileReadStatus>();
        var dialog = new AddAccountDialog("Add account", "Set a profile label and optional saved login.",
            "Runner", "Scout", "example", verifyPlayer: (_, _) => check.Task)
        {
            ShowInTaskbar = false, Opacity = 0
        };
        bool fieldsLocked = false;
        dialog.Loaded += (_, _) =>
        {
            dialog.PlayerProfileBox.Text = "42";
            dialog.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            fieldsLocked = !dialog.PlayerProfileBox.IsEnabled && !dialog.UsernameBox.IsEnabled &&
                !dialog.SaveButton.IsEnabled && dialog.ValidationText.Text.Length > 0;
            check.SetResult(PlayerProfileReadStatus.Success);
            dialog.Dispatcher.InvokeAsync(() => { if (dialog.IsVisible) dialog.Close(); },
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        };

        Assert.True(dialog.ShowDialog());
        Assert.Equal(42, dialog.RankingPlayerId);
        Assert.True(fieldsLocked);
    });

    [Fact]
    public void ClearingAnInvalidOptionalProfileLetsTheUserSaveTheirLogin() => WpfTestHost.Run(() =>
    {
        var dialog = new AddAccountDialog("Add account", "Set a profile label and optional saved login.",
            " Runner ", "Scout", "example") { ShowInTaskbar = false, Opacity = 0 };
        var feedback = "";
        dialog.Loaded += (_, _) =>
        {
            dialog.PlayerProfileBox.Text = "invalid";
            dialog.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            feedback = dialog.ValidationText.Text;
            dialog.PlayerProfileBox.Clear();
            dialog.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (dialog.IsVisible) dialog.Close();
        };

        Assert.True(dialog.ShowDialog());
        Assert.Contains("blank", feedback);
        Assert.Equal("Runner", dialog.AccountLabel);
        Assert.Equal("Scout", dialog.Username);
        Assert.Equal("example", dialog.Password);
        Assert.Null(dialog.RankingPlayerId);
    });

    [Theory]
    [InlineData(660)]
    [InlineData(480)]
    public void FailedVerificationLeavesTheReasonAndSaveButtonVisible(int height) => WpfTestHost.Run(() =>
    {
        var dialog = new AddAccountDialog("Add account", "Set a profile label and optional saved login.",
            "Runner", "Scout", "example", verifyPlayer: (_, _) => Task.FromResult(PlayerProfileReadStatus.ProfileMismatch))
        {
            MaxHeight = height, ShowInTaskbar = false, Opacity = 0
        };
        try
        {
            dialog.Show();
            dialog.PlayerProfileBox.Text = "42";
            dialog.SaveButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            dialog.UpdateLayout();

            Assert.Contains("username", dialog.ValidationText.Text);
            Assert.True(dialog.SaveButton.IsEnabled);
            Assert.True(dialog.ActualHeight <= height + 1);
            Assert.Null(LayoutInformation.GetLayoutClip(dialog.ValidationText));
            var bottom = dialog.ValidationText.TranslatePoint(new Point(0, dialog.ValidationText.ActualHeight), dialog);
            var button = dialog.SaveButton.TranslatePoint(new Point(0, 0), dialog);
            Assert.True(bottom.Y <= button.Y);
            Assert.True(button.Y + dialog.SaveButton.ActualHeight <= dialog.ActualHeight);
        }
        finally
        {
            dialog.Close();
        }
    });
}
