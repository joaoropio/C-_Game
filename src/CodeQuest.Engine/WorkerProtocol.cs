using System.Text.Json;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// What the server sends the runner process on stdin: the compiled assembly and where the player's lines are.
internal sealed record WorkerRequest(byte[] Assembly, byte[] Pdb, int PlayerLineOffset, int PlayerLineCount);

// What the runner sends back on stdout, as JSON: the result, or the message of an engine/content bug (kept loud).
internal sealed record WorkerReply(RunResult? Result, string? EngineError);

internal static class WorkerProtocol
{
    // The first byte the runner writes, once it has read the request and before the spell starts.
    public const byte Started = 1;

    public static void WriteRequest(Stream stream, WorkerRequest request)
    {
        using var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        writer.Write(request.PlayerLineOffset);
        writer.Write(request.PlayerLineCount);
        WriteBlock(writer, request.Assembly);
        WriteBlock(writer, request.Pdb);
    }

    public static WorkerRequest ReadRequest(Stream stream)
    {
        using var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        var offset = reader.ReadInt32();
        var count = reader.ReadInt32();
        var assembly = ReadBlock(reader);
        var pdb = ReadBlock(reader);
        return new WorkerRequest(assembly, pdb, offset, count);
    }

    public static WorkerReply? ReadReply(byte[] output)
    {
        try
        {
            return JsonSerializer.Deserialize<WorkerReply>(output);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static void WriteReply(Stream stream, WorkerReply reply) => JsonSerializer.Serialize(stream, reply);

    private static void WriteBlock(BinaryWriter writer, byte[] bytes)
    {
        writer.Write(bytes.Length);
        writer.Write(bytes);
    }

    private static byte[] ReadBlock(BinaryReader reader) => reader.ReadBytes(reader.ReadInt32());
}
