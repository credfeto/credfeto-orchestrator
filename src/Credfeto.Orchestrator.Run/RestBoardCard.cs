namespace Credfeto.Orchestrator.Run;

// _wf_lookup_item_on_board's read of the pull request's own card for RestBoard (slice 124 of ~128 of #252), read
// through the cfwf MCP server (slice 135 of 140): the tool's github board-item-status read of the pull request, the
// option id its Status name has on the board
internal static class RestBoardCard
{
    // The card's option id (opt_id), or null when it has none, its Status names no option or it could not be read
    public static byte[]? Option(RestRun run)
    {
        (int status, byte[] text) = run.GitHubRead([
            RestRun.Ascii("board-item-status"),
            RestRun.Ascii("--repo"),
            run.Request.RepositoryFull,
            RestRun.Ascii("--pr"),
            run.Request.Number,
        ]);

        if (status != 0)
        {
            return null;
        }

        (bool Present, byte[] Status)? card = BoardToolAnswers.Card(text);

        if (card is null)
        {
            run.Warn([
                .. "board-item-status: the card read for "u8,
                .. run.Request.RepositoryFull.Span,
                .. " printed an answer that cannot be read"u8,
            ]);

            return null;
        }

        return card.Value.Present && card.Value.Status.Length > 0
            ? BoardToolAnswers.OptionId(options: run.Options, name: card.Value.Status)
            : null;
    }
}
