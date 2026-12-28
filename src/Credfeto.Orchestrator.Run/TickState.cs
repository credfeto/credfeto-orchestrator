using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// lib/state's reads and writes through the tool's state commands (_state_tool_read, _state_tool_write) for the tick:
// the shell's locale goes as --ctype and --collate where the tool reads a file as bash's read -r did
internal static class TickState
{
    // _load_invocation_counts: "<total> <idle>", or null when the tool gave no answer
    public static async ValueTask<(long Total, long Idle)?> InvocationCountsAsync(
        ITickTools tools,
        string sessionDirectory,
        string itemType,
        string itemId,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput read = await tools.ToolAsync(
            call: new([
                "state",
                "invocations",
                "--session-dir",
                sessionDirectory,
                "--type",
                itemType,
                "--id",
                itemId,
                "--ctype",
                CharacterType(tools),
                "--collate",
                Collation(tools),
            ]),
            cancellationToken: cancellationToken
        );
        string[] parts = read.Trimmed.Split(' ');

        return
            read.Status == 0
            && parts.Length == 2
            && TickNumbers.Count(parts[0]) is { } total
            && TickNumbers.Count(parts[1]) is { } idle
            ? (total, idle)
            : null;
    }

    // state mark|clear --session-dir <dir> --type <type> --id <id> --kind <kind>: whether the tool did it
    public static async ValueTask<bool> WriteAsync(
        ITickTools tools,
        string command,
        string sessionDirectory,
        string itemType,
        string itemId,
        string kind,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput written = await tools.ToolAsync(
            call: new([
                "state",
                command,
                "--session-dir",
                sessionDirectory,
                "--type",
                itemType,
                "--id",
                itemId,
                "--kind",
                kind,
            ]),
            cancellationToken: cancellationToken
        );

        return written.Status == 0;
    }

    // LC_ALL, else LC_CTYPE, else LANG, else empty, as bash's effective LC_CTYPE
    public static string CharacterType(ITickTools tools)
    {
        return Locale(tools: tools, category: "LC_CTYPE");
    }

    public static string Collation(ITickTools tools)
    {
        return Locale(tools: tools, category: "LC_COLLATE");
    }

    private static string Locale(ITickTools tools, string category)
    {
        return NonEmpty(tools.Variable("LC_ALL"))
            ?? NonEmpty(tools.Variable(category))
            ?? tools.Variable("LANG")
            ?? string.Empty;
    }

    private static string? NonEmpty(string? value)
    {
        return string.IsNullOrEmpty(value) ? null : value;
    }
}
