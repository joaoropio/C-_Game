using CodeQuest.Engine;

namespace CodeQuest.Tests.Engine;

// What the server makes of the bytes a runner writes: garbage must be reported at once, never waited out as a time-out.
public class OutOfProcessProtocolTests
{
    private static OutOfProcessExecutor.RunnerOutput Read(params byte[] bytes) =>
        OutOfProcessExecutor.ReadReply(new MemoryStream(bytes), new TaskCompletionSource());

    [Fact]
    public void ServerBusy_TravelsAsAReply()
    {
        var wire = new MemoryStream();
        WorkerProtocol.WriteReply(wire, new WorkerReply(new CodeQuest.Core.Running.ServerBusy(), null));

        var reply = WorkerProtocol.ReadReply(wire.ToArray()[4..]);

        Assert.IsType<CodeQuest.Core.Running.ServerBusy>(reply!.Result);
    }

    [Fact]
    public void ReadReply_SecondByteIsNotAMarker_IsGarbled() =>
        Assert.True(Read(WorkerProtocol.Started, 9, 0, 0, 0, 0).Garbled);

    [Fact]
    public void ReadReply_NegativeFrameLength_IsGarbled() =>
        Assert.True(Read(WorkerProtocol.Started, WorkerProtocol.Compiled, 0xFF, 0xFF, 0xFF, 0xFF).Garbled);

    [Fact]
    public void ReadReply_EndsAfterTheMarkers_IsADeathNotGarbage()
    {
        var output = Read(WorkerProtocol.Started, WorkerProtocol.Compiled);

        Assert.True(output.Started);
        Assert.False(output.Garbled);
        Assert.Null(output.Body);
    }

    [Fact]
    public void ReadReply_NothingWritten_NeverStarted() =>
        Assert.False(Read().Started);

    [Fact]
    public void ReadReply_FrameBiggerThanTheCap_IsTooBigWithoutReadingIt() =>
        Assert.True(Read(WorkerProtocol.Started, WorkerProtocol.Compiled, 0, 0, 0, 0x7F).TooBig);
}
