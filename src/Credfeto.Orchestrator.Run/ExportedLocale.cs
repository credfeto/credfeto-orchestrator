using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// The locale the commands bash ran took from the environment it exported to them
internal static class ExportedLocale
{
    // "${LC_ALL:-${<category>:-${LANG:-}}}" of the environment bash's commands get
    public static byte[] Of(IReadOnlyList<ReadOnlyMemory<byte>> environment, string category)
    {
        string[] names = ["LC_ALL", category, "LANG"];

        foreach (string name in names)
        {
            byte[] value = Value(environment: environment, name: name);

            if (value.Length > 0)
            {
                return value;
            }
        }

        return [];
    }

    // Whether a program bash ran reads its text as UTF-8 (StateTextLocales.IsUtf8 of its LC_CTYPE), null for a locale
    // the tool does not know
    public static bool? IsUtf8(IReadOnlyList<ReadOnlyMemory<byte>> environment)
    {
        byte[] ctype = Of(environment: environment, category: "LC_CTYPE");

        return StateTextLocales.IsUtf8(Encoding.UTF8.GetString(ctype));
    }

    // The value of the environment's entry for name, empty when it has none
    private static byte[] Value(IReadOnlyList<ReadOnlyMemory<byte>> environment, string name)
    {
        byte[] prefix = Encoding.ASCII.GetBytes(name + "=");

        foreach (ReadOnlyMemory<byte> entry in environment)
        {
            if (entry.Span.StartsWith(prefix))
            {
                return entry.Span[prefix.Length..].ToArray();
            }
        }

        return [];
    }
}
