using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;

namespace TransitDesk.Domain;

public sealed record PublicItem(int Id, string Category, string Station, DateOnly FoundOn);
public sealed record StaffItem(int Id, string Category, string Station, DateOnly FoundOn, string Evidence);
public sealed record InventoryItem(int Id, string Category, string Station, DateOnly FoundOn, bool Claimed);
public sealed record StaffReport(int Id, string Category, string Station, DateOnly LostOn, string State);
public sealed record ReportDetails(StaffReport Summary, string Email, string Evidence);
public sealed record TrackedReport(string Category, string State);
public sealed record ClaimDecision(string Decision, string Note, string StaffEmail, int? ItemId, DateTime RecordedAt);
public sealed record StaffAccount(int Id, string Email, string PasswordHash);
public sealed record FoundSubmission(string Category, string Station, DateOnly FoundOn, string Evidence);
public sealed record ReportSubmission(string Category, string Station, DateOnly LostOn, string Email, string Evidence);
public enum DecisionOutcome { Recorded, ReportUnavailable, ItemUnavailable }

public sealed class CaseInputException(string key) : Exception(key)
{
    public string Key { get; } = key;
}

public static class CaseRules
{
    public static IReadOnlyList<string> Categories { get; } = ["bag", "electronics", "clothing", "keys", "other"];
    public static IReadOnlyList<string> Stations { get; } = ["kadikoy", "uskudar", "yenikapi", "sogutlucesme", "bakirkoy"];
    public static IReadOnlyList<string> States { get; } = ["open", "approved", "closed"];
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    public static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Istanbul));
    public static DateOnly IstanbulDay(DateTime utc) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Istanbul));

    public static DateOnly RequireDate(DateOnly? date, DateOnly today)
    {
        if (date is not DateOnly value || value > today || value < today.AddMonths(-12))
            throw new CaseInputException("invalid_date");
        return value;
    }

    public static FoundSubmission Validate(FoundSubmission item, DateOnly today) => new(
        Choice(item.Category, Categories), Choice(item.Station, Stations), RequireDate(item.FoundOn, today),
        RequireText(item.Evidence, 8, 1200));

    public static ReportSubmission Validate(ReportSubmission report, DateOnly today) => new(
        Choice(report.Category, Categories), Choice(report.Station, Stations), RequireDate(report.LostOn, today),
        NormalizeEmail(report.Email), RequireText(report.Evidence, 8, 1200));

    public static string NormalizeEmail(string? value)
    {
        var email = value?.Trim().ToLowerInvariant() ?? "";
        if (email.Length > 254 || !new EmailAddressAttribute().IsValid(email) || email.Any(char.IsWhiteSpace))
            throw new CaseInputException("invalid_email");
        return email;
    }

    public static string RequireText(string? value, int min, int max)
    {
        var text = value?.Trim() ?? "";
        if (text.Length < min || text.Length > max)
            throw new CaseInputException("invalid_text");
        return text;
    }

    private static string Choice(string? value, IReadOnlyList<string> choices) =>
        value is not null && choices.Contains(value) ? value : throw new CaseInputException("invalid_choice");
}

public static class TrackingCode
{
    public static string Create() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    public static bool TryHash(string? code, out byte[] hash)
    {
        hash = [];
        var normalized = code?.Trim().Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
        if (normalized is null || normalized.Length != 32 || normalized.Any(character => !Uri.IsHexDigit(character)))
            return false;
        hash = SHA256.HashData(Encoding.ASCII.GetBytes(normalized));
        return true;
    }
}
