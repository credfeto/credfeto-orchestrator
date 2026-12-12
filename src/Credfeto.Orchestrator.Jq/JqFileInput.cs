using System;

namespace Credfeto.Orchestrator.Jq;

// What jq 1.8.2 reads from a file of JSON texts (jq <program> <file>): its exact bytes, NULs included, as the parser
// reads them (JqStreamReader), after a byte order mark (EF BB BF), which is skipped (jv_parser_set_buf). A file that
// is only the start of one (EF, or EF BB) holds no text; one that starts like a byte order mark and then breaks off
// fails ("Malformed BOM") before any text is read.
public static class JqFileInput
{
    private static ReadOnlySpan<byte> ByteOrderMark => [0xEF, 0xBB, 0xBF];

    public static JqInput Read(ReadOnlySpan<byte> file)
    {
        int matched = 0;

        while (matched < ByteOrderMark.Length && matched < file.Length && file[matched] == ByteOrderMark[matched])
        {
            matched++;
        }

        if (matched == ByteOrderMark.Length || matched == 0)
        {
            return JqStreamReader.Read(file[matched..]);
        }

        return new(Values: [], Complete: matched == file.Length);
    }
}
