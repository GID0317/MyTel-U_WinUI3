using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using MyTelU_Launcher.Contracts.Services;
using MyTelU_Launcher.Helpers;
using MyTelU_Launcher.Models;
using MyTelU_Launcher.Services;

namespace MyTelU_Launcher.ViewModels;

public partial class ScheduleViewModel : ObservableRecipient,
    IRecipient<SessionCookiesSavedMessage>,
    IRecipient<BrowserLoginStateMessage>
{
    private static readonly Dictionary<string, int> DayOrder = new(StringComparer.OrdinalIgnoreCase)
    {
        { "Monday",    0 }, { "Senin",   0 },
        { "Tuesday",   1 }, { "Selasa",  1 },
        { "Wednesday", 2 }, { "Rabu",    2 },
        { "Thursday",  3 }, { "Kamis",   3 },
        { "Friday",    4 }, { "Jumat",   4 },
        { "Saturday",  5 }, { "Sabtu",   5 },
        { "Sunday",    6 }, { "Minggu",  6 },
    };

    private readonly IScheduleService      _scheduleService;
    private readonly IBrowserLoginService  _browserLoginService;
    private readonly IClassReminderService _classReminderService;
    private readonly ILocalSettingsService? _localSettingsService;
    private bool _datePreferenceLoaded;
    private readonly SemaphoreSlim _classReminderRescheduleSemaphore = new(1, 1);
    private readonly object _classReminderRescheduleGate = new();
    private CancellationTokenSource? _classReminderRescheduleCts;

    [RelayCommand(CanExecute = nameof(CanLoginWithBrowser))]
    private async Task BeginLoginFromOnboardingAsync() => await LoginWithBrowserAsync();

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    // Derived: notified whenever IsLoading flips so XAML bindings update.
    public bool IsNotLoading => !IsLoading;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ScheduleResponse? Schedule { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AreScheduleDatesHidden))]
    public partial bool ShowScheduleDates { get; set; } = true;

    public bool AreScheduleDatesHidden => !ShowScheduleDates;

    [RelayCommand]
    private void ShowDates() => ShowScheduleDates = true;

    [RelayCommand]
    private void HideDates() => ShowScheduleDates = false;

    partial void OnShowScheduleDatesChanged(bool value)
    {
        if (!_datePreferenceLoaded) return;
        if (Schedule is { } schedule) PopulateScheduleData(schedule, displayOnly: true);
        if (_localSettingsService != null)
            _ = _localSettingsService.SaveSettingAsync(AppSettingKeys.HideScheduleDates, !value);
    }

    [ObservableProperty]
    public partial bool NeedsLogin { get; set; }

    [ObservableProperty]
    public partial bool IsEmpty { get; set; }

    /// <summary>
    /// True when the displayed schedule comes from the local cache because no live fetch succeeded.
    /// </summary>
    [ObservableProperty]
    public partial bool IsOffline { get; set; }

    /// <summary>
    /// Human-readable age of the cached schedule shown when IsOffline is true.
    /// </summary>
    public string CacheTimestamp
    {
        get
        {
            if (!IsOffline || Schedule is null) return string.Empty;
            if (DateTime.TryParse(Schedule.FetchTime, null,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
            {
                var ago = DateTime.Now - dt;
                if (ago.TotalMinutes < 2)  return "just now";
                if (ago.TotalHours   < 1)  return $"{(int)ago.TotalMinutes} min ago";
                if (ago.TotalDays    < 1)  return $"{(int)ago.TotalHours} hr ago";
                if (ago.TotalDays    < 7)  return $"{(int)ago.TotalDays} day{((int)ago.TotalDays == 1 ? "" : "s")} ago";
                return dt.ToString("d MMM yyyy");
            }
            return "cached";
        }
    }

    /// <summary>Full message shown in the offline InfoBar, including the last-synced time.</summary>
    public string CacheTimestampMessage =>
        IsOffline ? $"Viewing cached schedule, last synced {CacheTimestamp}." : string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoginWithBrowserCommand))]
    [NotifyCanExecuteChangedFor(nameof(BeginLoginFromOnboardingCommand))]
    public partial bool IsBrowserLoginRunning { get; set; }

    [ObservableProperty]
    public partial bool IsReconnecting { get; set; }

    partial void OnIsReconnectingChanged(bool value)
        => OnPropertyChanged(nameof(LoadingStatusText));

    /// <summary>Text shown inside the loading overlay. Changes to "Reconnecting…" during silent login.</summary>
    public string LoadingStatusText => IsReconnecting ? "Reconnecting…" : "Loading schedule…";

    /// <summary>True while refreshing an expired session before retrying the live request.</summary>
    [ObservableProperty]
    public partial bool IsBackgroundRefreshing { get; set; }

    partial void OnIsBackgroundRefreshingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(IsNotRefreshing));
    }

    /// <summary>True while a load or session refresh is in progress.</summary>
    public bool IsRefreshing    => IsLoading || IsBackgroundRefreshing;
    public bool IsNotRefreshing => !IsRefreshing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsListLayout))]
    [NotifyPropertyChangedFor(nameof(IsTableLayout))]
    [NotifyPropertyChangedFor(nameof(IsWeekLayout))]
    [NotifyPropertyChangedFor(nameof(IsTimetableLayout))]
    [NotifyPropertyChangedFor(nameof(CurrentLayoutIcon))]
    public partial ScheduleLayout SelectedLayout { get; set; } = ScheduleLayout.List;

    public bool IsListLayout => SelectedLayout == ScheduleLayout.List;
    public bool IsTableLayout => SelectedLayout == ScheduleLayout.Table;
    public bool IsWeekLayout => SelectedLayout == ScheduleLayout.Week;
    public bool IsTimetableLayout => SelectedLayout == ScheduleLayout.Timeline;

    public string CurrentLayoutIcon => SelectedLayout switch
    {
        ScheduleLayout.List => "\uE8FD",
        ScheduleLayout.Table => "\uE8A1",
        ScheduleLayout.Week => "\uE8F5",
        _ => "\uECA5"
    };

    [ObservableProperty]
    public partial string ClassReminderLabel { get; set; } = "Reminder";

    [ObservableProperty]
    public partial string ClassReminderIconGlyph { get; set; } = "\uE7ED";

    [ObservableProperty]
    public partial bool IsClassReminderDisabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsClassReminder5Minutes { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminder10Minutes { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminder20Minutes { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminder30Minutes { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminder1Hour { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundDefault { get; set; } = true;

    [ObservableProperty]
    public partial bool IsClassReminderSoundAlarm { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundIm { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundMail { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundSms { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundLoopingAlarm { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundLoopingAlarm2 { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundLoopingAlarm3 { get; set; }

    [ObservableProperty]
    public partial bool IsClassReminderSoundLoopingCall { get; set; }

    [RelayCommand] private void SetListLayout()      => SelectedLayout = ScheduleLayout.List;
    [RelayCommand] private void SetTableLayout()     => SelectedLayout = ScheduleLayout.Table;
    [RelayCommand] private void SetWeekLayout()      => SelectedLayout = ScheduleLayout.Week;
    [RelayCommand] private void SetTimetableLayout() => SelectedLayout = ScheduleLayout.Timeline;

    [RelayCommand]
    private void OpenScheduleInBrowser()
    {
        _ = Windows.System.Launcher.LaunchUriAsync(
            new Uri("https://igracias.telkomuniversity.ac.id/registration/?pageid=17985"));
    }

    [RelayCommand]
    public async Task RequestClearSessionAsync()
    {
        var dialog = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
             Title = "Confirm Sign Out",
             Content = "Are you sure you want to sign out and clear your academic data?",
             PrimaryButtonText = "Sign out",
             CloseButtonText = "Cancel",
             DefaultButton = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
             XamlRoot = App.MainWindow.Content.XamlRoot
        };

        // Apply dynamic accent colors to fix ContentDialog button hover states
        var accentService = App.GetService<AccentColorService>();
        accentService?.ApplyToContentDialog(dialog);

        var result = await dialog.ShowAsync();
        if (result == Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary)
        {
            await ClearSessionAsync();
        }
    }

    private async Task ClearSessionAsync()
    {
        _scheduleService.ClearSession();
        _browserLoginService.ClearCredentials();
        _classReminderService.ClearScheduledReminders();
        // Reset state and reload (will show needs-login)
        await LoadScheduleAsync();
    }

    [ObservableProperty]
    public partial string SelectedDay { get; set; } = string.Empty;

    private bool _suppressDayChange;
    private string _previousDay = string.Empty;

    // 1 = forward (tapped day is later in the week), -1 = backward
    public int DaySlideDirection { get; private set; } = 1;

    partial void OnSelectedDayChanged(string value)
    {
        if (!_suppressDayChange)
        {
            DayOrder.TryGetValue(_previousDay, out var prevIdx);
            DayOrder.TryGetValue(value, out var newIdx);
            DaySlideDirection = (newIdx >= prevIdx) ? 1 : -1;
            OnPropertyChanged(nameof(DaySlideDirection));
            _previousDay = value;
            _ = RebuildSelectedDayViewAsync();
        }
    }

    // Animate timetable content in/out on day switch
    private bool _isTimetableContentVisible = true;
    public bool IsTimetableContentVisible
    {
        get => _isTimetableContentVisible;
        private set
        {
            if (_isTimetableContentVisible == value) return;
            _isTimetableContentVisible = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsTimetableContentHidden));
        }
    }
    public bool IsTimetableContentHidden => !IsTimetableContentVisible;

    // Derived property for hiding main content when Empty is active
    public bool IsNotLoadingAndNotEmpty => IsNotLoading && !IsEmpty && !HasError;
    partial void OnIsEmptyChanged(bool value) => OnPropertyChanged(nameof(IsNotLoadingAndNotEmpty));
    partial void OnHasErrorChanged(bool value) => OnPropertyChanged(nameof(IsNotLoadingAndNotEmpty));
    partial void OnIsOfflineChanged(bool value)
    {
        OnPropertyChanged(nameof(CacheTimestamp));
        OnPropertyChanged(nameof(CacheTimestampMessage));
    }
    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsNotLoading));
        OnPropertyChanged(nameof(IsNotLoadingAndNotEmpty));
        OnPropertyChanged(nameof(IsInitialLoading));
        OnPropertyChanged(nameof(IsRefreshing));
        OnPropertyChanged(nameof(IsNotRefreshing));
    }

    /// <summary>
    /// True only during the initial load when there is no data yet.
    /// The full-page loading overlay binds to this — refreshes use the button spinner instead.
    /// </summary>
    public bool IsInitialLoading => IsLoading && Courses.Count == 0;

    [ObservableProperty]
    public partial AcademicYearOption? SelectedAcademicYear { get; set; }

    private bool _suppressAcademicYearChange;

    async partial void OnSelectedAcademicYearChanged(AcademicYearOption? value)
    {
        if (_suppressAcademicYearChange || value == null) return;
        _scheduleService.SaveAcademicYear(value.YearCode, value.SemesterCode);
        FeatureFlowLogger.Write("Schedule", $"academic-year selected: {value.Value} | {value.Text}");

        await LoadScheduleAsync();
    }

    public ObservableCollection<AcademicYearOption> AcademicYearOptions { get; } = new();

    [RelayCommand]
    public async Task LoadAcademicYearsAsync()
    {
        // Append to the same log file the service uses
#if DEBUG
        var logFile = AppDataStore.GetFilePath("academic_years_debug.log");
        DiagnosticLogging.AppendLine(logFile, $"[{DateTime.Now:HH:mm:ss}] [VM] LoadAcademicYearsAsync invoked", 100_000);
#endif

        var options = await _scheduleService.FetchAcademicYearsAsync();
        if (options.Count == 0 && _scheduleService.IsNetworkAvailable()
            && _browserLoginService.HasSavedCredentials
            && await _browserLoginService.TrySilentLoginAsync())
            options = await _scheduleService.FetchAcademicYearsAsync();
#if DEBUG
        DiagnosticLogging.AppendLine(logFile, $"[{DateTime.Now:HH:mm:ss}] [VM] options count={options?.Count ?? -1}", 100_000);
#endif

        _suppressAcademicYearChange = true;
        try
        {
            AcademicYearOptions.Clear();
            if (options == null || options.Count == 0)
            {
                var (fallbackYear, fallbackSem) = _scheduleService.GetSavedAcademicYear();
                if (!string.IsNullOrEmpty(fallbackYear) && !string.IsNullOrEmpty(fallbackSem))
                {
                    var fallback = new AcademicYearOption
                    {
                        Value = $"{fallbackYear}/{fallbackSem}",
                        Text = $"{FormatAcademicYearLabel(fallbackYear, fallbackSem)} (Current) (Cached)",
                        YearCode = fallbackYear,
                        SemesterCode = fallbackSem,
                        IsSelected = true
                    };

                    AcademicYearOptions.Add(fallback);
                    SelectedAcademicYear = fallback;
#if DEBUG
                    DiagnosticLogging.AppendLine(logFile, $"[{DateTime.Now:HH:mm:ss}] [VM] Using cached academic year fallback '{fallback.Text}'", 100_000);
#endif
                }
                else
                {
#if DEBUG
                    DiagnosticLogging.AppendLine(logFile, $"[{DateTime.Now:HH:mm:ss}] [VM] No options and no saved year to show", 100_000);
#endif
                }
                return;
            }

            foreach (var opt in options)
                AcademicYearOptions.Add(opt);

            // Prefer the user's saved preference; fall back to iGracias current.
            var (savedYear, savedSem) = _scheduleService.GetSavedAcademicYear();

            AcademicYearOption? toSelect = null;
            if (!string.IsNullOrEmpty(savedYear) && !string.IsNullOrEmpty(savedSem))
                toSelect = options.FirstOrDefault(o =>
                    string.Equals(o.YearCode,     savedYear, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(o.SemesterCode, savedSem,  StringComparison.OrdinalIgnoreCase));

            toSelect ??= options.FirstOrDefault(o => o.IsSelected) ?? options.FirstOrDefault();

            if (toSelect != null)
            {
                // Restore the selection without triggering a schedule reload.
                SelectedAcademicYear = toSelect;
                FeatureFlowLogger.Write("Schedule", $"academic-years resolved: selected={toSelect.Value} | {toSelect.Text}, options={options.Count}");
#if DEBUG
                DiagnosticLogging.AppendLine(logFile, $"[{DateTime.Now:HH:mm:ss}] [VM] SelectedAcademicYear set to '{toSelect.Text}'", 100_000);
#endif
            }
            else
            {
#if DEBUG
                DiagnosticLogging.AppendLine(logFile, $"[{DateTime.Now:HH:mm:ss}] [VM] No year selected (toSelect was null)", 100_000);
#endif
            }
        }
        finally
        {
            _suppressAcademicYearChange = false;
        }
    }

    private List<CourseItem> _allSorted = new();
    public IReadOnlyList<CourseItem> AllCourses => _allSorted;

    public ObservableCollection<CourseItem>      Courses              { get; } = new();
    public ObservableCollection<DayGroup>        CoursesByDay         { get; } = new();
    public ObservableCollection<string>          AvailableDays        { get; } = new();
    public ObservableCollection<DaySegmentItem>  AllDayItems          { get; } = new();
    public ObservableCollection<string>             TimetableTimeHeaders { get; } = new();
    public ObservableCollection<TimetableCourseRow> TimetableCourseRows  { get; } = new();

    [ObservableProperty]
    public partial DaySegmentItem? SelectedDayItem { get; set; }

    partial void OnSelectedDayItemChanged(DaySegmentItem? value)
    {
        if (value != null && value.HasCourses)
            SelectedDay = value.Day;
    }

    public ScheduleViewModel(
        IScheduleService scheduleService,
        IBrowserLoginService browserLoginService,
        IClassReminderService classReminderService,
        ILocalSettingsService? localSettingsService = null)
    {
        _scheduleService     = scheduleService;
        _browserLoginService = browserLoginService;
        _classReminderService = classReminderService;
        _localSettingsService = localSettingsService;

        WeakReferenceMessenger.Default.Register<SessionCookiesSavedMessage>(this);
        WeakReferenceMessenger.Default.Register<BrowserLoginStateMessage>(this);
        // Seed state in case login was already started before this VM was constructed.
        IsBrowserLoginRunning = _browserLoginService.IsRunning;
        // Running both concurrently against the same session can cause one to fail.
        Initialization = InitializeAsync();
    }

    public Task RescheduleClassRemindersAsync()
    {
        QueueClassReminderReschedule();
        return Task.CompletedTask;
    }

    private void QueueClassReminderReschedule()
    {
        var coursesSnapshot = _allSorted.ToList();
        CancellationTokenSource cts;

        lock (_classReminderRescheduleGate)
        {
            _classReminderRescheduleCts?.Cancel();
            _classReminderRescheduleCts = new CancellationTokenSource();
            cts = _classReminderRescheduleCts;
        }

        _ = RunClassReminderRescheduleAsync(coursesSnapshot, cts.Token);
    }

    private async Task RunClassReminderRescheduleAsync(List<CourseItem> coursesSnapshot, CancellationToken token)
    {
        try
        {
            await Task.Delay(250, token);
            await _classReminderRescheduleSemaphore.WaitAsync(token);
            try
            {
                token.ThrowIfCancellationRequested();
                await _classReminderService.RescheduleAsync(coursesSnapshot);
            }
            finally
            {
                _classReminderRescheduleSemaphore.Release();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            FeatureFlowLogger.Write("Schedule", $"class reminder reschedule failed: {ex.Message}");
        }
    }

    public async Task SetClassReminderPresetAsync(int minutesBefore)
    {
        var current = await _classReminderService.GetSettingsAsync();
        var updated = new ClassReminderSettings
        {
            IsEnabled = minutesBefore > 0,
            MinutesBefore = minutesBefore > 0 ? minutesBefore : current.MinutesBefore,
            SoundEvent = current.SoundEvent
        };

        await _classReminderService.SaveSettingsAsync(updated);
        ApplyClassReminderState(updated);
        QueueClassReminderReschedule();
    }

    public async Task SetClassReminderSoundAsync(string soundEvent)
    {
        var current = await _classReminderService.GetSettingsAsync();
        current.SoundEvent = soundEvent;
        await _classReminderService.SaveSettingsAsync(current);
        ApplyClassReminderState(current);
        QueueClassReminderReschedule();
    }

    public async Task LoadClassReminderStateAsync()
    {
        var settings = await _classReminderService.GetSettingsAsync();
        ApplyClassReminderState(settings);
    }

    private void ApplyClassReminderState(ClassReminderSettings settings)
    {
        IsClassReminderDisabled = !settings.IsEnabled;
        IsClassReminder5Minutes = settings.IsEnabled && settings.MinutesBefore == 5;
        IsClassReminder10Minutes = settings.IsEnabled && settings.MinutesBefore == 10;
        IsClassReminder20Minutes = settings.IsEnabled && settings.MinutesBefore == 20;
        IsClassReminder30Minutes = settings.IsEnabled && settings.MinutesBefore == 30;
        IsClassReminder1Hour = settings.IsEnabled && settings.MinutesBefore == 60;
        IsClassReminderSoundDefault = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Reminder", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundAlarm = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Alarm", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundIm = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.IM", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundMail = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Mail", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundSms = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.SMS", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundLoopingAlarm = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Looping.Alarm", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundLoopingAlarm2 = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Looping.Alarm2", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundLoopingAlarm3 = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Looping.Alarm3", StringComparison.OrdinalIgnoreCase);
        IsClassReminderSoundLoopingCall = string.Equals(settings.SoundEvent, "ms-winsoundevent:Notification.Looping.Call", StringComparison.OrdinalIgnoreCase);

        ClassReminderLabel = settings.IsEnabled
            ? $"Reminder: {FormatReminderLabel(settings.MinutesBefore)}"
            : "Reminder";
        ClassReminderIconGlyph = settings.IsEnabled ? "\uEA8F" : "\uE7ED";
    }

    private static string FormatReminderLabel(int minutes)
    {
        if (minutes < 60)
            return $"{minutes} min";

        var hours = minutes / 60;
        var remainingMinutes = minutes % 60;
        if (remainingMinutes == 0)
            return hours == 1 ? "1 hour" : $"{hours} hours";

        return $"{hours}h {remainingMinutes}m";
    }

    private async Task InitializeAsync()
    {
        IsLoading = true;
        HasError = false;
        NeedsLogin = false;
        try
        {
            if (!_datePreferenceLoaded)
            {
                ShowScheduleDates = _localSettingsService == null
                    || !await _localSettingsService.ReadSettingAsync<bool>(AppSettingKeys.HideScheduleDates);
                _datePreferenceLoaded = true;
            }
            await LoadAcademicYearsAsync();
            await LoadClassReminderStateAsync();
            await LoadScheduleAsync();
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = $"Could not initialize schedule: {ex.Message}";
            IsLoading = false;
        }
    }

    public Task Initialization { get; private set; }

    [RelayCommand(CanExecute = nameof(CanLoginWithBrowser))]
    private async Task LoginWithBrowserAsync()
    {
        if (_browserLoginService.IsRunning) return;

        // Confirm before launching the browser so the user knows what to expect.
        var confirm = new Microsoft.UI.Xaml.Controls.ContentDialog
        {
            Title             = "Get ready!",
            Content           = "We'll open iGracias in a browser.\nPlease log in normally. After you sign in, the browser will close automatically and you're all set!",
            PrimaryButtonText = "Got it",
            CloseButtonText   = "Cancel",
            DefaultButton     = Microsoft.UI.Xaml.Controls.ContentDialogButton.Primary,
            XamlRoot          = App.MainWindow.Content.XamlRoot,
        };

        App.GetService<AccentColorService>()?.ApplyToContentDialog(confirm);

        if (await confirm.ShowAsync() != Microsoft.UI.Xaml.Controls.ContentDialogResult.Primary)
            return;

        IsBrowserLoginRunning = true;
        LoginWithBrowserCommand.NotifyCanExecuteChanged();
        WeakReferenceMessenger.Default.Send(new BrowserLoginStateMessage(true));
        try
        {
            // Launches Edge, waits for login, captures cookies, fires SessionCookiesSavedMessage.
            var ok = await _browserLoginService.StartLoginAsync();
            _ = ok; // login triggers SessionCookiesSavedMessage on success
        }
        catch (Exception ex)
        {
            HasError     = true;
            ErrorMessage = $"Browser login failed: {ex.Message}";
        }
        finally
        {
            IsBrowserLoginRunning = false;
            LoginWithBrowserCommand.NotifyCanExecuteChanged();
            WeakReferenceMessenger.Default.Send(new BrowserLoginStateMessage(false));
        }
    }

    [RelayCommand]
    public void TriggerRelogin()
    {
        ClearDisplayedScheduleData();
        IsOffline = false;
        NeedsLogin = true;
    }

    private bool CanLoginWithBrowser() => !IsBrowserLoginRunning;

    public void Receive(BrowserLoginStateMessage message)
    {
        // Mirror login-in-progress state broadcast from whichever VM initiated the login.
        IsBrowserLoginRunning = message.Value;
        LoginWithBrowserCommand.NotifyCanExecuteChanged();
    }

    private CancellationTokenSource? _loadCts;

    [RelayCommand]
    public async Task LoadScheduleAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        IsLoading = true;
        HasError = false;
        NeedsLogin = false;
        IsEmpty = false;
        IsOffline = false;
        ErrorMessage = string.Empty;
        try
        {
            if (SelectedAcademicYear is { } selected)
                _scheduleService.SaveAcademicYear(selected.YearCode, selected.SemesterCode);
            ScheduleResponse? data = null;
            if (_scheduleService.IsNetworkAvailable())
            {
                data = await _scheduleService.GetLiveScheduleAsync(token);
                if (data == null && _browserLoginService.HasSavedCredentials)
                {
                    IsReconnecting = true;
                    if (await _browserLoginService.TrySilentLoginAsync(token))
                        data = await _scheduleService.GetLiveScheduleAsync(token);
                }
            }
            token.ThrowIfCancellationRequested();
            if (data == null)
            {
                var cached = await Task.Run(_scheduleService.GetCachedSchedule, token);
                string? expected = SelectedAcademicYear == null ? null
                    : $"{SelectedAcademicYear.YearCode}/{SelectedAcademicYear.SemesterCode}";
                if (cached != null && (expected == null || cached.AcademicYear == expected))
                {
                    data = cached;
                    IsOffline = true;
                }
            }
            token.ThrowIfCancellationRequested();
            if (data != null)
                PopulateScheduleData(data);
            else
            {
                NeedsLogin = !_browserLoginService.HasSavedCredentials;
                HasError = !NeedsLogin;
                ErrorMessage = "Could not load the schedule for this period. Check your connection or sign in again.";
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) { HasError = true; ErrorMessage = $"Could not load the schedule: {ex.Message}"; }
        }
        finally
        {
            if (!token.IsCancellationRequested) { IsReconnecting = false; IsLoading = false; }
        }
    }

    /// <summary>
    /// Explicit user-triggered refresh. Checks actual connectivity first.
    /// </summary>
    [RelayCommand]
    private async Task RefreshScheduleAsync()
    {
        FeatureFlowLogger.Write("Schedule", $"refresh start: selected={SelectedAcademicYear?.Value ?? "(null)"}");
        await InitializeAsync();
    }

    /// <summary>Populates all VM collections from a <see cref="ScheduleResponse"/>.</summary>
    private void PopulateScheduleData(ScheduleResponse schedule, bool displayOnly = false)
    {
        var previousDay = SelectedDay;
        Courses.Clear();
        CoursesByDay.Clear();
        AvailableDays.Clear();
        AllDayItems.Clear();
        SelectedDayItem = null;
        TimetableTimeHeaders.Clear();
        TimetableCourseRows.Clear();
        _allSorted = new();
        _suppressDayChange = true;
        SelectedDay = string.Empty;
        _suppressDayChange = false;

        Schedule = schedule;
        OnPropertyChanged(nameof(CacheTimestamp));

        EnsureAcademicYearFallbackFromSchedule(schedule);

        var rawCourses = schedule.Courses ?? new List<CourseItem>();
        IsEmpty = rawCourses.Count == 0;

        var sorted = rawCourses
            .OrderBy(c => DayOrder.TryGetValue(c.Day ?? string.Empty, out var d) ? d : 99)
            .ThenBy(c => c.Time)
            .ToList();

            // Badges only make sense for the active academic year.
        bool isCurrentAcademicYear = SelectedAcademicYear?.IsSelected == true;
        var today = DateOnly.FromDateTime(DateTime.Now);
        string WeekDateFor(string day) => DayOrder.TryGetValue(day, out int index)
            ? Helpers.ScheduleWeekDates.ForDay(index, today, isCurrentAcademicYear && ShowScheduleDates)?.ToString("dd MMM") ?? ""
            : "";
        var nowTime = DateTime.Now.TimeOfDay;
        DayOrder.TryGetValue(DateTime.Now.DayOfWeek.ToString(), out var todayOrderIdx);
        foreach (var course in sorted)
        {
            course.WeekDate = WeekDateFor(course.Day ?? "");
            if (!isCurrentAcademicYear)
            {
                course.BadgeLabel = string.Empty;
                continue;
            }

            bool isToday = DayOrder.TryGetValue(course.Day ?? string.Empty, out var courseIdx)
                           && courseIdx == todayOrderIdx;
            if (isToday)
            {
                var start = TryParseTime(course.TimeStart);
                var end   = TryParseTime(course.TimeEnd);
                if (start.HasValue && end.HasValue)
                {
                    course.BadgeLabel = nowTime >= start.Value && nowTime < end.Value ? "ONGOING"
                                      : nowTime < start.Value                        ? "UPCOMING"
                                      :                                                "FINISHED";
                }
            }
            else
            {
                course.BadgeLabel = string.Empty;
            }
        }

        foreach (var course in sorted)
            Courses.Add(course);

        _allSorted = sorted;
        OnPropertyChanged(nameof(AllCourses));
        if (!displayOnly) _ = RescheduleClassRemindersAsync();

        var days = sorted
            .Select(c => c.Day ?? "")
            .Where(d => !string.IsNullOrEmpty(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(d => DayOrder.TryGetValue(d, out var o) ? o : 99)
            .ToList();

        foreach (var d in days) AvailableDays.Add(d);

        bool isIndonesian = days.Any(d =>
            new[] { "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu", "Minggu" }
            .Contains(d, StringComparer.OrdinalIgnoreCase));

        var canonicalDays = isIndonesian
            ? new[] { "Senin", "Selasa", "Rabu", "Kamis", "Jumat", "Sabtu" }
            : new[] { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday" };

        if (days.Any(d => DayOrder.TryGetValue(d, out var order) && order == 6))
            canonicalDays = [.. canonicalDays, isIndonesian ? "Minggu" : "Sunday"];

        foreach (var cd in canonicalDays)
            AllDayItems.Add(new DaySegmentItem
            {
                Day        = cd,
                WeekDate   = WeekDateFor(cd),
                HasCourses = days.Contains(cd, StringComparer.OrdinalIgnoreCase)
            });

        foreach (var cd in canonicalDays)
            CoursesByDay.Add(new DayGroup
            {
                Day     = cd,
                WeekDate = WeekDateFor(cd),
                Courses = sorted
                    .Where(c => string.Equals(c.Day, cd, StringComparison.OrdinalIgnoreCase))
                    .ToList()
            });

        var todayIdx = DayOrder.TryGetValue(DateTime.Now.DayOfWeek.ToString(), out var ti) ? ti : -1;
        var todayName = days.FirstOrDefault(d => DayOrder.TryGetValue(d, out var i) && i == todayIdx);
        var targetDay = displayOnly && days.Contains(previousDay, StringComparer.OrdinalIgnoreCase)
            ? previousDay : todayName ?? days.FirstOrDefault() ?? string.Empty;
        SelectedDay = targetDay;
        SelectedDayItem = AllDayItems.FirstOrDefault(d =>
            string.Equals(d.Day, targetDay, StringComparison.OrdinalIgnoreCase));
    }

    private void EnsureAcademicYearFallbackFromSchedule(ScheduleResponse schedule)
    {
        if (AcademicYearOptions.Count > 0) return;

        var academicYear = schedule.AcademicYear?.Trim();
        if (string.IsNullOrWhiteSpace(academicYear)) return;

        var parts = academicYear.Split('/');
        if (parts.Length != 2) return;

        var fallback = new AcademicYearOption
        {
            Value = academicYear,
            Text = $"{FormatAcademicYearLabel(parts[0], parts[1])} (Current) (Cached)",
            YearCode = parts[0],
            SemesterCode = parts[1],
            IsSelected = true
        };

        AcademicYearOptions.Add(fallback);
        _suppressAcademicYearChange = true;
        SelectedAcademicYear = fallback;
        _suppressAcademicYearChange = false;
    }

    private static string FormatAcademicYearLabel(string yearCode, string semesterCode)
    {
        string yearPart = yearCode;
        if (!string.IsNullOrWhiteSpace(yearCode) && yearCode.Length == 4 && yearCode.All(char.IsDigit))
        {
            var start = int.Parse(yearCode.Substring(0, 2));
            var end = int.Parse(yearCode.Substring(2, 2));
            yearPart = $"20{start:D2}/20{end:D2}";
        }

        var semPart = semesterCode switch
        {
            "1" => "GANJIL",
            "2" => "GENAP",
            "3" => "PENDEK",
            _ => semesterCode
        };

        return $"{yearPart} - {semPart}";
    }

    private void ClearDisplayedScheduleData()
    {
        Schedule = null;
        IsOffline = false;
        IsEmpty = false;

        Courses.Clear();
        CoursesByDay.Clear();
        AvailableDays.Clear();
        AllDayItems.Clear();
        SelectedDayItem = null;
        TimetableTimeHeaders.Clear();
        TimetableCourseRows.Clear();
        _allSorted = new();
        OnPropertyChanged(nameof(AllCourses));
        _suppressDayChange = true;
        SelectedDay = string.Empty;
        _suppressDayChange = false;
    }

    // Must stay in sync with the header cell width in SchedulePage.xaml.
    private const double HourWidth = 180.0;

    private async Task RebuildSelectedDayViewAsync()
    {
        IsTimetableContentVisible = false;
        await Task.Delay(120);

        TimetableTimeHeaders.Clear();
        TimetableCourseRows.Clear();

        // Always restore visibility even when the selected day has no courses.
        try
        {
            if (string.IsNullOrEmpty(SelectedDay) || !_allSorted.Any()) return;

            var dayCourses = _allSorted
                .Where(c => string.Equals(c.Day, SelectedDay, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c.TimeStart)
                .ToList();

            if (!dayCourses.Any()) return;

            var slots = BuildHourSlots(dayCourses);
            if (!slots.Any()) return; // time parsing failed for all courses in this day

            foreach (var s in slots) TimetableTimeHeaders.Add(s.Label);

            var minStart = slots.First().Start;

            foreach (var course in dayCourses)
            {
                var start = TryParseTime(course.TimeStart) ?? minStart;
                var end   = TryParseTime(course.TimeEnd)   ?? start.Add(TimeSpan.FromHours(1));

                TimetableCourseRows.Add(new TimetableCourseRow
                {
                    Course     = course,
                    LeftOffset = (start - minStart).TotalHours * HourWidth,
                    CardWidth  = Math.Max((end - start).TotalHours * HourWidth, HourWidth),
                });
            }
        }
        finally
        {
            // Play show animation (runs regardless of whether rows were added)
            IsTimetableContentVisible = true;
        }
    }

    private record HourSlot(string Label, TimeSpan Start, TimeSpan End);

    private static List<HourSlot> BuildHourSlots(List<CourseItem> courses)
    {
        var starts = courses.Select(c => TryParseTime(c.TimeStart)).Where(t => t.HasValue).Select(t => t!.Value).ToList();
        var ends   = courses.Select(c => TryParseTime(c.TimeEnd)).Where(t => t.HasValue).Select(t => t!.Value).ToList();
        if (!starts.Any() || !ends.Any()) return new();

        var minStart = starts.Min();
        var maxEnd   = ends.Max();
        var slots    = new List<HourSlot>();
        var cur      = minStart;
        while (cur < maxEnd)
        {
            var next = cur.Add(TimeSpan.FromHours(1));
            slots.Add(new HourSlot($"{cur:hh\\:mm}-{next:hh\\:mm}", cur, next));
            cur = next;
        }
        return slots;
    }

    private static TimeSpan? TryParseTime(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (TimeSpan.TryParseExact(s.Trim(), @"hh\:mm", null, out var t)) return t;
        if (TimeSpan.TryParseExact(s.Trim(), @"h\:mm",  null, out var t2)) return t2;
        return null;
    }

    public void Receive(SessionCookiesSavedMessage message)
    {
        _loadCts?.Cancel();
        Initialization = InitializeAsync();
    }
}
