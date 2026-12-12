using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Podman.Tests;

// Every fixture case, its result file written as the bats file writes it: the read must print what the shell
// function's jq printed (as bash captured it, so without its NUL bytes) and exit 0 where the function returned 0, 1
// where it did not
public sealed class ClaudeResultParityTests : TestBase
{
    // The fixture names a session result read of claude_result_read as claude_result_read:<tool query>
    private const string SESSION_READ = "claude_result_read:";

    public static Task<TheoryData<string, int, string>> CasesAsync()
    {
        return ClaudeResultParityFixture.CaseNamesAsync();
    }

    [Theory]
    [MemberData(nameof(CasesAsync))]
    public async Task TheReadMatchesTheShellFunctionAsync(string fixture, int index, string name)
    {
        CancellationToken cancellationToken = this.CancellationToken();
        ClaudeResultParityCase parity = await ClaudeResultParityFixture.CaseAsync(
            fixture: fixture,
            index: index,
            cancellationToken: cancellationToken
        );
        using ResultFiles files = new();
        string resultFile = await files.WriteAsync(
            content: PrintfEscapes.Decode(parity.Result),
            cancellationToken: cancellationToken
        );

        PodmanResult result = await ReadAsync(
            function: parity.Function,
            resultFile: resultFile,
            cancellationToken: cancellationToken
        );

        Assert.Equal(
            expected: Describe(
                name: name,
                status: parity.Status == 0 ? 0 : 1,
                stdout: PrintfEscapes.Decode(parity.Stdout)
            ),
            actual: Describe(name: name, status: result.ExitCode, stdout: WithoutNuls(result.Output.Span))
        );
    }

    // What bash's $(...) keeps of the output
    private static byte[] WithoutNuls(ReadOnlySpan<byte> output)
    {
        return [.. output.ToArray().Where(static value => value != 0)];
    }

    private static string Describe(string name, int status, ReadOnlySpan<byte> stdout)
    {
        return $"{name}: status {status.ToString(CultureInfo.InvariantCulture)}, printed {Convert.ToHexString(stdout)}";
    }

    private static async Task<PodmanResult> ReadAsync(
        string function,
        string resultFile,
        CancellationToken cancellationToken
    )
    {
        ClaudeResultQueries queries = new();

        if (function.StartsWith(value: SESSION_READ, comparisonType: StringComparison.Ordinal))
        {
            PodmanCommand command = PodmanCommandParser.Parse(
                args: ["podman", function[SESSION_READ.Length..], "--result", resultFile],
                error: out string error
            ) ?? throw new InvalidOperationException(error);

            return await queries.SessionReadAsync(
                query: command.Query,
                resultFile: command.Argument,
                cancellationToken: cancellationToken
            );
        }

        return function switch
        {
            "claude_result_permission_denials_summary" => await queries.DenialsSummaryAsync(
                resultFile: resultFile,
                cancellationToken: cancellationToken
            ),
            "claude_result_denied_command_names" => await queries.DeniedCommandNamesAsync(
                resultFile: resultFile,
                cancellationToken: cancellationToken
            ),
            _ => throw new InvalidOperationException("Unknown function " + function),
        };
    }
}
