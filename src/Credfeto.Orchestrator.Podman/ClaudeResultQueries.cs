using System;
using System.IO;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Podman;

// Reads the Claude JSON result file and runs the jq program of the lib/podman function over it as jq -r '<program>'
// <file> does: the file's bytes as jq reads them (JqFileInput), the program once a text (JqRun), every byte jq prints
// (NULs included) and status 0 where jq exits 0, 1 where it does not. A file that cannot be read fails with nothing
// printed, as jq does. The parse, the program and the printing run on a deep stack (JqDeepThread), as a result can nest
// 10000 levels deep.
public sealed class ClaudeResultQueries : IClaudeResultQueries
{
    private const int FAILED = 1;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    public ValueTask<PodmanResult> DenialsSummaryAsync(string resultFile, CancellationToken cancellationToken)
    {
        return AnswerAsync(
            resultFile: resultFile,
            program: PermissionDenialsSummary.Render,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<PodmanResult> DeniedCommandNamesAsync(string resultFile, CancellationToken cancellationToken)
    {
        return AnswerAsync(
            resultFile: resultFile,
            program: DeniedCommandNames.Read,
            cancellationToken: cancellationToken
        );
    }

    public ValueTask<PodmanResult> SessionReadAsync(
        PodmanQuery query,
        string resultFile,
        CancellationToken cancellationToken
    )
    {
        return AnswerAsync(
            resultFile: resultFile,
            program: (result, output) => ClaudeResultReads.Read(query: query, result: result, output: output),
            cancellationToken: cancellationToken
        );
    }

    private static async ValueTask<PodmanResult> AnswerAsync(
        string resultFile,
        JqProgram program,
        CancellationToken cancellationToken
    )
    {
        byte[]? json = await ReadAsync(resultFile: resultFile, cancellationToken: cancellationToken);

        if (json is null)
        {
            return new(ExitCode: FAILED, Output: ReadOnlyMemory<byte>.Empty);
        }

        return await JqDeepThread.RunAsync(() => Run(json: json, program: program));
    }

    private static PodmanResult Run(byte[] json, JqProgram program)
    {
        JqRunResult run = JqRun.EachText(texts: JqFileInput.Read(json), program: program);

        return new(ExitCode: run.Succeeded ? 0 : FAILED, Output: Utf8.GetBytes(run.Output));
    }

    // The file's bytes, or null where jq cannot read it (missing, unreadable, a directory)
    private static async ValueTask<byte[]?> ReadAsync(string resultFile, CancellationToken cancellationToken)
    {
        if (resultFile.Contains('�', StringComparison.Ordinal) || resultFile.Contains('\0', StringComparison.Ordinal))
        {
            throw new PodmanRefusedException(
                "the result file name is not valid UTF-8, so the tool cannot open the file bash would"
            );
        }

        try
        {
            return await File.ReadAllBytesAsync(path: resultFile, cancellationToken: cancellationToken);
        }
        catch (Exception exception)
            when (exception
                    is IOException
                        or UnauthorizedAccessException
                        or SecurityException
                        or ArgumentException
                        or NotSupportedException
            )
        {
            return null;
        }
    }
}
