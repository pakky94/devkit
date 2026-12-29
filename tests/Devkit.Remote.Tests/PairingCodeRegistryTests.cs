using Devkit.Remote;

namespace Devkit.Remote.Tests;

public sealed class PairingCodeRegistryTests
{
    [Fact]
    public void IssuedCodeIsRandomSingleUseAndExpires()
    {
        var clock = new TestClock(DateTimeOffset.Parse("2026-12-28T12:00:00Z"));
        var registry = new PairingCodeRegistry(clock);

        var first = registry.Issue();
        var second = registry.Issue();

        Assert.NotEqual(first.Value, second.Value);
        Assert.Equal(clock.GetUtcNow().AddMinutes(5), first.ExpiresAt);
        Assert.True(registry.TryConsume(first.Value));
        Assert.False(registry.TryConsume(first.Value));

        var expired = registry.Issue();
        clock.Advance(TimeSpan.FromMinutes(5));
        Assert.False(registry.TryConsume(expired.Value));
        Assert.False(registry.TryConsume("not a pairing code"));
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        internal void Advance(TimeSpan amount) => _now += amount;
    }
}
