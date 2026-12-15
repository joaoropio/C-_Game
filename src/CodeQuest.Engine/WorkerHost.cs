using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// The runner process: everything about the player's text happens here (precheck, parse, static checks, statement
// count, compile and run), so a stack overflow or an endless loop anywhere in it ends this process, never the server's.
// It serves requests until the server closes its stdin; the server may close it after one request or keep the
// process for the next one.
public static class WorkerHost
{
    // The server kills a run after its limits; this only ends a worker whose server died in the middle of a request.
    private static readonly TimeSpan OrphanLimit = TimeSpan.FromSeconds(15);

    // Roslyn's parser and binder recurse once per nesting level, so reading the spell gets a large stack.
    private const int CompileStackBytes = 256 * 1024 * 1024;

    private static readonly PlayerCompiler Compiler = new();

    // Spells the runner reads and runs before it says it is ready: they cover the commonly used checks, rewriters and
    // language features, so the first real spell does not pay for JIT-compiling them while a player waits.
    private static readonly RunRequest[] WarmUpRequests =
    [
        new(
            "public static class Spell\n{\n    public static int Twice(int x)\n    {\n        //{{PLAYER_CODE}}\n    }\n}",
            "var list = new List<int> { x, 2 };\nforeach (var n in list) { x += n; }\nwhile (x > 100) { x--; }\nreturn list.Where(n => n > 0).Select(n => n * 2).Sum() + x;",
            WarmUpValidation("Spell.Twice(1).ToString()"),
            World: 1),
        new(
            "// {{PLAYER_CODE}}",
            WarmUpFileSpell,
            WarmUpValidation("new Flask<int>().Describe(3)"),
            World: 4),
    ];

    private const string WarmUpFileSpell = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        record Point(int X, int Y);
        class Flask<T> where T : notnull
        {
            private readonly List<T> _items = new();
            public string Describe(object? o) => o switch { int n when n > 1 => $"big {n}", string s => s, Point(var x, _) => "p" + x, null => "none", _ => "other" };
            public int Sum(IEnumerable<int> xs) => xs.Where(a => a > 0).Select(a => a * 2).OrderBy(a => a).Concat(Enumerable.Repeat(1, 2)).Sum();
        }
        """;

    private static string WarmUpValidation(string actual) => $$"""
        public static class Validation
        {
            public static global::System.Collections.Generic.IEnumerable<(string Case, string Expected, string Actual)> Run()
            {
                yield return ("warm-up", "x", {{actual}});
            }
        }
        """;

    public static int Run(Stream input, Stream output)
    {
        // Console writes by the player go nowhere: stdout carries the reply and nothing else.
        Console.SetOut(TextWriter.Null);
        WarmUp();
        output.WriteByte(WorkerProtocol.Ready);
        output.Flush();
        while (WorkerProtocol.ReadRequest(input) is { } request)
        {
            using var watchdog = new Timer(_ => Environment.Exit(1), null, OrphanLimit, Timeout.InfiniteTimeSpan);
            output.WriteByte(WorkerProtocol.Started);
            output.Flush();
            var stage = OnItsOwnThread(() => ReadSpell(request), CompileStackBytes);
            output.WriteByte(WorkerProtocol.Compiled);
            output.Flush();

            // A dedicated thread with the default stack, so the player's stack budget is the same on every run.
            var reply = stage.Spell is { } spell ? OnItsOwnThread(() => Execute(spell), 0) : stage.Reply!;
            WorkerProtocol.WriteReply(output, reply);
        }

        return 0;
    }

    // Loading Roslyn and JIT-compiling the compiler takes over a second: do it before the first request, with a small
    // spells that go through the checks, the compile and the run.
    private static void WarmUp()
    {
        foreach (var request in WarmUpRequests)
        {
            if (OnItsOwnThread(() => ReadSpell(request), CompileStackBytes).Spell is { } spell)
            {
                OnItsOwnThread(() => Execute(spell), 0);
            }
        }
    }

    private sealed record SpellStage(WorkerReply? Reply, CompiledSpell? Spell);

    private static SpellStage ReadSpell(RunRequest request)
    {
        try
        {
            if (PlayerCodePrecheck.Check(request.PlayerCode) is { } rejectedEarly)
            {
                return Answer(rejectedEarly);
            }

            var outcome = Compiler.Compile(request);
            if (outcome.Rejected is not null)
            {
                return Answer(outcome.Rejected);
            }

            if (outcome.Assembly is null || outcome.Pdb is null)
            {
                return Answer(new CompilationFailed(outcome.Errors));
            }

            return new SpellStage(
                null,
                new CompiledSpell(
                    outcome.Assembly,
                    outcome.Pdb,
                    outcome.PlayerLineOffset,
                    outcome.PlayerLineCount,
                    StatementCounter.Count(request.PlayerCode, outcome.Scope)));
        }
        catch (Exception exception)
        {
            // The player's own failures are classified; what reaches here is a fault of the engine or the level.
            return new SpellStage(new WorkerReply(null, exception.Message), null);
        }
    }

    private static SpellStage Answer(RunResult result) => new(new WorkerReply(result, null), null);

    private static WorkerReply Execute(CompiledSpell spell)
    {
        try
        {
            return new WorkerReply(PlayerExecutor.Execute(spell), null);
        }
        catch (Exception exception)
        {
            return new WorkerReply(null, exception.Message);
        }
    }

    private static T OnItsOwnThread<T>(Func<T> work, int stackBytes)
    {
        T result = default!;
        var thread = new Thread(() => result = work(), stackBytes);
        thread.Start();
        thread.Join();
        return result;
    }
}
