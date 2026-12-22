namespace ProcureFlow.Application.Common;

/// <summary>Business dates follow Kuala Lumpur time. Timestamps are stored in UTC.</summary>
public static class BusinessClock
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(8);

    public static DateOnly ToBusinessDate(this DateTimeOffset instant) => DateOnly.FromDateTime(instant.ToOffset(Offset).DateTime);
    public static DateTimeOffset StartOfDayUtc(this DateOnly date) => new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), Offset).ToUniversalTime();
}
