using TransitDesk.Domain;
using TransitDesk.Presentation;
using Xunit;

namespace TransitDesk.Tests;

public sealed class CaseRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);

    [Fact]
    public void Report_normalizes_contact_and_evidence()
    {
        var result = CaseRules.Validate(new ReportSubmission("bag", "kadikoy", Today, " Staff@Example.Test ", "  Canvas handle  "), Today);
        Assert.Equal("staff@example.test", result.Email);
        Assert.Equal("Canvas handle", result.Evidence);
    }

    [Theory]
    [InlineData("phone", "kadikoy", "owner@example.test", "Private detail", "invalid_choice")]
    [InlineData("bag", "outside", "owner@example.test", "Private detail", "invalid_choice")]
    [InlineData("bag", "kadikoy", "not an email", "Private detail", "invalid_email")]
    [InlineData("bag", "kadikoy", "owner@example.test", "short", "invalid_text")]
    public void Invalid_report_input_has_a_localized_error_key(string category, string station, string email, string evidence, string expected)
    {
        var error = Assert.Throws<CaseInputException>(() =>
            CaseRules.Validate(new ReportSubmission(category, station, Today, email, evidence), Today));
        Assert.Equal(expected, error.Key);
        Assert.NotEqual(Copy.Text("en", expected), Copy.Text("tr", expected));
    }

    [Fact]
    public void Dates_include_the_earliest_supported_day_and_reject_future_or_missing_values()
    {
        Assert.Equal(Today.AddMonths(-12), CaseRules.RequireDate(Today.AddMonths(-12), Today));
        Assert.Throws<CaseInputException>(() => CaseRules.RequireDate(Today.AddDays(1), Today));
        Assert.Throws<CaseInputException>(() => CaseRules.RequireDate(Today.AddMonths(-12).AddDays(-1), Today));
        Assert.Throws<CaseInputException>(() => CaseRules.RequireDate(null, Today));
        Assert.Equal(Today, CaseRules.IstanbulDay(new DateTime(2026, 12, 11, 22, 0, 0)));
    }

    [Fact]
    public void Tracking_normalizes_copied_codes_and_rejects_wrong_syntax()
    {
        var code = TrackingCode.Create();
        Assert.NotEqual(code, TrackingCode.Create());
        Assert.True(TrackingCode.TryHash(code, out var original));
        Assert.True(TrackingCode.TryHash(" " + code.Insert(8, "-").ToLowerInvariant() + " ", out var alternate));
        Assert.Equal(32, original.Length);
        Assert.Equal(original, alternate);
        Assert.False(TrackingCode.TryHash(new string('Z', 32), out _));
        Assert.False(TrackingCode.TryHash(new string('A', 31), out _));
        Assert.False(TrackingCode.TryHash(null, out _));
    }
}
