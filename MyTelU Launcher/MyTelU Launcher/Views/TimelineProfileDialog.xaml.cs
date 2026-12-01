using System.Net.Http;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyTelU_Launcher.Helpers;
using MyTelU_Launcher.Models;
using MyTelU_Launcher.Services;

namespace MyTelU_Launcher.Views;

public sealed partial class TimelineProfileDialog : ContentDialog
{
    private readonly TimelinePost _post;
    private readonly CancellationTokenSource _lifetime = new();

    public TimelineProfileDialog(TimelinePost post)
    {
        _post = post;
        InitializeComponent();
        FullName.Text = Avatar.DisplayName = post.Author;
        Username.Text = post.Username;
        Avatar.ProfilePicture = TimelineAvatar.Create(post.Photo);
    }

    private async void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)
    {
        var ct = _lifetime.Token;
        try
        {
            if (!InternetConnection.IsAvailable)
                throw new HttpRequestException("An internet connection is required to view this profile.");
            var profile = await App.GetService<MobileAcademicService>().GetTimelineProfileAsync(_post.Username, ct);
            ct.ThrowIfCancellationRequested();
            FullName.Text = Avatar.DisplayName = profile.FullName;
            Username.Text = profile.Username;
            Avatar.ProfilePicture = TimelineAvatar.Create(profile.Photo ?? _post.Photo);
            ShowField(Role, profile.Role);
            ShowField(Program, profile.Program);
            ShowField(EntryYear, profile.EntryYear.Length == 0 ? "" : "Class of " + profile.EntryYear);
            ShowField(WorkStatus, profile.WorkStatus);
            ShowField(About, profile.About);
            HyperlinkText.SetText(About, profile.About);
            AboutHeading.Visibility = About.Visibility;
            Details.Visibility = Visibility.Visible;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException
            or JsonException or InvalidOperationException or OperationCanceledException)
        {
            if (ct.IsCancellationRequested) return;
            Error.Message = InternetConnection.IsAvailable
                ? "MyTelU couldn't return this profile. Close the dialog and try again."
                : "An internet connection is required to view this profile.";
            Error.IsOpen = true;
        }
        finally
        {
            if (!ct.IsCancellationRequested) Progress.Visibility = Visibility.Collapsed;
        }
    }

    private static void ShowField(TextBlock field, string text)
    {
        field.Text = text;
        field.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Dialog_Closed(ContentDialog sender, ContentDialogClosedEventArgs args)
    {
        _lifetime.Cancel();
        Avatar.ProfilePicture = null;
        _lifetime.Dispose();
    }
}
