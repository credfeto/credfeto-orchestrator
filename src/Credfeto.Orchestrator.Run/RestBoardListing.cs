using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// fetch_board_item_statuses for RestBoard (slice 124 of ~128 of #252), read through the cfwf MCP server (slice 135 of
// 140): the tool's github board-items read of the repository's board, each card's key with the option id its Status
// name has on the board (a name no option has sets nothing); a warning when the read fails or prints what cannot be
// read
internal static class RestBoardListing
{
    // Every entry the listing sets, in order (the shell's assignments: a later one for a key wins)
    public static IReadOnlyList<(byte[] Key, byte[] OptionId)> Read(RestRun run)
    {
        List<(byte[] Key, byte[] OptionId)> entries = [];
        (int status, byte[] text) = run.GitHubRead([
            RestRun.Ascii("board-items"),
            RestRun.Ascii("--repo"),
            run.Request.RepositoryFull,
        ]);

        if (status != 0)
        {
            byte[] failed = Warning(run: run, text: "board read failed for ", tail: string.Empty);
            run.Warn(failed);

            return entries;
        }

        IReadOnlyList<(byte[] Kind, byte[] Key, byte[] Status)>? items = BoardToolAnswers.Items(text);

        if (items is null)
        {
            byte[] unreadable = Warning(
                run: run,
                text: "the board read for ",
                tail: " printed an answer that cannot be read"
            );
            run.Warn(unreadable);

            return entries;
        }

        foreach ((byte[] _, byte[] key, byte[] name) in items)
        {
            byte[]? optionId = BoardToolAnswers.OptionId(options: run.Options, name: name);

            if (optionId is not null)
            {
                entries.Add((key, optionId));
            }
        }

        return entries;
    }

    // "fetch_board_item_statuses: <text>${REPO_FULL}<tail>"
    private static byte[] Warning(RestRun run, string text, string tail)
    {
        return
        [
            .. "fetch_board_item_statuses: "u8,
            .. Encoding.ASCII.GetBytes(text),
            .. run.Request.RepositoryFull.Span,
            .. Encoding.ASCII.GetBytes(tail),
        ];
    }
}
