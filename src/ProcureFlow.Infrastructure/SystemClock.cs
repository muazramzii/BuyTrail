namespace ProcureFlow.Infrastructure;

/// <summary>Real time, except inside a <see cref="Freeze"/> scope. The demo seeder uses that to build dated history.</summary>
public sealed class SystemClock : TimeProvider
{
    private static readonly AsyncLocal<DateTimeOffset?> Frozen = new();

    public override DateTimeOffset GetUtcNow() => Frozen.Value ?? base.GetUtcNow();

    public static IDisposable Freeze(DateTimeOffset instant)
    {
        var previous = Frozen.Value;
        Frozen.Value = instant.ToUniversalTime();
        return new Scope(previous);
    }

    private sealed class Scope(DateTimeOffset? previous) : IDisposable
    {
        public void Dispose() => Frozen.Value = previous;
    }
}
