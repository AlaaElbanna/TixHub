namespace TixHub.IntegrationTests;

/// <summary>The real clock, which a test can move forward for a moment.</summary>
public sealed class TestClock : TimeProvider
{
    private TimeSpan _offset;

    public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + _offset;

    public async Task AtAsync(DateTimeOffset time, Func<Task> act)
    {
        _offset = time - base.GetUtcNow();
        try
        {
            await act();
        }
        finally
        {
            // Back to real time, so that access tokens issued later are valid.
            _offset = TimeSpan.Zero;
        }
    }
}
