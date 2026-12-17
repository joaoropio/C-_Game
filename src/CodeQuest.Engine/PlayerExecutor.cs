using System.Reflection;
using CodeQuest.Core;
using CodeQuest.Core.Running;

namespace CodeQuest.Engine;

// A spell the runner has compiled, with where the player's lines are and how many statements it has.
internal sealed record CompiledSpell(byte[] Assembly, byte[] Pdb, int PlayerLineOffset, int PlayerLineCount, int StatementCount);

// Runs a compiled player assembly's Validation.Run() in this process; only the runner process calls it.
internal static class PlayerExecutor
{
    private const int MaxShownLength = 10_000;

    // hitMemoryLimit: the run ended in an OutOfMemoryException; the caller must not reuse this process.
    public static RunResult Execute(CompiledSpell spell, out bool hitMemoryLimit)
    {
        hitMemoryLimit = false;
        var context = new PlayerLoadContext();
        try
        {
            using var assemblyStream = new MemoryStream(spell.Assembly);
            using var pdbStream = new MemoryStream(spell.Pdb);
            var run = FindValidationMethod(context.LoadFromStream(assemblyStream, pdbStream));
            return RunValidation(run, spell, out hitMemoryLimit);
        }
        catch (Exception exception) when (exception is ReflectionTypeLoadException or TypeLoadException or BadImageFormatException)
        {
            // A type the runtime refuses to load must not escape. Anything else (including an
            // InvalidOperationException from a broken Validation) is an engine or content bug and stays loud.
            return new RuntimeError(PlayerMessages.SpellFailedWhileRunning, exception.Message, null);
        }
        finally
        {
            context.Unload();
        }
    }

    private static RunResult RunValidation(MethodInfo run, CompiledSpell spell, out bool hitMemoryLimit)
    {
        hitMemoryLimit = false;
        try
        {
            var results = (IEnumerable<(string Case, string Expected, string Actual)>)run.Invoke(null, null)!;
            var checks = results
                .Select(result => new CheckOutcome(result.Case, result.Expected, Shortened(result.Actual, result.Expected)))
                .ToList();

            // A validation that caught the guard's exception must not turn the failure into a pass.
            return RuntimeErrorExplainer.AfterTrip(TripKind(run))
                ?? (checks.Any(check => !check.Passed)
                    ? new ChecksFailed(checks)
                    : new Passed(spell.StatementCount, checks));
        }
        catch (Exception exception)
        {
            hitMemoryLimit = RuntimeErrorExplainer.IsOutOfMemory(exception);
            return RuntimeErrorExplainer.Classify(exception, spell.PlayerLineOffset, spell.PlayerLineCount, TripKind(run));
        }
    }

    // A huge value (a string of millions of characters) must not become a huge reply; one equal to the expected
    // value is left alone, so a check never changes from passing to failing.
    private static string Shortened(string actual, string expected) =>
        actual is { Length: > MaxShownLength } && actual != expected ? actual[..MaxShownLength] + "…" : actual;

    private static int TripKind(MethodInfo run) => (int)run.DeclaringType!.Assembly
        .GetType(LoopGuardRewriter.GuardTypeName)!
        .GetProperty(LoopGuardRewriter.TripKindName, BindingFlags.Public | BindingFlags.Static)!
        .GetValue(null)!;

    private static MethodInfo FindValidationMethod(Assembly assembly)
    {
        var validation = assembly.GetTypes().Where(type => type.Name == RoslynCodeRunner.ValidationTypeName).ToList() is [var single]
            ? single
            : throw new InvalidOperationException($"The validation source must declare exactly one type named '{RoslynCodeRunner.ValidationTypeName}'.");
        var run = validation.GetMethod(RoslynCodeRunner.ValidationMethodName, BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)
            ?? throw new InvalidOperationException(
                $"'{RoslynCodeRunner.ValidationTypeName}' has no public static parameterless method named '{RoslynCodeRunner.ValidationMethodName}'.");
        return typeof(IEnumerable<(string, string, string)>).IsAssignableFrom(run.ReturnType)
            ? run
            : throw new InvalidOperationException(
                $"'{RoslynCodeRunner.ValidationTypeName}.{RoslynCodeRunner.ValidationMethodName}' must return IEnumerable<(string Case, string Expected, string Actual)>.");
    }
}
