using System;
using System.IO;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using MyTelU_Launcher.Contracts.Services;
using MyTelU_Launcher.Helpers;
using MyTelU_Launcher.Services;
using MyTelU_Launcher.Views;
using Windows.Storage;

namespace MyTelU_Launcher.ViewModels
{
    public partial class ShellViewModel : ObservableRecipient
    {
[ObservableProperty]
        public partial bool IsBackEnabled { get; set; }

[ObservableProperty]
        public partial object? Selected { get; set; }

[ObservableProperty]
        public partial BitmapImage? BackgroundImage { get; set; }

        // By default, no update is available (InfoBar collapsed).
[ObservableProperty]
        public partial bool IsUpdateAvailable { get; set; }

        [ObservableProperty]
        public partial string UpdateMessage { get; set; } = string.Empty;

        public Uri UpdateReleaseUri { get; private set; } = AppUpdateService.ReleasesUri;
        private Task<AppUpdateResult>? _updateCheck;

        private readonly ILocalSettingsService _localSettingsService;
        private readonly AccentColorService _accentColorService;

        public INavigationService NavigationService
        {
            get;
        }
        public INavigationViewService NavigationViewService
        {
            get;
        }

        public ShellViewModel(
            INavigationService navigationService,
            INavigationViewService navigationViewService,
            ILocalSettingsService localSettingsService,
            AccentColorService accentColorService,
            SettingsViewModel settingsViewModel)
        {
            NavigationService = navigationService;
            NavigationService.Navigated += OnNavigated;
            NavigationViewService = navigationViewService;
            _localSettingsService = localSettingsService;
            _accentColorService = accentColorService;

            // Register for background image update messages.
            WeakReferenceMessenger.Default.Register<BackgroundImageChangedMessage>(this, async (r, m) =>
            {
                await UpdateBackgroundImageAsync(m.Value);
            });

            // Listen for background image settings changes.
            settingsViewModel.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(SettingsViewModel.IsCustomImageBGEnabled))
                {
                    LoadBackgroundImageAsync();
                }
            };

            LoadBackgroundImageAsync();

        }

        private void OnNavigated(object sender, NavigationEventArgs e)
        {
            IsBackEnabled = NavigationService.CanGoBack;

            if (e.SourcePageType == typeof(SettingsPage))
            {
                Selected = NavigationViewService.SettingsItem;
                return;
            }

            var selectedItem = NavigationViewService.GetSelectedItem(e.SourcePageType);
            if (selectedItem != null)
            {
                Selected = selectedItem;
            }
        }

        private async void LoadBackgroundImageAsync()
        {
            var isCustomEnabled = await _localSettingsService.ReadSettingAsync<bool>("IsCustomImageBGEnabled");
            System.Diagnostics.Debug.WriteLine($"===== LOADING BACKGROUND IMAGE =====");
            System.Diagnostics.Debug.WriteLine($"Custom Background Enabled: {isCustomEnabled}");
            
            if (isCustomEnabled)
            {
                var imagePath = await _localSettingsService.ReadSettingAsync<string>("CustomBackgroundImagePath");
                System.Diagnostics.Debug.WriteLine($"Stored Image Path: {imagePath}");
                System.Diagnostics.Debug.WriteLine($"File Exists: {!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath)}");
                await UpdateBackgroundImageAsync(imagePath);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("Using default background (no custom image)");
                await UpdateBackgroundImageAsync(string.Empty);
            }
            System.Diagnostics.Debug.WriteLine($"====================================");
        }

        private async Task UpdateBackgroundImageAsync(string imagePath)
        {
            System.Diagnostics.Debug.WriteLine($"UpdateBackgroundImageAsync called with path: {imagePath}");
            
            // Set the background image immediately to ensure UI updates before color extraction starts
            // This ensures acrylics have the correct background to sample from
            BitmapImage bitmap;
            string colorExtractionPath = string.Empty;
            bool isCustomImage = !string.IsNullOrEmpty(imagePath) && File.Exists(imagePath);

            var dispatcherQueue = DispatcherQueue.GetForCurrentThread();

            if (isCustomImage)
            {
                // Custom background case
                try
                {
                    // Create bitmap for UI
                    // Use a stream to avoid file locking issues that might affect color extraction
                    var file = await StorageFile.GetFileFromPathAsync(imagePath);
                    using (var stream = await file.OpenAsync(FileAccessMode.Read))
                    {
                        bitmap = new BitmapImage { DecodePixelWidth = 1920, DecodePixelType = DecodePixelType.Logical };
                        await bitmap.SetSourceAsync(stream);
                    }
                    
                    // Set path for color extraction
                    colorExtractionPath = imagePath;
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Error loading custom background image: {ex.Message}");
                    // Fallback to default if loading fails
                    bitmap = new BitmapImage { DecodePixelWidth = 1920, DecodePixelType = DecodePixelType.Logical };
                    bitmap.UriSource = new Uri("ms-appx:///Assets/Img_Background.png");
                    isCustomImage = false; 
                }
            }
            else
            {
                // Default background case
                bitmap = new BitmapImage { DecodePixelWidth = 1920, DecodePixelType = DecodePixelType.Logical };
                bitmap.UriSource = new Uri("ms-appx:///Assets/Img_Background.png");
            }

            // Update the UI immediately
            if (dispatcherQueue.HasThreadAccess)
            {
                BackgroundImage = bitmap;
            }
            else
            {
                dispatcherQueue.TryEnqueue(() => BackgroundImage = bitmap);
            }

            // Now extract and apply the accent color
            // This happens after the background is set, so acrylic effects will sample the correct image
            // when the theme refresh happens
            try
            {
                if (isCustomImage)
                {
                   System.Diagnostics.Debug.WriteLine($"Extracting accent color from custom path: {colorExtractionPath}");
                   await _accentColorService.UpdateAccentFromImageAsync(colorExtractionPath);
                }
                else
                {
                    // Find the default background file for color extraction
                    System.Diagnostics.Debug.WriteLine("No custom background, using default background accent");
                    string defaultBgPath = string.Empty;

                    // 1. Try finding relative to base directory (works in unpackaged/debug)
                    var basePath = AppDomain.CurrentDomain.BaseDirectory;
                    var candidatePath = Path.Combine(basePath, "Assets", "Img_Background.png");
                    
                    if (File.Exists(candidatePath))
                    {
                        defaultBgPath = candidatePath;
                    }
                    else
                    {
                        // 2. Try packaged asset URI (works in packaged app)
                        var file = await StorageFile.GetFileFromApplicationUriAsync(new Uri("ms-appx:///Assets/Img_Background.png"));
                        if (file != null)
                        {
                            defaultBgPath = file.Path;
                        }
                    }

                    if (!string.IsNullOrEmpty(defaultBgPath) && File.Exists(defaultBgPath))
                    {
                        await _accentColorService.UpdateAccentFromImageAsync(defaultBgPath);
                    }
                    else
                    {
                        // Fallback to extraction from empty string (which returns system accent)
                        // or just set system accent directly
                        var systemColor = await _accentColorService.ExtractDominantColorAsync(string.Empty);
                        _accentColorService.ApplyAccentColor(systemColor);
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error updating accent color: {ex.Message}");
            }

            // Broadcast background brightness so subscribers (e.g. HomePage) can adapt text color.
            if (_accentColorService.LastBackgroundBrightness.HasValue)
            {
                // If average brightness is low, background is dark, so use white text
                bool isDark = _accentColorService.LastBackgroundBrightness.Value < 128;
                WeakReferenceMessenger.Default.Send(new BackgroundBrightnessChangedMessage(isDark));
            }
        }

        public Task<AppUpdateResult> CheckForUpdatesAsync()
        {
            if (_updateCheck is { IsCompleted: false }) return _updateCheck;
            return _updateCheck = CheckForUpdatesCoreAsync();
        }

        private async Task<AppUpdateResult> CheckForUpdatesCoreAsync()
        {
            var result = await AppUpdateService.CheckForUpdatesAsync(App.AppVersion);
            if (result.Succeeded)
            {
                UpdateReleaseUri = result.ReleaseUri;
                UpdateMessage = result.LatestVersion == null ? string.Empty
                    : $"MyTel-U {AppUpdateService.FormatVersion(result.LatestVersion)} is available.";
                IsUpdateAvailable = result.HasUpdate;
            }
            return result;
        }
    }
}
