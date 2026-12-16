using System.Globalization;
using OpcUaExporter.UI;
using Xunit;

namespace OpcUaExporter.Tests;

public class ValueFormatterTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("pl-PL")]
    public void DateTime_UsesFixed24HourFormat_RegardlessOfCulture(string culture)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(culture);

            var value = new DateTime(2026, 10, 14, 17, 45, 30, DateTimeKind.Utc);

            Assert.Equal("2026-10-14 17:45:30", ValueFormatter.Format(value));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void DateTime_DropsFractionalSeconds()
    {
        var value = new DateTime(2026, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc);

        Assert.Equal("2026-01-02 03:04:05", ValueFormatter.Format(value));
    }

    [Fact]
    public void DateTimeOffset_IsShownInUtc()
    {
        var value = new DateTimeOffset(2026, 10, 14, 19, 45, 30, TimeSpan.FromHours(2));

        Assert.Equal("2026-10-14 17:45:30", ValueFormatter.Format(value));
    }

    [Fact]
    public void Null_UsesTheGivenPlaceholder()
    {
        Assert.Equal("–", ValueFormatter.Format(null, "–"));
        Assert.Equal(string.Empty, ValueFormatter.Format(null));
    }

    [Fact]
    public void OtherValues_UseTheirOwnText()
    {
        Assert.Equal("42", ValueFormatter.Format(42));
        Assert.Equal("hello", ValueFormatter.Format("hello"));
    }

    [Fact]
    public void Arrays_are_formatted_item_by_item()
    {
        Assert.Equal("[alpha, beta, gamma]", ValueFormatter.Format(new[] { "alpha", "beta", "gamma" }));
        Assert.Equal("[1, 2, 3]", ValueFormatter.Format(new[] { 1, 2, 3 }));
        Assert.Equal("[1.5, null]", ValueFormatter.Format(new object?[] { 1.5, null }));
        Assert.Equal("[2026-01-02 03:04:05]",
            ValueFormatter.Format(new[] { new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc) }));
        Assert.Equal("[]", ValueFormatter.Format(Array.Empty<string>()));
    }

    [Fact]
    public void A_ByteString_is_a_scalar_not_an_array()
    {
        Assert.Equal("AQID", ValueFormatter.Format(new byte[] { 1, 2, 3 }));
        Assert.Null(ValueFormatter.GetArrayItems(new byte[] { 1, 2, 3 }));
    }

    [Fact]
    public void GetArrayItems_returns_the_elements_of_an_array_and_null_otherwise()
    {
        Assert.Equal(new object?[] { "a", "b" }, ValueFormatter.GetArrayItems(new[] { "a", "b" }));
        Assert.Null(ValueFormatter.GetArrayItems("ab"));
        Assert.Null(ValueFormatter.GetArrayItems(null));
    }
}
