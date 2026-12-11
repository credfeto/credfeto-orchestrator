using System.Globalization;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// What jq reads from a list the shell pipes in (#252): the text, already decoded as jq decodes bytes
// (JqUtf8.Decode), with a byte order mark at the start skipped, read as jq 1.8.2 reads a stream of JSON texts
// (JqStreamReader): a lone low surrogate escape reads as U+FFFD, a lone high one ends the stream there
internal static class JqTextInput
{
    private const char BYTE_ORDER_MARK = (char)0xFEFF;

    public static JqInput Read(string text)
    {
        return JqStreamReader.Read(text.Length != 0 && text[0] == BYTE_ORDER_MARK ? text[1..] : text);
    }

    // The input's one JSON text, or null with the reason when it holds none, more than one, or text that is not JSON
    // after it: jq would then print nothing, run its filter once a text, or fail
    public static JqValue? Single(string text, out string problem)
    {
        return Single(text: text, subject: "the list", problem: out problem);
    }

    // As Single, naming what the input is (<subject>, such as "the pull request") in the reason
    public static JqValue? Single(string text, string subject, out string problem)
    {
        JqInput input = Read(text);

        if (!input.Complete)
        {
            problem = subject + " is not JSON, so jq fails on it";

            return null;
        }

        if (input.Values.Count != 1)
        {
            problem =
                subject
                + " holds "
                + input.Values.Count.ToString(CultureInfo.InvariantCulture)
                + " JSON texts, not one";

            return null;
        }

        problem = string.Empty;

        return input.Values[0];
    }
}
