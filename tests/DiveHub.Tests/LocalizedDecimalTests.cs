using System.Globalization;
using DiveHub.Application;

namespace DiveHub.Tests;

public sealed class LocalizedDecimalTests
{
    [Theory]
    [InlineData("tr-TR", "18,5")]
    [InlineData("en-US", "18.5")]
    public void Format_uses_requested_culture(string cultureName, string expected)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);

        Assert.Equal(expected, LocalizedDecimal.Format(18.5m, culture));
    }

    [Theory]
    [InlineData("tr-TR", "18,50")]
    [InlineData("en-US", "18.50")]
    public void TryParse_accepts_decimal_separator_for_requested_culture(
        string cultureName,
        string value)
    {
        var parsed = LocalizedDecimal.TryParse(
            value,
            CultureInfo.GetCultureInfo(cultureName),
            out var result);

        Assert.True(parsed);
        Assert.Equal(18.5m, result);
    }

    [Fact]
    public void TryParse_accepts_legacy_invariant_value_in_turkish_without_treating_dot_as_group_separator()
    {
        var parsed = LocalizedDecimal.TryParse(
            "18.50",
            CultureInfo.GetCultureInfo("tr-TR"),
            out var result);

        Assert.True(parsed);
        Assert.Equal(18.5m, result);
    }

    [Theory]
    [InlineData("tr-TR", "1.234,56")]
    [InlineData("en-US", "1,234.56")]
    public void TryParse_rejects_group_separators_in_form_input(
        string cultureName,
        string value)
    {
        Assert.False(LocalizedDecimal.TryParse(
            value,
            CultureInfo.GetCultureInfo(cultureName),
            out _));
    }
}
