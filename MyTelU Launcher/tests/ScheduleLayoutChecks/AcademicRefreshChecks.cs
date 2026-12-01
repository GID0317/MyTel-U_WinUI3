using System.Collections.Specialized;
using MyTelU_Launcher.Contracts.Services;
using MyTelU_Launcher.Models;
using MyTelU_Launcher.Services;
using MyTelU_Launcher.ViewModels;

internal static class AcademicRefreshChecks
{
    private static int _checks;

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        _checks++;
        Console.WriteLine($"PASS {description}");
    }

    public static async Task RunAsync()
    {
        var schedule = new ScheduleFake { Authenticated = false };
        var login = new LoginFake(() => schedule.Authenticated = true);
        var vm = new ScheduleViewModel(schedule, login, new ReminderFake());
        await vm.Initialization;
        Check(login.Count == 1 && schedule.MetadataCalls == 2,
            "Schedule recovers an expired page session even when its data endpoint still works");
        Check(!vm.IsOffline && !vm.HasError && vm.SelectedAcademicYear?.Value == "2627/1",
            "Schedule finishes with live period labels and live data after one sign-in");
        Check(schedule.DataCalls == 1, "Schedule initialization performs only one data fetch");

        // Model ComboBox selection changes raised while its ItemsSource is rebuilt.
        vm.AcademicYearOptions.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) vm.SelectedAcademicYear = null;
            if (e.Action == NotifyCollectionChangedAction.Add)
                vm.SelectedAcademicYear = (AcademicYearOption)e.NewItems![0]!;
        };
        schedule.MetadataPause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshing = vm.RefreshScheduleCommand.ExecuteAsync(null);
        Check(!refreshing.IsCompleted && vm.IsLoading && schedule.DataCalls == 1,
            "Schedule refresh waits for period resolution before fetching data");
        schedule.MetadataPause.SetResult();
        await refreshing;
        Check(schedule.DataCalls == 2 && schedule.RequestedPeriod == "2627/1",
            "Rebuilding the schedule dropdown does not launch or cancel extra fetches");
        Check(!vm.IsLoading && !vm.IsOffline && login.Count == 1,
            "Schedule refresh completes without background metadata work or unnecessary sign-in");

        schedule.MetadataPause = null;
        schedule.NetworkAvailable = false;
        await vm.RefreshScheduleCommand.ExecuteAsync(null);
        Check(vm.IsOffline && !vm.HasError && login.Count == 1,
            "Offline schedule refresh retains the matching cache without attempting sign-in");

        var attendance = new AttendanceFake { Authenticated = false };
        var attendanceLogin = new LoginFake(() => attendance.Authenticated = true);
        var attendanceVm = new AttendanceViewModel(attendance, attendanceLogin, null!);
        await attendanceVm.Initialization;
        Check(attendanceLogin.Count == 1 && attendance.MetadataCalls == 2 && !attendanceVm.IsOffline,
            "Attendance recovers the session before resolving its period and fetching data");
        attendanceVm.AcademicYearOptions.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) attendanceVm.SelectedAcademicYear = null;
            if (e.Action == NotifyCollectionChangedAction.Add)
                attendanceVm.SelectedAcademicYear = (AcademicYearOption)e.NewItems![0]!;
        };
        attendance.MetadataPause = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var attendanceRefresh = attendanceVm.RefreshAttendanceCommand.ExecuteAsync(null);
        Check(!attendanceRefresh.IsCompleted && attendanceVm.IsLoading && attendance.DataCalls == 1,
            "Attendance refresh waits for metadata before requesting data");
        attendance.MetadataPause.SetResult();
        await attendanceRefresh;
        Check(attendance.DataCalls == 2 && attendance.RequestedPeriod == "2627/1"
            && !attendanceVm.IsLoading && !attendanceVm.HasError,
            "Attendance dropdown rebuild preserves the selected period and fetches once");

        var dateSettings = new DateSettingsFake();
        var dateSchedule = new ScheduleFake { Courses = DateCourses() };
        var dateVm = new ScheduleViewModel(dateSchedule, new LoginFake(() => { }), new ReminderFake(), dateSettings);
        await dateVm.Initialization;
        Check(dateVm.ShowScheduleDates && dateVm.Courses.All(c => c.HasWeekDate) && dateSettings.Writes == 0,
            "Dates default to visible without writing a preference during initialization");
        dateVm.SelectedDayItem = dateVm.AllDayItems.Single(d => d.Day.Equals("RABU", StringComparison.OrdinalIgnoreCase));
        string selectedDay = dateVm.SelectedDay;
        dateVm.SetWeekLayoutCommand.Execute(null);
        int dataCalls = dateSchedule.DataCalls, metadataCalls = dateSchedule.MetadataCalls;
        Check(!dateVm.AreScheduleDatesHidden, "Visible dates do not select the Hide dates option");
        dateVm.HideDatesCommand.Execute(null);
        Check(dateVm.AreScheduleDatesHidden, "Hide dates selects only the hidden state");
        Check(dateVm.Courses.All(c => !c.HasWeekDate && c.DayDisplay == c.Day)
            && dateVm.CoursesByDay.All(g => !g.HasWeekDate) && dateVm.AllDayItems.All(d => d.DisplayLabel == d.Day),
            "Hiding dates updates List, Table, Week and Timeline day labels together");
        Check(dateVm.SelectedDay == selectedDay && dateVm.IsWeekLayout, "Changing date visibility preserves the selected day and layout");
        Check(dateSettings.Hidden && dateSettings.Writes == 1, "Date visibility is saved as a normal display preference");
        Check(dateSchedule.DataCalls == dataCalls && dateSchedule.MetadataCalls == metadataCalls,
            "Changing date visibility does not refresh schedule data or academic years");
        var reloadedDates = new ScheduleViewModel(new ScheduleFake { Courses = DateCourses() }, new LoginFake(() => { }), new ReminderFake(), dateSettings);
        await reloadedDates.Initialization;
        Check(!reloadedDates.ShowScheduleDates && reloadedDates.Courses.All(c => !c.HasWeekDate), "Hidden dates remain hidden when a new page is created");
        dateSchedule.NetworkAvailable = false;
        dateVm.ShowDatesCommand.Execute(null);
        Check(dateVm.Courses.All(c => c.HasWeekDate) && !dateSettings.Hidden && dateSettings.Writes == 2,
            "Dates can be shown again without an internet connection");
        Check(dateSchedule.DataCalls == dataCalls && dateSchedule.MetadataCalls == metadataCalls && dateVm.SelectedDay == selectedDay,
            "Showing dates again preserves selection and still makes no academic request");
        Console.WriteLine($"Verified {_checks} academic refresh checks without reading or changing user data.");
    }

    private static List<AcademicYearOption> Periods() =>
    [
        new() { Value = "2526/2", Text = "Previous", YearCode = "2526", SemesterCode = "2" },
        new() { Value = "2627/1", Text = "Current", YearCode = "2627", SemesterCode = "1", IsSelected = true }
    ];

    private static List<CourseItem> DateCourses() => [
        new() { Day = "SENIN", Time = "08:30 - 10:30", TimeStart = "08:30", TimeEnd = "10:30", CourseCode = "EX1", CourseName = "Example" },
        new() { Day = "RABU", Time = "10:30 - 12:30", TimeStart = "10:30", TimeEnd = "12:30", CourseCode = "EX2", CourseName = "Example two" }
    ];

    private sealed class DateSettingsFake : ILocalSettingsService
    {
        public bool Hidden { get; private set; }
        public int Writes { get; private set; }
        public Task<T?> ReadSettingAsync<T>(string key)
        {
            if (key != "HideScheduleDates" || typeof(T) != typeof(bool)) throw new InvalidOperationException("Unexpected preference read.");
            return Task.FromResult((T?)(object)Hidden);
        }
        public Task SaveSettingAsync<T>(string key, T? value)
        {
            if (key != "HideScheduleDates" || value is not bool hidden) throw new InvalidOperationException("Unexpected preference write.");
            Hidden = hidden;
            Writes++;
            return Task.CompletedTask;
        }
        public Task<T?> ReadProtectedSettingAsync<T>(string key) => throw new NotSupportedException();
        public Task SaveProtectedSettingAsync<T>(string key, T? value) => throw new NotSupportedException();
    }

    private sealed class LoginFake(Action signIn) : IBrowserLoginService
    {
        public int Count { get; private set; }
        public bool IsRunning => false;
        public bool HasSavedCredentials => true;
        public Task<bool> StartLoginAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<bool> TrySilentLoginAsync(CancellationToken cancellationToken = default)
        {
            Count++;
            signIn();
            return Task.FromResult(true);
        }
        public void ClearCredentials() => throw new NotSupportedException();
    }

    private sealed class ReminderFake : IClassReminderService
    {
        public Task<ClassReminderSettings> GetSettingsAsync() => Task.FromResult(new ClassReminderSettings());
        public Task SaveSettingsAsync(ClassReminderSettings settings) => Task.CompletedTask;
        public Task RescheduleAsync(IEnumerable<CourseItem> courses) => Task.CompletedTask;
        public void ClearScheduledReminders() { }
    }

    private sealed class ScheduleFake : IScheduleService
    {
        public List<CourseItem> Courses { get; set; } = [];
        public bool Authenticated { get; set; } = true;
        public bool NetworkAvailable { get; set; } = true;
        public TaskCompletionSource? MetadataPause { get; set; }
        public int MetadataCalls { get; private set; }
        public int DataCalls { get; private set; }
        public string RequestedPeriod { get; private set; } = "";
        private string _year = "2627", _semester = "1";
        public bool IsServerRunning => true;
        public bool HasSavedSession => true;
        public bool HasCachedSchedule => true;
        public bool IsNetworkAvailable() => NetworkAvailable;
        public Task StartServerAsync() => Task.CompletedTask;
        public Task StopServerAsync() => Task.CompletedTask;
        public void ClearSession() => throw new NotSupportedException();
        public (string?, string?) GetSavedAcademicYear() => (_year, _semester);
        public void SaveAcademicYear(string yearCode, string semesterCode) => (_year, _semester) = (yearCode, semesterCode);
        public Task<SessionValidationResult> ValidateSessionAsync() => Task.FromResult(SessionValidationResult.Valid);
        public async Task<List<AcademicYearOption>> FetchAcademicYearsAsync()
        {
            MetadataCalls++;
            if (MetadataPause != null) await MetadataPause.Task;
            return Authenticated && NetworkAvailable ? Periods() : [];
        }
        public ScheduleResponse? GetCachedSchedule() => new()
        {
            StudentId = "test", AcademicYear = $"{_year}/{_semester}", FetchTime = "cached", Courses = Courses
        };
        public Task<ScheduleResponse?> GetLiveScheduleAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            DataCalls++;
            RequestedPeriod = $"{_year}/{_semester}";
            var result = GetCachedSchedule()!;
            result.FetchTime = "live";
            return Task.FromResult<ScheduleResponse?>(result);
        }
        public Task<ScheduleResponse?> GetScheduleAsync() => GetLiveScheduleAsync(default);
        public Task<ScheduleResponse?> GetScheduleAsync(CancellationToken ct) => GetLiveScheduleAsync(ct);
    }

    private sealed class AttendanceFake : IAttendanceService
    {
        public bool Authenticated { get; set; } = true;
        public TaskCompletionSource? MetadataPause { get; set; }
        public int MetadataCalls { get; private set; }
        public int DataCalls { get; private set; }
        public string? RequestedPeriod { get; private set; }
        public bool HasCachedAttendance => true;
        public async Task<List<AcademicYearOption>> FetchAvailableSemestersAsync(CancellationToken ct = default)
        {
            MetadataCalls++;
            if (MetadataPause != null) await MetadataPause.Task.WaitAsync(ct);
            return Authenticated ? Periods() : [];
        }
        public Task<AttendanceResponse?> GetAttendanceAsync(string? schoolYear = null, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            DataCalls++;
            RequestedPeriod = schoolYear;
            return Task.FromResult<AttendanceResponse?>(new() { AcademicYear = schoolYear ?? "", Courses = [], Summary = new() });
        }
        public AttendanceResponse? GetCachedAttendance() => null;
        public Task<AttendanceCourseDetail?> GetCourseDetailAsync(int courseId, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
