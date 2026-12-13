using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Credfeto.Orchestrator.State.Tests;

// The option names and ids as the post-slice save_project_cache sends them to state save-project-cache: a
// "<name>\t<id>\n" line per option while no name or id holds a tab or a newline, else an empty line and then a line
// for each name and each id, with every backslash doubled, every newline written \n and every tab \t
internal static class ProjectCacheStdin
{
    private const byte NEWLINE = (byte)'\n';
    private const byte TAB = (byte)'\t';
    private const byte BACKSLASH = (byte)'\\';

    // A parity case's options, each a [name, id] pair of printf %b text
    public static IReadOnlyList<(byte[] Name, byte[] Id)> Options(JsonElement parity)
    {
        return
        [
            .. parity
                .GetProperty("options")
                .EnumerateArray()
                .Select(option =>
                    (
                        PrintfEscapes.Decode(option[0].GetString() ?? string.Empty),
                        PrintfEscapes.Decode(option[1].GetString() ?? string.Empty)
                    )
                ),
        ];
    }

    public static byte[] Encode(IReadOnlyList<(byte[] Name, byte[] Id)> options)
    {
        List<byte> bytes = [];

        if (!options.Any(option => HoldsLineBreakOrTab(option.Name) || HoldsLineBreakOrTab(option.Id)))
        {
            foreach ((byte[] name, byte[] id) in options)
            {
                bytes.AddRange(name);
                bytes.Add(TAB);
                bytes.AddRange(id);
                bytes.Add(NEWLINE);
            }

            return [.. bytes];
        }

        bytes.Add(NEWLINE);

        foreach ((byte[] name, byte[] id) in options)
        {
            AddEscaped(bytes: bytes, text: name);
            AddEscaped(bytes: bytes, text: id);
        }

        return [.. bytes];
    }

    private static bool HoldsLineBreakOrTab(byte[] text)
    {
        return text.Contains(NEWLINE) || text.Contains(TAB);
    }

    private static void AddEscaped(List<byte> bytes, byte[] text)
    {
        foreach (byte value in text)
        {
            switch (value)
            {
                case BACKSLASH:
                    bytes.Add(BACKSLASH);
                    bytes.Add(BACKSLASH);

                    break;
                case NEWLINE:
                    bytes.Add(BACKSLASH);
                    bytes.Add((byte)'n');

                    break;
                case TAB:
                    bytes.Add(BACKSLASH);
                    bytes.Add((byte)'t');

                    break;
                default:
                    bytes.Add(value);

                    break;
            }
        }

        bytes.Add(NEWLINE);
    }
}
