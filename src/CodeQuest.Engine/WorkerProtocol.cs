using System.Buffers.Binary;
using System.Text.Json;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// What the runner sends back on stdout, as JSON: the result, or the message of an engine/content bug (kept loud).
// HitMemoryLimit: the run ended in an OutOfMemoryException, so this runner is about to exit and must never be reused.
internal sealed record WorkerReply(
    RunResult? Result, string? EngineError, bool HitMemoryLimit = false, IReadOnlyList<CompletionItem>? Completions = null);

// One frame from the server: a run, or a completion (exactly one is set). Completion answers with Completions in the reply.
internal sealed record WorkerRequest(RunRequest? Run, CompletionRequest? Complete);

// The server sends the runner only the player's text and the level's data (a WorkerRequest: a run or a completion), as one frame on stdin.
// The runner answers with two marker bytes and one frame on stdout; a frame is a 4-byte length and then JSON.
internal static class WorkerProtocol
{
    // Written once, when the runner has loaded and warmed up the compiler and waits for its first request: the server
    // starts its clock for reading a spell only after it, so the start of a runner never counts against that limit.
    public const byte Ready = 3;

    // The first byte the runner writes, once it has read the request: a death before it is the runner being broken.
    public const byte Started = 1;

    // The second byte, once reading and compiling the spell is over (also when it was rejected) and running it starts.
    public const byte Compiled = 2;

    private const int HeaderBytes = sizeof(int);

    public static void WriteRequest(Stream stream, WorkerRequest request) =>
        WriteFrame(stream, JsonSerializer.SerializeToUtf8Bytes(request));

    // Null when the server closed the pipe: the runner is done.
    public static WorkerRequest? ReadRequest(Stream stream) =>
        ReadFrameLength(stream) is { } length
            ? JsonSerializer.Deserialize<WorkerRequest>(ReadFrameBody(stream, length))
            : null;

    public static void WriteReply(Stream stream, WorkerReply reply) =>
        WriteFrame(stream, JsonSerializer.SerializeToUtf8Bytes(reply));

    public static WorkerReply? ReadReply(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<WorkerReply>(body);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Null when the stream ended before a whole header arrived.
    public static int? ReadFrameLength(Stream stream)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        return stream.ReadAtLeast(header, HeaderBytes, throwOnEndOfStream: false) < HeaderBytes
            ? null
            : BinaryPrimitives.ReadInt32LittleEndian(header);
    }

    public static byte[] ReadFrameBody(Stream stream, int length)
    {
        var body = new byte[length];
        stream.ReadExactly(body);
        return body;
    }

    private static void WriteFrame(Stream stream, byte[] body)
    {
        Span<byte> header = stackalloc byte[HeaderBytes];
        BinaryPrimitives.WriteInt32LittleEndian(header, body.Length);
        stream.Write(header);
        stream.Write(body);
        stream.Flush();
    }
}
