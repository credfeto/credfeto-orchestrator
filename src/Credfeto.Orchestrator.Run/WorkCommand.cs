using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Fingerprints;

namespace Credfeto.Orchestrator.Run;

// run work-prepare|work-ready|work-start|work-prompts --answer <file> (slice 127 of 128 of #252): oneshot's Work block
// hands the tool each of its steps on every host: the step's name=value records, NUL-ended, on stdin (WorkRecords), the
// step taken with its info and warn lines printed as oneshot printed them, and the answer (WorkTally) written to the
// file. Exit 0 with the answer written, 2 for a usage error or records that are not a request (nothing written, nothing
// done)
public static class WorkCommand
{
    private const string ANSWER = "--answer";

    public static IReadOnlyList<string> Names { get; } =
    [WorkPrepare.Step, WorkReady.Step, WorkStart.Step, WorkPrompts.Step];

    public static bool Matches(IReadOnlyList<string> args)
    {
        return args.Count >= 2
            && StringComparer.Ordinal.Equals(x: args[0], y: RunCommandParser.Verb)
            && Names.Contains(value: args[1], comparer: StringComparer.Ordinal);
    }

    [SupportedOSPlatform("linux")]
    public static async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream input,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        string step = args[1];

        if (args.Count != 4 || !StringComparer.Ordinal.Equals(x: args[2], y: ANSWER) || args[3].Length == 0)
        {
            await error.WriteLineAsync(
                $"run: expected: {RunCommandParser.Verb} {step} {ANSWER} <file>".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        using MemoryStream buffer = new();
        await input.CopyToAsync(destination: buffer, cancellationToken: cancellationToken);
        WorkRecords? records = WorkRecords.Read(IssuePathCommand.Fields(buffer.ToArray()));
        WorkAnswer? answer = records is null
            ? null
            : await AnswerAsync(
                step: step,
                records: records,
                tools: new WorkTools(TimeProvider.System),
                cancellationToken: cancellationToken
            );

        if (answer is null)
        {
            await error.WriteLineAsync(
                $"run: {step}: expected its name=value records, NUL-ended, on stdin".AsMemory(),
                cancellationToken
            );

            return RunCommandRunner.Usage;
        }

        await File.WriteAllBytesAsync(path: args[3], bytes: answer.Bytes(), cancellationToken: cancellationToken);

        return RunCommandRunner.Ready;
    }

    // The step taken on the records, or null when they are not its request
    public static async ValueTask<WorkAnswer?> AnswerAsync(
        string step,
        WorkRecords records,
        IWorkTools tools,
        CancellationToken cancellationToken
    )
    {
        if (StringComparer.Ordinal.Equals(x: step, y: WorkPrepare.Step))
        {
            return WorkPrepareRequest.Read(records) is { } prepare
                ? await new WorkPrepare(tools: tools, fingerprints: new FingerprintCalculator()).DecideAsync(
                    request: prepare,
                    cancellationToken: cancellationToken
                )
                : null;
        }

        return step switch
        {
            WorkReady.Step => WorkReadyRequest.Read(records) is { } ready ? new WorkReady(tools).Decide(ready) : null,
            WorkStart.Step => WorkStartRequest.Read(records) is { } start ? new WorkStart(tools).Decide(start) : null,
            WorkPrompts.Step => WorkPromptsRequest.Read(records) is { } prompts
                ? new WorkPrompts(tools).Decide(prompts)
                : null,
            _ => null,
        };
    }
}
