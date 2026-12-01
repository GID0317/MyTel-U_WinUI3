using System.Net.Http;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyTelU_Launcher.Models;
using MyTelU_Launcher.Services;

namespace MyTelU_Launcher.Views;

public sealed partial class TimelineReportDialog : ContentDialog
{
    private readonly TimelineReportTarget _target;
    private bool _sending;
    private bool _attempted;

    public TimelineReportDialog(TimelineReportTarget target)
    {
        _target = target;
        InitializeComponent();
        var resources = Application.Current.Resources;
        foreach (var (key, source) in new[]
        {
            ("RadioButtonOuterEllipseCheckedFill", "AccentFillColorDefaultBrush"),
            ("RadioButtonOuterEllipseCheckedStroke", "AccentFillColorDefaultBrush"),
            ("RadioButtonOuterEllipseCheckedFillPointerOver", "AccentFillColorSecondaryBrush"),
            ("RadioButtonOuterEllipseCheckedStrokePointerOver", "AccentFillColorSecondaryBrush"),
            ("RadioButtonOuterEllipseCheckedFillPressed", "AccentFillColorTertiaryBrush"),
            ("RadioButtonOuterEllipseCheckedStrokePressed", "AccentFillColorTertiaryBrush")
        })
            if (resources.TryGetValue(source, out var brush)) Resources[key] = brush;
        Title = target.IsComment ? "Report this comment?" : "Report this post?";
        Categories.ItemsSource = TimelineApi.ReportCategories;
    }

    private void Category_SelectionChanged(object sender, SelectionChangedEventArgs e)
        => IsPrimaryButtonEnabled = !_sending && !_attempted && Categories.SelectedIndex >= 0;

    private async void Send_Click(ContentDialog sender, ContentDialogButtonClickEventArgs e)
    {
        if (_sending || _attempted || Categories.SelectedItem is not string category)
        {
            e.Cancel = true;
            return;
        }
        if (!InternetConnection.IsAvailable)
        {
            e.Cancel = true;
            Status.Title = "You're offline";
            Status.Message = "Connect to the internet before sending your report.";
            Status.IsOpen = true;
            return;
        }
        var deferral = e.GetDeferral();
        _sending = _attempted = true;
        Categories.IsEnabled = Reason.IsEnabled = IsPrimaryButtonEnabled = false;
        Working.Visibility = Visibility.Visible;
        Status.IsOpen = false;
        try
        {
            await App.GetService<MobileAcademicService>().ReportTimelineAsync(_target, category, Reason.Text, CancellationToken.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
            or ArgumentException or OperationCanceledException or System.Text.Json.JsonException)
        {
            e.Cancel = true;
            Status.Title = "Couldn't confirm your report";
            Status.Message = "It may have reached MyTelU. To avoid duplicate reports, it won't be sent again from this dialog.";
            Status.IsOpen = true;
            CloseButtonText = "Close";
        }
        finally
        {
            _sending = false;
            Working.Visibility = Visibility.Collapsed;
            deferral.Complete();
        }
    }

    private void Dialog_Closing(ContentDialog sender, ContentDialogClosingEventArgs e) => e.Cancel = _sending;
}
