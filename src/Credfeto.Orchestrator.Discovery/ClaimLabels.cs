using System;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// Whether an Issue or a pull request carries a claim label, claimed-by:<login>, naming someone other than the login
// asked about (#2193). The workflow MCP adds that label for an allowlisted contributor who cannot be assigned on a
// public repository, and the orchestrator stands off such an item exactly as it does one assigned to someone else.
// The label is matched, and its login compared, without regard to ASCII case, as item_json_claimed_by_another's jq does
public static class ClaimLabels
{
    private const string PREFIX = "claimed-by:";

    // Whether jq -e --arg me <me> '($me | ascii_downcase) as $mine | [first((.labels // [])[] | (.name // "") | strings
    // | ascii_downcase | select(startswith("claimed-by:")) | .[11:] | select(. != "" and . != $mine))] | length > 0'
    // succeeds: labels that cannot be iterated or a label that is not an object or null make jq fail before a claim
    // is found, and a failing jq -e is false; a name that is not a string (null and false read as "") is skipped, and
    // a label naming no login after the prefix is no claim
    public static bool ClaimedByAnother(JqValue item, string me)
    {
        try
        {
            string mine = JqBuiltins.AsciiDowncase(JqValue.FromString(me)).Text;

            foreach (
                JqValue label in JqOps.Iterate(
                    JqOps.Alternative(value: JqOps.Field(value: item, name: "labels"), fallback: JqValue.EmptyArray)
                )
            )
            {
                JqValue name = JqOps.Alternative(
                    value: JqOps.Field(value: label, name: "name"),
                    fallback: string.Empty
                );

                if (name.Kind != JqKind.TEXT)
                {
                    continue;
                }

                string lowered = JqBuiltins.AsciiDowncase(name).Text;

                if (!lowered.StartsWith(value: PREFIX, comparisonType: StringComparison.Ordinal))
                {
                    continue;
                }

                string login = lowered[PREFIX.Length..];

                if (login.Length > 0 && !StringComparer.Ordinal.Equals(x: login, y: mine))
                {
                    return true;
                }
            }

            return false;
        }
        catch (JqException)
        {
            return false;
        }
    }
}
