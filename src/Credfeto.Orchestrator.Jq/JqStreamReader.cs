using System;
using System.Text;

namespace Credfeto.Orchestrator.Jq;

// How jq 1.8.2 reads a stream of JSON texts (jv_parse.c, with decNumber for numbers): Values holds every text read
// before the parser met an error, and Complete is false when it met one. The bytes are read as jq's parser reads them
// (JqTextParser): strings are unescaped as bytes and then decoded (JqUtf8.Decode), and a text the parser completes
// with the character that raises its error is lost with it. Where it differs from System.Text.Json
// (JqParser.ParseStream):
// - texts need nothing between them: 1["a"] and "a""b" are two texts each, but 1, and true} print nothing
// - a number is anything decNumber reads: a leading + or a bare point (+1, .5, 1.), inf or infinity and nan or snan
//   (with a payload of zeros) in any case (nan is a number that prints as null, an infinity the largest double), and
//   one whose adjusted exponent passes 999999999 is an infinity, while one with a digit below 1E-1147483646 is
//   rounded half up to units of 1E-1147483646 (decNumber's subnormal rounding in jq's context); a word starting with
//   nu must be null; a NUL byte ends a number's text
// - \u escapes: a lone low surrogate reads as U+FFFD, a high one not followed by an escaped low one is an error
// - an object's repeated key keeps its first place and its last value
// - at most 10000 arrays, objects and object keys open at once, so objects nest at most 5000 deep
// Only whitespace jq knows (space, tab, CR, LF) separates; a control character in a string must be escaped.
public static class JqStreamReader
{
    // Text already decoded as jq decodes bytes (JqUtf8.Decode), with no byte order mark
    public static JqInput Read(string text)
    {
        return Read(Encoding.UTF8.GetBytes(text));
    }

    // The bytes jq's parser is given, after any byte order mark (JqFileInput)
    public static JqInput Read(ReadOnlySpan<byte> bytes)
    {
        return new JqTextParser().Read(bytes);
    }
}
