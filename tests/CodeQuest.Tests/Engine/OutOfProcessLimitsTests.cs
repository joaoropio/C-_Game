using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// The decision "this phase took too long" is made on what is sampled from the runner; here it is fed by hand.
public class OutOfProcessLimitsTests
{
    private static readonly OutOfProcessExecutor.Limits Limits =
        new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(300));

    private static Task<bool> Wait(Task work, Func<TimeSpan> cpu, Func<bool> exited) =>
        OutOfProcessExecutor.FinishesInTime(work, cpu, exited, TimeSpan.Zero, Limits, CancellationToken.None);

    [Fact]
    public async Task AliveAndOverTheCpuLimit_IsTooSlow() =>
        Assert.False(await Wait(new TaskCompletionSource().Task, () => TimeSpan.FromSeconds(4), () => false));

    // A runner starved of CPU by a busy machine is slow, not stuck, but the backstop still ends a runner that never answers.
    [Fact]
    public async Task AliveWithLittleCpuPastTheWallBackstop_IsTooSlow() =>
        Assert.False(await Wait(new TaskCompletionSource().Task, () => TimeSpan.FromMilliseconds(100), () => false));

    // The runner died (a stack overflow takes a while to print its trace) and its output ends just after: not a time-out, even over the limits.
    [Fact]
    public async Task ExitedRunnerWhoseOutputEndsInTime_IsNeverTooSlow()
    {
        var output = Task.Delay(TimeSpan.FromMilliseconds(150));

        Assert.True(await Wait(output, () => TimeSpan.FromSeconds(30), () => true));
    }

    [Fact]
    public async Task ExitedRunnerWhoseOutputNeverEnds_IsAFaultNotATimeout()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Wait(new TaskCompletionSource().Task, () => TimeSpan.FromSeconds(30), () => true));

        Assert.Contains("exited", exception.Message);
    }
}
