using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Run;

// _wf_lookup_item_on_board's read of the pull request's own card for RestBoard (slice 124 of ~128 of #252), run in
// board_substatus_for_item's subshell: gh api graphql of the card (owner "${REPO_FULL%%/*}", name "${REPO_FULL#*/}",
// stderr /dev/null), then _wf_read_item_card's card=$(_discovery_tool_read board-item-card ...)
internal static class RestBoardCard
{
    private const string QUERY =
        "query=query($o:String!,$n:String!,$i:Int!){repository(owner:$o,name:$n){issueOrPullRequest(number:$i){...on "
        + "Issue{projectItems(first:50){nodes{project{id} fieldValueByName(name:\"Status\"){...on "
        + "ProjectV2ItemFieldSingleSelectValue{optionId}}}}}...on PullRequest{projectItems(first:50){nodes{project{id} "
        + "fieldValueByName(name:\"Status\"){...on ProjectV2ItemFieldSingleSelectValue{optionId}}}}}}}}";

    // The card's option id (opt_id), or null when it has none or could not be read
    public static byte[]? Option(RestRun run)
    {
        ChildOutput output = run.GitHub(arguments: Arguments(run), io: ShellIo.ReadQuietly);

        if (output.Status != 0)
        {
            return null;
        }

        byte[] response = CommandSubstitution.Text(output.Output.Span);
        byte[]? answer = run.DiscoveryRead(
            read: "board-item-card",
            response: response,
            options: [RestRun.Ascii("--project-id"), run.Request.ProjectId],
            readable: IsAnswer,
            asynchronous: false
        );

        return answer is null ? null : OptionOf(CommandSubstitution.Text(answer));
    }

    // ${card#*$'\n'} with its last newline removed, when the card holds a newline
    private static byte[]? OptionOf(byte[] card)
    {
        int newline = Array.IndexOf(array: card, value: (byte)'\n');

        if (newline < 0)
        {
            return null;
        }

        byte[] rest = card[(newline + 1)..];

        return rest.Length > 0 && rest[^1] == (byte)'\n' ? rest[..^1] : rest;
    }

    private static IReadOnlyList<ReadOnlyMemory<byte>> Arguments(RestRun run)
    {
        ReadOnlyMemory<byte> repository = run.Request.RepositoryFull;
        int slash = repository.Span.IndexOf((byte)'/');
        ReadOnlyMemory<byte> owner = slash < 0 ? repository : repository[..slash];
        ReadOnlyMemory<byte> name = slash < 0 ? repository : repository[(slash + 1)..];

        return
        [
            RestRun.Ascii("api"),
            RestRun.Ascii("graphql"),
            RestRun.Ascii("-f"),
            RestRun.Ascii(QUERY),
            RestRun.Ascii("-f"),
            (byte[])[.. "o="u8, .. owner.Span],
            RestRun.Ascii("-f"),
            (byte[])[.. "n="u8, .. name.Span],
            RestRun.Ascii("-F"),
            (byte[])[.. "i="u8, .. run.Request.Number.Span],
        ];
    }

    // ^(present\n[^\n]*|absent\n|unknown\n)\n$
    private static bool IsAnswer(byte[] text)
    {
        ReadOnlySpan<byte> span = text;

        bool none = span.SequenceEqual("absent\n\n"u8) || span.SequenceEqual("unknown\n\n"u8);
        bool shaped = span.StartsWith("present\n"u8) && span.Length >= "present\n\n".Length && span[^1] == (byte)'\n';

        return none || shaped && !span["present\n".Length..^1].Contains((byte)'\n');
    }
}
