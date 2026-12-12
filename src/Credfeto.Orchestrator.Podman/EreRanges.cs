using System;

namespace Credfeto.Orchestrator.Podman;

// The members of a bracket list whose non-ASCII characters depend on the locale (EreCharClass): the ranges a-z,
// 0-9 and 1-9, any other range, and the literals s and i
[Flags]
internal enum EreRanges
{
    NONE = 0,
    LETTERS = 1,
    DIGITS = 2,
    NON_ZERO_DIGITS = 4,
    OTHER = 8,
    LONG_S = 16,
    DOTLESS_I = 32,
}
