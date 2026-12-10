using System.Globalization;
using System.Text.RegularExpressions;

namespace VerbaFabula.Core;

internal static class SceneValidation
{
    private static readonly string[] GregorianMonths =
    [
        "Gennaio", "Febbraio", "Marzo", "Aprile", "Maggio", "Giugno",
        "Luglio", "Agosto", "Settembre", "Ottobre", "Novembre", "Dicembre"
    ];

    internal static SceneState Validate(SceneState? scene, SceneState? previous, SettingInfo setting, bool opening)
    {
        if (scene is null)
            throw new InvalidDataException("Manca lo stato della scena risolta.");
        if (!Regex.IsMatch(scene.LocationId, @"\A[a-z0-9]+(?:-[a-z0-9]+)*\z"))
            throw new InvalidDataException("Il Game Master ha restituito un identificatore luogo non valido.");
        if (string.IsNullOrWhiteSpace(scene.LocationName) || string.IsNullOrWhiteSpace(scene.Weather))
            throw new InvalidDataException("Lo stato della scena deve indicare il luogo preciso e il meteo esterno.");
        if (scene.Day < 1 || string.IsNullOrWhiteSpace(scene.Month))
            throw new InvalidDataException("Il Game Master ha restituito una data di gioco non valida.");
        if (!TimeOnly.TryParseExact(scene.Time, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            || scene.Time != time.ToString("HH:mm", CultureInfo.InvariantCulture))
            throw new InvalidDataException("L'ora di gioco deve essere valida e nel formato HH:mm sulle 24 ore.");
        if (opening && setting.StartYear is int startYear && scene.Year != startYear)
            throw new InvalidDataException($"L'anno della prima scena deve essere {startYear}.");
        if (opening && scene.LocationId != setting.StartLocation)
            throw new InvalidDataException("La prima scena deve svolgersi nel luogo iniziale dell'ambientazione.");

        var monthName = scene.Month.Trim();
        bool gregorian = string.Equals(setting.Calendar, "gregorian", StringComparison.OrdinalIgnoreCase);
        if (gregorian)
        {
            int month = GregorianMonthNumber(monthName);
            if (month == 0 || scene.Year is < 1 or > 9999 || scene.Day > DateTime.DaysInMonth(scene.Year, month))
                throw new InvalidDataException("Il Game Master ha restituito una data gregoriana non valida.");
            monthName = GregorianMonths[month - 1];
        }

        scene = scene with { Month = monthName, LocationName = scene.LocationName.Trim(), Weather = scene.Weather.Trim() };
        if (previous is not null && IsEarlier(scene, previous, gregorian))
            throw new InvalidDataException("La data e l'ora di gioco non possono precedere la scena salvata.");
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

    private static int GregorianMonthNumber(string name) =>
        Array.FindIndex(GregorianMonths, month => month.Equals(name, StringComparison.OrdinalIgnoreCase)) + 1;
}
