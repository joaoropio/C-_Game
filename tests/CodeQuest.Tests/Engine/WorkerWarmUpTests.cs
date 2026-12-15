using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

public class WorkerWarmUpTests
{
    // A warm-up spell that the checks reject or the compiler refuses warms nothing, and nobody would notice.
    [Fact]
    public void WarmUp_EverySpellCompilesAndRuns() => Assert.Equal(0, WorkerHost.WarmUp());
}
