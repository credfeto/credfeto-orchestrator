using System;
using System.Globalization;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The lines GNU mkdir, GNU date and util-linux flock print on stderr when main's run lock and the daily digest run them
// (slice 114 of ~122 of #252): "<program>: <message>\n", a path or date quoted as gnulib's quote() quotes it in the
// caller's locale (‘…’ when LC_CTYPE is UTF-8, '…' otherwise). Only text quote() prints as it is reaches them: the run
// refuses a state directory that holds anything else (RunLock.Refusal), and a day is a date's digits and hyphens. The
// error text is strerror's, which glibc's en_GB catalogue words as C does.
public static class GnuMessages
{
    private static readonly byte[] Utf8Open = Encoding.UTF8.GetBytes("‘");
    private static readonly byte[] Utf8Close = Encoding.UTF8.GetBytes("’");

    // mkdir: cannot create directory ‘<path>’: <error>, or cannot stat ‘<path>’: <error>
    public static byte[] MakeDirectory(MakeDirectoryFailure failure, bool utf8)
    {
        return new MessageBytes()
            .Add("mkdir: "u8)
            .Add(failure.Stat ? "cannot stat "u8 : "cannot create directory "u8)
            .Add(Quote(text: failure.Path.Span, utf8: utf8))
            .Add(": "u8)
            .Add(Encoding.ASCII.GetBytes(Describe(failure.Error)))
            .Add("\n"u8)
            .ToArray();
    }

    // flock: <descriptor>: <error>, flock's warn("%d") for a lock that failed other than because it is held
    public static byte[] Lock(int descriptor, int error)
    {
        return Encoding.ASCII.GetBytes(
            "flock: " + descriptor.ToString(CultureInfo.InvariantCulture) + ": " + Describe(error) + "\n"
        );
    }

    // date: invalid date ‘<day> -1 day’ (or +1 day), date -d's failure
    public static byte[] InvalidDate(ReadOnlySpan<byte> day, bool before, bool utf8)
    {
        byte[] asked = new MessageBytes().Add(day).Add(before ? " -1 day"u8 : " +1 day"u8).ToArray();

        return new MessageBytes()
            .Add("date: invalid date "u8)
            .Add(Quote(text: asked, utf8: utf8))
            .Add("\n"u8)
            .ToArray();
    }

    // strerror's text
    private static string Describe(int error)
    {
        return OperatingSystem.IsLinux()
            ? UnixFiles.Describe(error)
            : "errno " + error.ToString(CultureInfo.InvariantCulture);
    }

    private static byte[] Quote(ReadOnlySpan<byte> text, bool utf8)
    {
        return utf8
            ? new MessageBytes().Add(Utf8Open).Add(text).Add(Utf8Close).ToArray()
            : new MessageBytes().Add("'"u8).Add(text).Add("'"u8).ToArray();
    }
}
