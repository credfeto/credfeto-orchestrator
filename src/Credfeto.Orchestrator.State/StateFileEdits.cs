using System;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.State;

// The writes of the third slice: the markers lib/state touches, the state files it removes, the pull-duration history,
// the session-denials line and the pre-flight failure record, each on the file its shell function names
[SupportedOSPlatform("linux")]
public static class StateFileEdits
{
    public static bool Handles(StateQuery query)
    {
        return query
            is StateQuery.MARK
                or StateQuery.CLEAR
                or StateQuery.CLEAR_RATE_LIMIT
                or StateQuery.RECORD_PULL_DURATION
                or StateQuery.APPEND_SESSION_DENIALS
                or StateQuery.RECORD_PREFLIGHT_FAILURE;
    }

    public static async ValueTask<ReadOnlyMemory<byte>> RunAsync(
        StateCommand command,
        CancellationToken cancellationToken
    )
    {
        switch (command.Query)
        {
            case StateQuery.MARK:
                StateFileChanges.Touch(ItemFile(command));

                break;
            case StateQuery.CLEAR:
                StateFileChanges.Remove(ItemFile(command));

                break;
            case StateQuery.CLEAR_RATE_LIMIT:
                StateFileChanges.Remove(OwnerFile(command: command, name: "rate-limit"));

                break;
            case StateQuery.APPEND_SESSION_DENIALS:
                StateFileChanges.Append(path: SessionDenialsFile(command), content: SessionDenialsLine(command));

                break;
            case StateQuery.RECORD_PULL_DURATION:
                await StateRecords.PullDurationAsync(
                    path: OwnerFile(command: command, name: "pull-durations"),
                    duration: command.Option(StateCommandParser.Duration),
                    historySize: command.Option(StateCommandParser.HistorySize),
                    cancellationToken: cancellationToken
                );

                break;
            default:
                return await StateRecords.PreflightFailureAsync(
                    path: StateWrites.ItemFile(command: command, suffix: "preflight-failure"),
                    image: command.Option(StateCommandParser.Image),
                    head: command.Option(StateCommandParser.Head),
                    cancellationToken: cancellationToken
                );
        }

        return ReadOnlyMemory<byte>.Empty;
    }

    // <SESSION_BASE_DIR>/<type>_<id>.<kind>
    private static string ItemFile(StateCommand command)
    {
        return StateWrites.ItemFile(
            command: command,
            suffix: StateWrites.PathPart(command: command, name: StateCommandParser.Kind)
        );
    }

    // <ORCHESTRATOR_STATE_DIR>/<owner>/<name>, as owner_rate_limit_file and pull_duration_state_file_path build it
    private static string OwnerFile(StateCommand command, string name)
    {
        return command.Option(StateCommandParser.StateDirectory)
            + "/"
            + StateWrites.PathPart(command: command, name: StateCommandParser.Owner)
            + "/"
            + name;
    }

    // session_denials_file_path: <ORCHESTRATOR_STATE_DIR>/<owner>/session-denials.<day>
    private static string SessionDenialsFile(StateCommand command)
    {
        return OwnerFile(
            command: command,
            name: "session-denials." + StateWrites.PathPart(command: command, name: StateCommandParser.Day)
        );
    }

    // append_session_denials_line: printf '%s\t%s\t%s\t%s\t%s\t%s\t%s\t%s\n' of the timestamp, repository, item type,
    // item id, denial count, stalled flag, quit flag and denied command names, each as given
    private static byte[] SessionDenialsLine(StateCommand command)
    {
        string[] fields =
        [
            command.Option(StateCommandParser.Time),
            command.Option(StateCommandParser.Repository),
            command.Option(StateCommandParser.ItemType),
            command.Option(StateCommandParser.ItemId),
            command.Option(StateCommandParser.Denials),
            command.Option(StateCommandParser.Stalled),
            command.Option(StateCommandParser.Quit),
            command.Option(StateCommandParser.Commands),
        ];

        return Encoding.UTF8.GetBytes(string.Join(separator: '\t', value: fields) + "\n");
    }
}
