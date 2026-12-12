using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Podman;

// The session result reads of lib/podman (run_claude_fresh, handle_claude_is_error, invoke_claude), each a jq -r
// program run over one JSON text of the result: what jq -r prints, a string as itself and anything else as indented
// JSON, then a newline. .name fails on a text that is not an object or null (JqOps.Field), and the object check's and
// skips its has tests for a text that is not an object.
internal static class ClaudeResultReads
{
    public static void Read(PodmanQuery query, JqValue result, ICollection<string> output)
    {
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

        output.Add(JqRun.Raw(answer));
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
}
