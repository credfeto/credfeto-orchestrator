using System;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.Run;

// bash's [[ text =~ pattern ]] (slice 115 of ~122): glibc's regcomp with REG_EXTENDED and regexec, in the locale bash
// took from its environment (LC_ALL, then each LC_* category, then LANG), so a bracket range such as [0-9] or [A-Za-z]
// matches what it matched in bash, the characters a UTF-8 locale's collation puts in the range included. The locale is
// this thread's for the two calls only (uselocale), so nothing else in the process sees it; the C locale stands in when
// the environment names none that loads, as it did for bash.
[SupportedOSPlatform("linux")]
internal static class ShellRegex
{
    // glibc's LC_ALL_MASK: every category's bit but LC_ALL's own (6)
    private const int ALL_CATEGORIES = 0x1FBF;

    private const int EXTENDED = 1;

    // glibc's regex_t is 64 bytes on x64 and arm64
    private const int REGEX_BYTES = 256;

    private static readonly byte[] FromEnvironment = [0];

    private static readonly byte[] Posix = "C\0"u8.ToArray();

    public static bool Matches(ReadOnlySpan<byte> pattern, ReadOnlySpan<byte> text)
    {
        IntPtr locale = NativeMethods.NewLocale(mask: ALL_CATEGORIES, locale: FromEnvironment, baseLocale: IntPtr.Zero);

        if (locale == IntPtr.Zero)
        {
            locale = NativeMethods.NewLocale(mask: ALL_CATEGORIES, locale: Posix, baseLocale: IntPtr.Zero);
        }

        if (locale == IntPtr.Zero)
        {
            return false;
        }

        IntPtr previous = NativeMethods.UseLocale(locale);
        IntPtr regex = Marshal.AllocHGlobal(REGEX_BYTES);

        try
        {
            if (NativeMethods.RegexCompile(regex: regex, pattern: Terminated(pattern), flags: EXTENDED) != 0)
            {
                return false;
            }

            try
            {
                return NativeMethods.RegexExecute(
                        regex: regex,
                        text: Terminated(text),
                        count: 0,
                        matches: IntPtr.Zero,
                        flags: 0
                    ) == 0;
            }
            finally
            {
                NativeMethods.RegexFree(regex);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(regex);
            _ = NativeMethods.UseLocale(previous);
            NativeMethods.FreeLocale(locale);
        }
    }

    private static byte[] Terminated(ReadOnlySpan<byte> text)
    {
        return [.. text, 0];
    }
}
