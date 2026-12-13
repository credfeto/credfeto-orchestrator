using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.State;

// The lib/state writes still answered with bash to fall back on (save-precheck-result, save-last-diagnostic, and
// through StateFileEdits the pull-duration history, the session-denials line and the pre-flight record): each writes
// the bytes its shell function writes, to the file it writes, through StateFileWriter. Anything the tool cannot be sure
// to leave as bash would is refused, and bash writes it. The writes with no bash left are StateShellWrites'.
public static class StateWrites
{
    private const byte NEWLINE = (byte)'\n';

    public static bool Handles(StateQuery query)
    {
        return query
            is StateQuery.SAVE_PRECHECK_RESULT
                or StateQuery.SAVE_LAST_DIAGNOSTIC
                or StateQuery.RECORD_PULL_DURATION
                or StateQuery.APPEND_SESSION_DENIALS
                or StateQuery.RECORD_PREFLIGHT_FAILURE;
    }

    // input is only read by save-last-diagnostic; what the function prints comes back (only record-preflight-failure
    // prints anything)
    public static async ValueTask<ReadOnlyMemory<byte>> WriteAsync(
        StateCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new StateRefusedException("the state files are only written on Linux");
        }

        if (StateFileEdits.Handles(command.Query))
        {
            return await StateFileEdits.RunAsync(command: command, cancellationToken: cancellationToken);
        }

        (string path, byte[] content) = command.Query switch
        {
            StateQuery.SAVE_LAST_DIAGNOSTIC => await LastDiagnosticAsync(
                command: command,
                input: input,
                cancellationToken: cancellationToken
            ),
            _ => PrecheckResult(command),
        };

        await StateFileWriter.ReplaceAsync(
            path: path,
            content: content,
            replacement: command.Query == StateQuery.SAVE_PRECHECK_RESULT
                ? StateReplacement.MOVED
                : StateReplacement.IN_PLACE,
            cancellationToken: cancellationToken
        );

        return ReadOnlyMemory<byte>.Empty;
    }

    // save_precheck_result: printf '%s\n%s\n' "${sha}" "${status}"
    private static (string Path, byte[] Content) PrecheckResult(StateCommand command)
    {
        return (
            StatePaths.Precheck(
                sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
                key: PathPart(command: command, name: StateCommandParser.Key)
            ),
            Line(command.Option(StateCommandParser.Sha) + "\n" + command.Option(StateCommandParser.Status))
        );
    }

    // save_last_diagnostic: printf '%s' "${diagnostic_text}", given as a here-string, which ends it with a newline
    private static async ValueTask<(string Path, byte[] Content)> LastDiagnosticAsync(
        StateCommand command,
        Stream input,
        CancellationToken cancellationToken
    )
    {
        await using MemoryStream text = new();
        await input.CopyToAsync(destination: text, cancellationToken: cancellationToken);

        if (text.Length == 0 || text.GetBuffer()[text.Length - 1] != NEWLINE)
        {
            throw new StateRefusedException("the text on stdin does not end with the newline a here-string adds");
        }

        return (ItemFile(command: command, suffix: "last-diagnostic"), text.GetBuffer()[..(int)(text.Length - 1)]);
    }

    internal static string ItemFile(StateCommand command, string suffix)
    {
        return StatePaths.ItemFile(
            sessionDirectory: command.Option(StateCommandParser.SessionDirectory),
            itemType: PathPart(command: command, name: StateCommandParser.ItemType),
            itemId: PathPart(command: command, name: StateCommandParser.ItemId),
            suffix: suffix
        );
    }

    // A part of the file name with a slash in it names a file in another directory, which bash may have to make
    internal static string PathPart(StateCommand command, string name)
    {
        string value = command.Option(name);

        return value.Contains('/', StringComparison.Ordinal)
            ? throw new StateRefusedException($"--{name} holds a slash")
            : value;
    }

    private static byte[] Line(string text)
    {
        return Encoding.UTF8.GetBytes(text + "\n");
    }
}
