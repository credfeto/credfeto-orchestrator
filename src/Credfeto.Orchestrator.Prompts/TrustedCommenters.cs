using System;
using System.Text;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Prompts;

// _build_trusted_commenters_section: the header, then what $(jq -r '.[] | "- \(.)"' 2>/dev/null) keeps of the logins
// JSON. jq reads a stream of JSON texts up to the first that is not JSON (a byte order mark at the start skipped,
// bytes that are not UTF-8 read as U+FFFD), prints a line for each item of an array and each value of an object,
// skips any other text (.[] fails on it and jq goes on to the next), prints a string as it is and anything else as
// compact JSON, and the command substitution drops every NUL. fetch_trusted_logins always prints one array of
// strings; any other shape gets what jq gives it
internal static class TrustedCommenters
{
    private const char BYTE_ORDER_MARK = '﻿';

    public static string Section(PromptTemplateSet templates, string loginsJson)
    {
        if (loginsJson.Length == 0 || StringComparer.Ordinal.Equals(x: loginsJson, y: "null"))
        {
            return string.Empty;
        }

        StringBuilder text = new(BashText.Line(templates.Text("TrustedCommentersHeader")));

        foreach (JqValue value in JqStreamReader.Read(JqText(loginsJson)).Values)
        {
            foreach (JqValue login in JqBuiltins.IterateOptional(value))
            {
                string line = JqFormatter
                    .Raw(login)
                    .Replace(oldValue: "\0", newValue: string.Empty, comparisonType: StringComparison.Ordinal);
                text.Append("- ").Append(line).Append('\n');
            }
        }

        return text.ToString();
    }

    // The logins as jq reads its input: the bytes bash passed, decoded as jq decodes them
    private static string JqText(string loginsJson)
    {
        string text = JqUtf8.Decode(RawText.Encode(loginsJson));

        return text.Length != 0 && text[0] == BYTE_ORDER_MARK ? text[1..] : text;
    }
}
