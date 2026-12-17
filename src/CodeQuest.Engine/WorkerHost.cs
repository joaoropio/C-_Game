using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// The runner process: everything about the player's text happens here (precheck, parse, static checks, statement
// count, compile and run), so a stack overflow or an endless loop anywhere in it ends this process, never the server's.
// It serves requests until the server closes its stdin; the server may close it after one request or keep the
// process for the next one.
public static class WorkerHost
{
    // The server kills a run after its limits (reading: up to 60 s of wall-clock, running: up to 30 s); this only ends a worker
    // whose server died in the middle of a request, so it must outlast both of them, with a margin.
    private static readonly TimeSpan OrphanLimit = TimeSpan.FromSeconds(120);

    // Roslyn's parser and binder recurse once per nesting level, so reading the spell gets a large stack.
    private const int CompileStackBytes = 256 * 1024 * 1024;

    private static readonly PlayerCompiler Compiler = new();

    // Spells the runner reads and runs before it says it is ready: one per kind of level (a method body, whole methods in a
    // class, whole types at file level in World 3, and World 4 with generics, records, lambdas that capture a variable,
    // LINQ and events), so the first real spell does not pay for JIT-compiling the checks, rewriters and language
    // features it goes through (that time would come out of the player's 5 s).
    private static readonly RunRequest[] WarmUpRequests =
    [
        new(
            "public static class Spell\n{\n    public static int Twice(int x)\n    {\n        //{{PLAYER_CODE}}\n    }\n}",
            "var list = new List<int> { x, 2 };\nforeach (var n in list) { x += n; }\nwhile (x > 100) { x--; }\nreturn list.Where(n => n > 0).Select(n => n * 2).Sum() + x;",
            WarmUpValidation("Spell.Twice(1).ToString()"),
            World: 1),
        new(
            "public static partial class Spell\n{\n    // {{PLAYER_CODE}}\n}",
            WarmUpClassSpell,
            WarmUpValidation("Spell.Total(new[] { 1, 2 }).ToString() + Spell.Total(new List<int> { 3 }) + Spell.Label(\"ab\")"),
            World: 2),
        new(
            "// {{PLAYER_CODE}}",
            WarmUpTypesSpell,
            WarmUpValidation("RuneMath.Total(new[] { new Rune { Power = 2 } }).ToString() + new Wolf().Sound() + new Wolf()"),
            World: 3),
        new(
            "// {{PLAYER_CODE}}",
            WarmUpFileSpell,
            WarmUpValidation("new Flask<int>().Describe(3) + new Flask<int>().Multiplier(3)(4) + typeof(Flask<int>).GetMethod(\"Describe\")!.Name"),
            World: 4),
    ];

    private const string WarmUpClassSpell = """
        public static int Total(int[] items)
        {
            int sum = 0;
            for (int i = 0; i < items.Length; i++)
            {
                sum += items[i];
            }

            return sum;
        }

        public static int Total(List<int> items)
        {
            var seen = new Dictionary<string, int>();
            foreach (var item in items)
            {
                seen["k" + item] = item;
            }

            return seen.Count;
        }

        public static string Label(string name)
        {
            try
            {
                return name.Substring(1).ToUpper() + name.Length;
            }
            catch (Exception)
            {
                return "?";
            }
        }
        """;

    private const string WarmUpTypesSpell = """
        enum Element { Fire, Water }
        struct Rune { public Element Element; public int Power; }
        interface IBeast { string Sound(); }
        abstract class Beast : IBeast
        {
            public string Name;
            protected Beast(string name) { Name = name; }
            public abstract string Sound();
            public override string ToString() => Name;
        }
        class Wolf : Beast
        {
            public Wolf() : base("wolf") { }
            public override string Sound() => "howl";
        }
        static class RuneMath
        {
            public static int Total(Rune[] runes)
            {
                int total = 0;
                foreach (Rune rune in runes) { total += rune.Power; }
                return total;
            }
        }
        """;

    private const string WarmUpFileSpell = """
        using System;
        using System.Collections.Generic;
        using System.Linq;
        record Point(int X, int Y);
        class Flask<T> where T : notnull
        {
            private readonly List<T> _items = new();
            public event Action<int>? Poured;
            public void Pour(int n) { Poured?.Invoke(n); }
            public string Describe(object? o) => o switch { int n when n > 1 => $"big {n}", string s => s, Point(var x, _) => "p" + x, null => "none", _ => "other" };
            public int Sum(IEnumerable<int> xs) => xs.Where(a => a > 0).Select(a => a * 2).OrderBy(a => a).Concat(Enumerable.Repeat(1, 2)).Sum();
            public Func<int, int> Multiplier(int factor) { return x => x * factor; }
            public List<int> Apply(List<int> items, Func<int, int> f)
            {
                var calls = 0;
                var result = items.Select(item => { calls++; return f(item); }).ToList();
                Poured += n => calls += n;
                return result;
            }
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
            WorkerReply reply;
            if (request.Complete is { } completion)
            {
                reply = OnItsOwnThread(() => Complete(completion), CompileStackBytes);
                output.WriteByte(WorkerProtocol.Compiled);
                output.Flush();
            }
            else
            {
                var stage = OnItsOwnThread(() => ReadSpell(request.Run!), CompileStackBytes);
                output.WriteByte(WorkerProtocol.Compiled);
                output.Flush();

                // A dedicated thread with the default stack, so the player's stack budget is the same on every run.
                reply = stage.Spell is { } spell ? OnItsOwnThread(() => Execute(spell), 0) : stage.Reply!;
            }

            try
            {
                WorkerProtocol.WriteReply(output, reply);
            }
            catch (OutOfMemoryException)
            {
                // Even the reply did not fit under the heap limit: the player still gets the explanation.
                reply = MemoryLimitReply;
                WorkerProtocol.WriteReply(output, reply);
            }

            if (reply.HitMemoryLimit)
            {
                // The heap of a worker that ran into its limit is damaged, so it is never reused; the server starts another.
                break;
            }
        }

        return 0;
    }

    // Loading Roslyn and JIT-compiling the compiler takes over a second: do it before the first request, with a small
    // spells that go through the checks, the compile and the run.
    // Returns how many of them did not compile and run (a test keeps that at zero: a warm-up that is rejected warms nothing).
    internal static int WarmUp()
    {
        var failed = 0;
        foreach (var request in WarmUpRequests)
        {
            if (OnItsOwnThread(() => ReadSpell(request), CompileStackBytes).Spell is { } spell)
            {
                failed += OnItsOwnThread(() => Execute(spell), 0) is { Result: not null } ? 0 : 1;
            }
            else
            {
                failed++;
            }
        }

        // The first suggestion of a level must not pay for JIT-compiling Roslyn's completion paths either (its 2 s of CPU).
        // A failure here counts like a failed warm-up spell and never stops the runner from serving runs.
        var warmUp = WarmUpRequests[0];
        failed += OnItsOwnThread(() => WarmUpCompletion(warmUp), CompileStackBytes) ? 0 : 1;

        return failed;
    }

    // True when the suggestion came back with items; an exception is caught on this thread (it would end the process otherwise).
    private static bool WarmUpCompletion(RunRequest warmUp)
    {
        try
        {
            return PlayerCompletion.Complete(new CompletionRequest(warmUp.Template, "var xs = new List<int>();\nxs.", warmUp.ValidationSource, warmUp.World, 2, 4)).Count > 0;
        }
        catch (Exception)
        {
            return false;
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
        catch (OutOfMemoryException)
        {
            // Reading the spell (precheck, compile, counting) never runs player code, so this is the compiler running short.
            return new SpellStage(PrepareLimitReply, null);
        }
        catch (Exception exception)
        {
            // The player's own failures are classified; what reaches here is a fault of the engine or the level.
            return new SpellStage(new WorkerReply(null, exception.Message), null);
        }
    }

    private static readonly RunResult MemoryLimitResult = new RuntimeError(
        PlayerMessages.UsedTooMuchMemory, new OutOfMemoryException().Message, null);

    private static readonly WorkerReply MemoryLimitReply = new(MemoryLimitResult, null, HitMemoryLimit: true);

    private static readonly WorkerReply PrepareLimitReply = new(new CodeRejected(PlayerMessages.SpellTooBigToPrepare, null), null, HitMemoryLimit: true);

    private static SpellStage Answer(RunResult result) => new(new WorkerReply(result, null), null);

    // The suggestions come back in the reply; whatever goes wrong inside is an empty list (the server never shows an engine
    // error for a keystroke), and running out of memory also retires this runner like it does after a run.
    private static WorkerReply Complete(CompletionRequest request)
    {
        try
        {
            return new WorkerReply(null, null, Completions: PlayerCompletion.Complete(request));
        }
        catch (OutOfMemoryException)
        {
            return new WorkerReply(null, null, HitMemoryLimit: true, Completions: []);
        }
        catch (Exception exception)
        {
            return new WorkerReply(null, exception.Message, Completions: []);
        }
    }

    private static WorkerReply Execute(CompiledSpell spell)
    {
        try
        {
            var result = PlayerExecutor.Execute(spell, out var hitMemoryLimit);
            return new WorkerReply(result, null, hitMemoryLimit);
        }
        catch (OutOfMemoryException)
        {
            return MemoryLimitReply;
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
