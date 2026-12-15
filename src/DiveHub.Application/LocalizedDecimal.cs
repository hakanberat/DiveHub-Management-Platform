using System.Globalization;

namespace DiveHub.Application;

public static class LocalizedDecimal
{
    private const NumberStyles InputStyles =
        NumberStyles.AllowLeadingWhite |
        NumberStyles.AllowTrailingWhite |
        NumberStyles.AllowLeadingSign |
        NumberStyles.AllowDecimalPoint;

    public static string Format(
        decimal value,
        CultureInfo culture,
        string format = "0.##") =>
        value.ToString(format, culture);

    public static string? Format(
        decimal? value,
        CultureInfo culture,
        string format = "0.##") =>
        value?.ToString(format, culture);

    public static bool TryParse(
        string? value,
        CultureInfo culture,
        out decimal result)
    {
        if (decimal.TryParse(value, InputStyles, culture, out result))
            return true;

        return !Equals(culture, CultureInfo.InvariantCulture) &&
            decimal.TryParse(value, InputStyles, CultureInfo.InvariantCulture, out result);
    }
}
