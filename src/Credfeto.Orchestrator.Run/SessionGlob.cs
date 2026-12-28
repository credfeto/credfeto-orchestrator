using System;

namespace Credfeto.Orchestrator.Run;

// bash's [[ name == pattern ]] with the pattern unquoted (slice 127 of 128 of #252, the secret-file masks): * any run,
// ? any one character, [...] a set (! or ^ first negates it, a-z a range), a backslash quoting the next character;
// a set that is not closed is the literal [
public static class SessionGlob
{
    public static bool Matches(string pattern, string text)
    {
        return Match(pattern: pattern, text: text, p: 0, t: 0);
    }

    private static bool Match(string pattern, string text, int p, int t)
    {
        while (p < pattern.Length)
        {
            char current = pattern[p];

            if (current == '*')
            {
                return Star(pattern: pattern, text: text, p: p + 1, t: t);
            }

            if (t >= text.Length)
            {
                return false;
            }

            int next = Single(pattern: pattern, p: p, character: text[t]);

            if (next < 0)
            {
                return false;
            }

            p = next;
            ++t;
        }

        return t == text.Length;
    }

    private static bool Star(string pattern, string text, int p, int t)
    {
        for (int start = t; start <= text.Length; ++start)
        {
            if (Match(pattern: pattern, text: text, p: p, t: start))
            {
                return true;
            }
        }

        return false;
    }

    // Where the pattern goes on after the element at p when it matches the character, or -1 when it does not
    private static int Single(string pattern, int p, char character)
    {
        char current = pattern[p];

        if (current == '?')
        {
            return p + 1;
        }

        if (current == '[')
        {
            int end = SetEnd(pattern: pattern, p: p);

            if (end > 0)
            {
                return InSet(pattern: pattern, start: p + 1, end: end, character: character) ? end + 1 : -1;
            }
        }

        if (current == '\\' && p + 1 < pattern.Length)
        {
            return pattern[p + 1] == character ? p + 2 : -1;
        }

        return current == character ? p + 1 : -1;
    }

    // The index of the ] closing the set opened at p (a ] first in the set is a member), or -1 when none does
    private static int SetEnd(string pattern, int p)
    {
        int index = p + 1;

        if (index < pattern.Length && pattern[index] is '!' or '^')
        {
            ++index;
        }

        if (index < pattern.Length && pattern[index] == ']')
        {
            ++index;
        }

        if (index >= pattern.Length)
        {
            return -1;
        }

        int found = pattern.AsSpan(index).IndexOf(']');

        return found < 0 ? -1 : index + found;
    }

    private static bool InSet(string pattern, int start, int end, char character)
    {
        bool negated = pattern[start] is '!' or '^';
        int index = negated ? start + 1 : start;
        bool found = false;

        while (index < end)
        {
            bool range = index + 2 < end && pattern[index + 1] == '-';
            char low = pattern[index];
            char high = range ? pattern[index + 2] : low;
            found |= character >= low && character <= high;
            index += range ? 3 : 1;
        }

        return found != negated;
    }
}
