using System.Globalization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal static class SceneValidation
{
    internal static readonly string[] GregorianMonths = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "10", "11", "12"];

    internal static bool IsGregorian(string? calendar) =>
        string.Equals(calendar, "gregorian", StringComparison.OrdinalIgnoreCase);

    internal static SceneState Validate(SceneState? scene, SceneState? previous, SettingInfo setting, bool opening)
    {
        if (scene is null)
            throw AppMessage.Invalid("scene.invalid");
        if (!Regex.IsMatch(scene.LocationId, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw AppMessage.Invalid("scene.location");
        if (string.IsNullOrWhiteSpace(scene.LocationName) || string.IsNullOrWhiteSpace(scene.Weather))
            throw AppMessage.Invalid("scene.invalid");
        if (scene.Day < 1 || string.IsNullOrWhiteSpace(scene.Month))
            throw AppMessage.Invalid("scene.date");
        if (!TimeOnly.TryParseExact(scene.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            || scene.Time != time.ToString("HH:mm", CultureInfo.InvariantCulture))
            throw AppMessage.Invalid("scene.time");
        if (opening && setting.StartYear is int startYear && scene.Year != startYear)
            throw AppMessage.Invalid("scene.year", null, ("year", startYear));
        if (opening && scene.LocationId != setting.StartLocation)
            throw AppMessage.Invalid("scene.start");

        bool gregorian = IsGregorian(setting.Calendar);
        if (gregorian)
        {
            int month = GregorianMonthNumber(scene.Month);
            if (month == 0 || scene.Year is < 1 or > 9999 || scene.Day > DateTime.DaysInMonth(scene.Year, month))
                throw AppMessage.Invalid("scene.date");
        }

        scene = scene with { Month = scene.Month.Trim(), LocationName = scene.LocationName.Trim(), Weather = scene.Weather.Trim() };
        if (previous is not null && IsEarlier(scene, previous, gregorian))
            throw AppMessage.Invalid("scene.earlier");
        return scene;
    }

    private static bool IsEarlier(SceneState scene, SceneState previous, bool gregorian)
    {
        if (scene.Year != previous.Year) return scene.Year < previous.Year;
        if (gregorian)
        {
            int month = GregorianMonthNumber(scene.Month);
            int previousMonth = GregorianMonthNumber(previous.Month);
            if (previousMonth != 0 && month != previousMonth) return month < previousMonth;
        }

        // A custom calendar has no configured month ordering.
        if (!scene.Month.Equals(previous.Month, StringComparison.OrdinalIgnoreCase)) return false;
        return scene.Day < previous.Day
            || (scene.Day == previous.Day && string.CompareOrdinal(scene.Time, previous.Time) < 0);
    }

    private static int GregorianMonthNumber(string value) => Array.IndexOf(GregorianMonths, value) + 1;
}
