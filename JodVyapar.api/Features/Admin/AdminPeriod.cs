using FluentValidation;

namespace JodVyapar.Api.Features.Admin;

/// <summary>
/// ?from=yyyy-MM-dd&amp;to=yyyy-MM-dd for the metrics. Whole days in India time (IST, UTC+5:30), both inclusive.
/// Defaults to the last 30 days including today. At most 366 days.
/// </summary>
public class AdminPeriodQuery
{
    public const int MaxDays = 366;
    public const int DefaultDays = 30;

    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }

    public AdminPeriod Resolve()
    {
        var to = To ?? AdminPeriod.TodayInIndia();
        var from = From ?? to.AddDays(-(DefaultDays - 1));
        return new AdminPeriod(from, to);
    }
}

public sealed class AdminPeriodQueryValidator : AbstractValidator<AdminPeriodQuery>
{
    public AdminPeriodQueryValidator() => AdminPeriodRules.Add(this);
}

public static class AdminPeriodRules
{
    public static void Add<T>(AbstractValidator<T> validator)
        where T : AdminPeriodQuery
    {
        validator.RuleFor(q => q.To)
            .Must((q, _) => q.Resolve().From <= q.Resolve().To).WithMessage("The start date can't be after the end date.");
        validator.RuleFor(q => q.From)
            .Must((q, _) => q.Resolve().Days <= AdminPeriodQuery.MaxDays).WithMessage($"Please choose at most {AdminPeriodQuery.MaxDays} days.")
            .When(q => q.Resolve().From <= q.Resolve().To);
    }
}

/// <summary>A resolved period: IST days <see cref="From"/>..<see cref="To"/> and the matching UTC instants [Start, End).</summary>
public readonly record struct AdminPeriod(DateOnly From, DateOnly To)
{
    public static readonly TimeSpan IndiaOffset = TimeSpan.FromHours(5.5);

    /// <summary>Minutes from UTC to IST, for SQL bucketing (DATEADD(minute, 330, ...)).</summary>
    public const int IndiaOffsetMinutes = 330;

    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>Midnight IST at the start of <see cref="From"/>, in UTC.</summary>
    public DateTime Start => From.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - IndiaOffset;

    /// <summary>Midnight IST after <see cref="To"/>, in UTC (exclusive).</summary>
    public DateTime End => To.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc) - IndiaOffset;

    /// <summary>The same number of days immediately before this period.</summary>
    public AdminPeriod Previous => new(From.AddDays(-Days), From.AddDays(-1));

    public static DateOnly TodayInIndia() => DateOnly.FromDateTime(DateTime.UtcNow + IndiaOffset);
}

/// <summary>Machine-readable "code" values on admin 409 responses.</summary>
public static class AdminErrorCodes
{
    public const string CannotSuspendAdmin = "CANNOT_SUSPEND_ADMIN";
    public const string ReportResolved = "REPORT_RESOLVED";
    public const string CategoryNameTaken = "CATEGORY_NAME_TAKEN";
    public const string CategoryParentInvalid = "CATEGORY_PARENT_INVALID";
    public const string ProductDeleted = "PRODUCT_DELETED";
}
