namespace MyTelU_Launcher.Helpers;

internal static class ScheduleWeekDates
{
    // These are recurring timetable dates for this week, not recorded class occurrences.
    public static DateOnly? ForDay(int mondayBasedDay, DateOnly today, bool isCurrentSemester)
    {
        if (!isCurrentSemester || mondayBasedDay is < 0 or > 6) return null;
        int todayIndex = ((int)today.DayOfWeek + 6) % 7;
        return today.AddDays(mondayBasedDay - todayIndex);
    }
}
