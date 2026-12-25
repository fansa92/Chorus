using Chorus.Core;
using Xunit;

namespace Chorus.Core.Tests;

public class CoreRestartPolicyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 25, 11, 0, 0, TimeSpan.FromHours(8));

    [Fact]
    public void Backs_Off_And_Stops_After_Max_Attempts()
    {
        var policy = new CoreRestartPolicy();
        var delays = new List<TimeSpan>();
        for (var i = 0; i < CoreRestartPolicy.MaxAttempts; i++)
        {
            policy.OnStarted(T0);
            Assert.True(policy.TryScheduleRestart(T0.AddSeconds(1), out var delay, out var attempt));
            Assert.Equal(i + 1, attempt);
            delays.Add(delay);
        }
        Assert.Equal(
            [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15)],
            delays);

        policy.OnStarted(T0);
        Assert.False(policy.TryScheduleRestart(T0.AddSeconds(1), out _, out _));
    }

    [Fact]
    public void Stable_Run_Resets_Attempts()
    {
        var policy = new CoreRestartPolicy();
        policy.OnStarted(T0);
        Assert.True(policy.TryScheduleRestart(T0.AddSeconds(1), out _, out _));
        Assert.Equal(1, policy.Attempts);

        policy.OnStarted(T0);
        Assert.True(policy.TryScheduleRestart(
            T0 + CoreRestartPolicy.StableAfter, out var delay, out var attempt));
        Assert.Equal(1, attempt);
        Assert.Equal(TimeSpan.FromSeconds(2), delay);
    }

    [Fact]
    public void Manual_Reset_Clears_Attempts()
    {
        var policy = new CoreRestartPolicy();
        policy.OnStarted(T0);
        Assert.True(policy.TryScheduleRestart(T0.AddSeconds(1), out _, out _));
        policy.Reset();
        Assert.Equal(0, policy.Attempts);
    }
}
