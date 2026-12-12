using System.Collections.Generic;

namespace Credfeto.Orchestrator.Jq;

// How jq 1.8.2 runs a program over its input texts (main.c): once a text, in order, printing what each run prints up
// to the point it fails. A failed run does not stop jq: its exit status is the last run's, so only a failure of the
// last text fails. A parse error after some texts fails after their output; no texts at all print nothing and succeed.
public static class JqRun
{
    private const string NEW_LINE = "\n";

    public static JqRunResult EachText(JqInput texts, JqProgram program)
    {
        List<string> output = [];
        string failure = string.Empty;

        foreach (JqValue text in texts.Values)
        {
            failure = Run(program: program, input: text, output: output);
        }

        string printed = string.Concat(output);

        return texts.Complete
            ? new(Output: printed, Succeeded: failure.Length == 0, Problem: failure)
            : new(Output: printed, Succeeded: false, Problem: "the input is not JSON, so jq fails on it");
    }

    // What jq -r prints for a value: a string as itself, anything else as indented JSON, on a line
    public static string Raw(JqValue value)
    {
        return (value.Kind == JqKind.TEXT ? value.Text : JqFormatter.ToIndentedJson(value)) + NEW_LINE;
    }

    // The reason the run failed, or empty when it did not
    private static string Run(JqProgram program, JqValue input, ICollection<string> output)
    {
        try
        {
            program(input: input, output: output);

            return string.Empty;
        }
        catch (JqException exception)
        {
            return "jq fails on the input: " + exception.Message;
        }
    }
}
