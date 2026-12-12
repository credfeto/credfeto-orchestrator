using System;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Podman;

// A compiled EreParser pattern: a Thompson NFA run over the text one character at a time, as glibc splits it in the
// locale the program was compiled for (GlibcCharacters; positions stay byte offsets). Each state keeps only the
// earliest start that reaches it, which loses nothing because the states' futures do not depend on where a thread
// started (the subset has no back-references). That gives exactly the overall match POSIX regexec reports: the
// leftmost start, then the longest match from it (glibc: "(pushed|pushed yet)" takes "pushed yet", where a
// backtracking engine takes "pushed"). Sub-match positions are not tracked; the heuristics read only the whole match.
public sealed class EreProgram
{
    // A pattern whose counted repeats expand past this many states is refused rather than run
    private const int MAXIMUM_STATES = 100_000;

    private EreProgram(IReadOnlyList<EreState> states, int entry, SessionTextLocale locale)
    {
        this.States = states;
        this.Entry = entry;
        this.Locale = locale;
    }

    internal IReadOnlyList<EreState> States { get; }

    internal int Entry { get; }

    internal SessionTextLocale Locale { get; }

    // The pattern as LC_CTYPE C reads it: every byte a character
    public static EreProgram Compile(string pattern)
    {
        return Compile(pattern: pattern, locale: SessionTextLocale.BYTES);
    }

    public static EreProgram Compile(string pattern, SessionTextLocale locale)
    {
        EreNode node = EreParser.Parse(pattern);
        List<EreState> states = [new EreState(EreOperation.MATCH)];
        int entry = CompileNode(node: node, next: 0, states: states);

        return new(states: states, entry: entry, locale: locale);
    }

    public bool IsMatch(ReadOnlySpan<byte> text)
    {
        this.RefuseResizedCase(text);

        return new EreRun(program: this, textLength: text.Length).Find(text: text, firstOnly: true) is not null;
    }

    // The leftmost-longest match as (start, length), or null when there is none
    public (int Start, int Length)? FindLeftmostLongest(ReadOnlySpan<byte> text)
    {
        this.RefuseResizedCase(text);

        return new EreRun(program: this, textLength: text.Length).Find(text: text, firstOnly: false);
    }

    // In a UTF-8 locale glibc's REG_ICASE matcher upper-cases the text into a buffer of its own; a character whose
    // upper case has another UTF-8 length (U+017F, U+0131, U+0250 and the rest of GlibcCaseMapping's 33) makes the
    // buffer's offsets differ from the text's, and glibc then misses matches it would otherwise find (bash 5.3 /
    // glibc 2.44: "\u0250abc" does not match "abc" but "\u0250xyz abc" does). Those answers are not reproduced, so
    // such a text is refused wherever the character stands.
    private void RefuseResizedCase(ReadOnlySpan<byte> text)
    {
        if (this.Locale is not (SessionTextLocale.UTF8 or SessionTextLocale.UTF8_ENGLISH))
        {
            return;
        }

        while (!text.IsEmpty)
        {
            int length = GlibcCharacters.Next(text: text, locale: this.Locale, codePoint: out int codePoint);

            if (GlibcCaseMapping.UpperCaseChangesLength(codePoint))
            {
                throw new PodmanRefusedException(
                    "the text holds a character whose upper case has another UTF-8 length, where glibc's "
                        + "case-blind matching goes wrong in ways the tool does not reproduce"
                );
            }

            text = text[length..];
        }
    }

    // Compiles node so that it continues at state next, and returns the state it starts at
    private static int CompileNode(EreNode node, int next, List<EreState> states)
    {
        if (states.Count > MAXIMUM_STATES)
        {
            throw new PodmanRefusedException("a pattern's repeats expand to too many states to run");
        }

        return node.Kind switch
        {
            EreNodeKind.ATOM => Add(states: states, state: new(EreOperation.CHARACTER, node.Characters, next)),
            EreNodeKind.ANCHOR => Add(
                states: states,
                state: new(node.Begin ? EreOperation.BEGIN : EreOperation.END, null, next)
            ),
            EreNodeKind.SEQUENCE => CompileSequence(items: node.Items, next: next, states: states),
            EreNodeKind.ALTERNATION => CompileAlternation(branches: node.Items, next: next, states: states),
            EreNodeKind.REPEAT => CompileRepeat(repeat: node, next: next, states: states),
            _ => throw new PodmanRefusedException("a pattern holds a construct the matcher does not know"),
        };
    }

    private static int CompileSequence(IReadOnlyList<EreNode> items, int next, List<EreState> states)
    {
        int entry = next;

        for (int index = items.Count - 1; index >= 0; index--)
        {
            entry = CompileNode(node: items[index], next: entry, states: states);
        }

        return entry;
    }

    private static int CompileAlternation(IReadOnlyList<EreNode> branches, int next, List<EreState> states)
    {
        int entry = CompileNode(node: branches[^1], next: next, states: states);

        for (int index = branches.Count - 2; index >= 0; index--)
        {
            int branch = CompileNode(node: branches[index], next: next, states: states);
            entry = Add(states: states, state: new(EreOperation.SPLIT, null, branch, entry));
        }

        return entry;
    }

    // item{m,n} is m copies of item followed by n - m optional copies; item{m,} is m copies followed by item*
    private static int CompileRepeat(EreNode repeat, int next, List<EreState> states)
    {
        int entry;

        if (repeat.Maximum == EreNode.Unbounded)
        {
            entry = Add(states: states, state: new(EreOperation.SPLIT, null, next, next));
            int body = CompileNode(node: repeat.Items[0], next: entry, states: states);
            states[entry] = new(EreOperation.SPLIT, null, body, next);
        }
        else
        {
            entry = next;

            for (int optional = repeat.Minimum; optional < repeat.Maximum; optional++)
            {
                int body = CompileNode(node: repeat.Items[0], next: entry, states: states);
                entry = Add(states: states, state: new(EreOperation.SPLIT, null, body, entry));
            }
        }

        for (int copy = 0; copy < repeat.Minimum; copy++)
        {
            entry = CompileNode(node: repeat.Items[0], next: entry, states: states);
        }

        return entry;
    }

    private static int Add(List<EreState> states, EreState state)
    {
        states.Add(state);

        return states.Count - 1;
    }
}
