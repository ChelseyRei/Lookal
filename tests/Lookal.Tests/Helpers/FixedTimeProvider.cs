namespace Lookal.Tests.Helpers;

// fake timeprovider pra kontrolado ung utc time sa unit tests (di na need mag-sleep pra sa 30-min, 5-min, at 24-hr boundaries)
public sealed class FixedTimeProvider : TimeProvider
{
    private DateTimeOffset _utcNow;

    public FixedTimeProvider(DateTime utcNow)
    {
        var normalized = utcNow.Kind == DateTimeKind.Utc
            ? utcNow
            : DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        _utcNow = new DateTimeOffset(normalized, TimeSpan.Zero);
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
}
