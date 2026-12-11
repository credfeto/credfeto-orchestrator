using System;
using System.Collections.Generic;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// How jq 1.8.2 runs a program over the text a read is given (#252, slice 75 of ~98), so a read written as the program's
// steps prints what the shell's $(jq ...) gives and fails exactly where jq exits non-zero:
// - the input is read as jq reads it (JqTextInput); text that is not JSON after the texts read fails, whatever was
//   printed before it
// - the program runs once a text, and what each run prints is kept up to the point it fails: jq goes on to the next
//   text and its exit status is the last run's, so only a failure of the last text fails the read
// - with -s the texts are one array and the program runs once
// - the command substitution that reads jq's output drops its NULs
internal static class JqProgramRun
{
    private const string NEW_LINE = "\n";

    // One run of the program over one input, adding what it prints to the output; a JqException is jq's error
    public delegate void Program(JqValue input, ICollection<string> output);

    // jq <program> over each JSON text of the input: the output, or null with the reason where jq exits non-zero
    public static string? EachText(string input, Program program, out string problem)
    {
        JqInput texts = JqTextInput.Read(input);
        List<string> output = [];
        string failure = string.Empty;

        foreach (JqValue text in texts.Values)
        {
            failure = Run(program: program, input: text, output: output);
        }

        if (!texts.Complete)
        {
            problem = "the input is not JSON, so jq fails on it";

            return null;
        }

        return Printed(output: output, failure: failure, problem: out problem);
    }

    // jq -s <program>: the texts of the input as one array, the program run once over it
    public static string? Slurped(string input, Program program, out string problem)
    {
        JqInput texts = JqTextInput.Read(input);

        if (!texts.Complete)
        {
            problem = "the input is not JSON, so jq fails on it";

            return null;
        }

        List<string> output = [];
        string failure = Run(program: program, input: JqValue.FromArray(texts.Values), output: output);

        return Printed(output: output, failure: failure, problem: out problem);
    }

    // What jq -c prints for a value: compact JSON on a line
    public static string Compact(JqValue value)
    {
        return JqFormatter.ToJson(value) + NEW_LINE;
    }

    // What jq -r prints for a value: a string as itself, anything else as indented JSON, on a line
    public static string Raw(JqValue value)
    {
        return (value.Kind == JqKind.TEXT ? value.Text : JqFormatter.ToIndentedJson(value)) + NEW_LINE;
    }

    // first, which is .[0]: null for null or an empty array, and an error for anything that is not an array
    public static JqValue First(JqValue value)
    {
        return value.Kind switch
        {
            JqKind.NULL => JqValue.Null,
            JqKind.ARRAY => value.Items.Count == 0 ? JqValue.Null : value.Items[0],
            _ => throw new JqException($"Cannot index {value.TypeName()} with number"),
        };
    }

    // .a.b.c: each step jq's .name, which fails on anything that is not an object or null
    public static JqValue Path(JqValue value, params string[] names)
    {
        JqValue current = value;

        foreach (string name in names)
        {
            current = JqOps.Field(value: current, name: name);
        }

        return current;
    }

    // .name // [], each item of which a read iterates
    public static JqValue FieldOrEmptyArray(JqValue value, string name)
    {
        return JqOps.Alternative(value: JqOps.Field(value: value, name: name), fallback: JqValue.EmptyArray);
    }

    // The reason the run failed, or empty when it did not
    private static string Run(Program program, JqValue input, ICollection<string> output)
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

    private static string? Printed(List<string> output, string failure, out string problem)
    {
        if (failure.Length != 0)
        {
            problem = failure;

            return null;
        }

        problem = string.Empty;

        return string.Concat(output)
            .Replace(oldValue: "\0", newValue: string.Empty, comparisonType: StringComparison.Ordinal);
    }
}
