using System;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Podman;

// The session result reads of lib/podman (run_claude_fresh, handle_claude_is_error, invoke_claude), each a jq -r program
// over the parsed result: what jq -r prints, a string as itself and true, false or a plain integer as its JSON, each
// followed by a newline, and nothing for a file that holds no JSON text. An array or object would print as indented
// JSON and a number other than a plain integer from its literal, so those are refused and bash runs jq.
internal static class ClaudeResultReads
{
    public static string Read(PodmanQuery query, JqValue? result)
    {
        if (result is null)
        {
            return string.Empty;
        }

        JqValue answer = query switch
        {
            // .result // ""
            PodmanQuery.RESULT_TEXT => JqOps.Alternative(
                value: JqOps.Field(value: result, name: "result"),
                fallback: string.Empty
            ),

            // .result // "Unknown error"
            PodmanQuery.RESULT_ERROR_TEXT => JqOps.Alternative(
                value: JqOps.Field(value: result, name: "result"),
                fallback: "Unknown error"
            ),

            // .terminal_reason // ""
            PodmanQuery.RESULT_TERMINAL_REASON => JqOps.Alternative(
                value: JqOps.Field(value: result, name: "terminal_reason"),
                fallback: string.Empty
            ),

            // .api_error_status // ""
            PodmanQuery.RESULT_API_ERROR_STATUS => JqOps.Alternative(
                value: JqOps.Field(value: result, name: "api_error_status"),
                fallback: string.Empty
            ),

            // .is_error // false
            PodmanQuery.RESULT_IS_ERROR => JqOps.Alternative(
                value: JqOps.Field(value: result, name: "is_error"),
                fallback: JqValue.False
            ),

            // .type == "result"
            PodmanQuery.RESULT_TYPE_CHECK => JqValue.FromBoolean(
                JqBuiltins.Equal(left: JqOps.Field(value: result, name: "type"), right: "result")
            ),

            // type == "object" and (has("result") or has("is_error"))
            PodmanQuery.RESULT_OBJECT_CHECK => JqValue.FromBoolean(
                result.Kind == JqKind.DICTIONARY
                    && (Has(value: result, name: "result") || Has(value: result, name: "is_error"))
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(query), actualValue: query, message: "Not a result read"),
        };

        return Print(answer) + "\n";
    }

    public static bool IsRead(PodmanQuery query)
    {
        return query
            is PodmanQuery.RESULT_TEXT
                or PodmanQuery.RESULT_ERROR_TEXT
                or PodmanQuery.RESULT_TERMINAL_REASON
                or PodmanQuery.RESULT_API_ERROR_STATUS
                or PodmanQuery.RESULT_IS_ERROR
                or PodmanQuery.RESULT_TYPE_CHECK
                or PodmanQuery.RESULT_OBJECT_CHECK;
    }

    private static bool Has(JqValue value, string name)
    {
        return value.Properties.Any(property => StringComparer.Ordinal.Equals(x: property.Name, y: name));
    }

    private static string Print(JqValue value)
    {
        return value.Kind switch
        {
            JqKind.TEXT => value.Text,
            JqKind.TRUE or JqKind.FALSE or JqKind.NULL or JqKind.NUMBER => ClaudeResultJson.ToText(value),
            _ => throw new PodmanRefusedException(
                $"jq -r would print the {value.TypeName()} as indented JSON, which the tool does not claim to print as jq does"
            ),
        };
    }
}
