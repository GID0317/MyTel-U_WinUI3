using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyTelU_Launcher.Services;
using MyTelU_Launcher.ViewModels;

namespace MyTelU_Launcher.Views
{
    public sealed partial class SettingsPage : Page
    {
        public SettingsViewModel ViewModel
        {
            get;
        }

        public SettingsPage()
        {
            ViewModel = App.GetService<SettingsViewModel>();
            this.InitializeComponent();
        }

        private async void CostumImageBGBtn_Click(object sender, RoutedEventArgs e)
        {
            await ViewModel.PickBackgroundImageAsync();
        }

        private async void OpenImageLocationBtn_Click(object sender, RoutedEventArgs e)
        {
            var path = ViewModel.CustomImagePath;
            if (!string.IsNullOrEmpty(path))
            {
                var folder = System.IO.Path.GetDirectoryName(path);
                if (folder != null)
                {
                    await Windows.System.Launcher.LaunchFolderPathAsync(folder);
                }
            }
        }

        private async void ResetToolsButton_Click(object sender, RoutedEventArgs e)
        {
            ContentDialog resetToolsDialog = new ContentDialog
            {
                Title = "Reset Tools?",
                Content = "This will restore the tools list to its default state. All custom tools, community tools, and changes will be lost. Are you sure?",
                PrimaryButtonText = "Reset",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.XamlRoot
            };

            // Apply dynamic accent colors to fix ContentDialog button hover states
            var accentService = App.GetService<MyTelU_Launcher.Services.AccentColorService>();
            accentService?.ApplyToContentDialog(resetToolsDialog);

            var result = await resetToolsDialog.ShowAsync();

            if (result == ContentDialogResult.Primary)
            {
                ViewModel.ResetTools();
                ResetSuccessInfoBar.Visibility = Visibility.Visible;
                await Task.Delay(3000);
                ResetSuccessInfoBar.Visibility = Visibility.Collapsed;
            }
        }

        private async void CheckUpdateButton_Click(object sender, RoutedEventArgs e)
        {
            if (!CheckUpdateButton.IsEnabled) return;
            CheckUpdateButton.IsEnabled = false;
            UpdateCheckLabel.Visibility = Visibility.Collapsed;
            UpdateCheckProgress.Visibility = Visibility.Visible;
            UpdateCheckProgress.IsActive = true;
            UpdateUptodateInfoBar.Visibility = Visibility.Collapsed;
            UpdateReleaseButton.Visibility = Visibility.Collapsed;
            try
            {
                var result = ShellPage.Current != null
                    ? await ShellPage.Current.ViewModel.CheckForUpdatesAsync()
                    : await AppUpdateService.CheckForUpdatesAsync(App.AppVersion);
                if (!result.Succeeded)
                {
                    UpdateUptodateInfoBar.Severity = InfoBarSeverity.Error;
                    UpdateUptodateInfoBar.Title = "Couldn't check for updates";
                    UpdateUptodateInfoBar.Message = result.ErrorMessage;
                }
                else if (result.HasUpdate && result.LatestVersion is { } latestVersion)
                {
                    UpdateUptodateInfoBar.Severity = InfoBarSeverity.Informational;
                    UpdateUptodateInfoBar.Title = "Update available";
                    UpdateUptodateInfoBar.Message = $"MyTel-U {AppUpdateService.FormatVersion(latestVersion)} is available. Open the release to download it.";
                    UpdateReleaseButton.NavigateUri = result.ReleaseUri;
                    UpdateReleaseButton.Visibility = Visibility.Visible;
                }
                else
                {
                    UpdateUptodateInfoBar.Severity = result.LatestVersion == null ? InfoBarSeverity.Informational : InfoBarSeverity.Success;
                    UpdateUptodateInfoBar.Title = result.LatestVersion == null ? "No published updates" : "You're up to date";
                    UpdateUptodateInfoBar.Message = result.LatestVersion == null
                        ? "No stable release has been published on GitHub yet."
                        : $"Current version: {AppUpdateService.FormatVersion(result.CurrentVersion)}";
                }
                UpdateUptodateInfoBar.IsOpen = true;
                UpdateUptodateInfoBar.Visibility = Visibility.Visible;
            }
            finally
            {
                CheckUpdateButton.IsEnabled = true;
                UpdateCheckLabel.Visibility = Visibility.Visible;
                UpdateCheckProgress.IsActive = false;
                UpdateCheckProgress.Visibility = Visibility.Collapsed;
            }
        }
    }
}
