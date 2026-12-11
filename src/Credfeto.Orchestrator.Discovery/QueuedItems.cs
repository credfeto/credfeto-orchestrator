using System;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The queued items of one repository for dirty_branch_owned_by_queued_item (lib/github, #252): for each item of the
// priorities list whose repository is --repo, in order, what the shell's
// jq -r --arg repo "$repo" '.[] | select(.repository == $repo) | [.itemType, (.id | tostring),
// ((.isOnHold // false) | tostring)] | @tsv' printed, one line an item
public static class QueuedItems
{
    private const char NEW_LINE = '\n';

    // Returns what to print, or null with the reason where jq fails, so the caller cannot tell who owns a branch: a
    // text of the list that is not JSON, one jq cannot iterate (anything but an array or an object), an item that is
    // neither an object nor null, or a matching item whose itemType @tsv refuses (an array or an object). jq reads the
    // list (JqTextInput): every JSON text of it is filtered in turn, and only the repository's items are printed
    public static string? Render(string items, string repository, out string problem)
    {
        JqInput input = JqTextInput.Read(items);
        StringBuilder builder = new();

        try
        {
            foreach (JqValue list in input.Values)
            {
                foreach (JqValue item in JqOps.Iterate(list))
                {
                    JqValue itemRepository = JqOps.Field(value: item, name: "repository");

                    if (
                        itemRepository.Kind == JqKind.TEXT
                        && StringComparer.Ordinal.Equals(x: itemRepository.Text, y: repository)
                    )
                    {
                        builder.Append(Line(item)).Append(NEW_LINE);
                    }
                }
            }
        }
        catch (JqException exception)
        {
            problem = "jq fails on the list: " + exception.Message;

            return null;
        }

        if (!input.Complete)
        {
            problem = "the list holds text that is not JSON, so jq fails";

            return null;
        }

        problem = string.Empty;

        return builder.ToString();
    }

    // [.itemType, (.id | tostring), ((.isOnHold // false) | tostring)] | @tsv
    private static string Line(JqValue item)
    {
        return JqOps.Tsv([
            JqOps.Field(value: item, name: "itemType"),
            JqValue.FromString(JqOps.ToText(JqOps.Field(value: item, name: "id"))),
            JqValue.FromString(
                JqOps.ToText(
                    JqOps.Alternative(value: JqOps.Field(value: item, name: "isOnHold"), fallback: JqValue.False)
                )
            ),
        ]);
    }
}
