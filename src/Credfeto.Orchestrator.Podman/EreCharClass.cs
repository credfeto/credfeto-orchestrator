using System;
using Credfeto.Orchestrator.Git;

namespace Credfeto.Orchestrator.Podman;

// The characters one ERE atom (a literal, ".", or a bracket list) matches under REG_ICASE, as glibc 2.44's regexec
// matches them in a SessionTextLocale (probed over every code point up to U+1FFFFF, the 5- and 6-byte forms and every
// lone byte). glibc upper-cases the pattern and the text before it matches, so an atom takes a character when it
// takes the character's upper case:
// - ASCII: the same in every locale; a letter matches in either case.
// - LC_CTYPE C: a byte of 0x80 or more is no letter, digit or space, so only "." and a negated list match it.
// - UTF-8: "." and a negated list take every character glibc decodes and no byte it cannot; a literal s or i (in a
//   list too) also takes U+017F and U+0131, whose upper case is S and I (U+212A and U+0130 are their own upper
//   case, so k and i do not take them); [a-z] takes those two as well, and with an English collation every
//   character EnglishBracketRanges lists, as [0-9] and [1-9] take EnglishCharacterRanges' and EnglishBracketRanges'
//   digits there. Another range is known only over ASCII, so a non-ASCII character tested against one is refused.
// NUL never reaches the matcher.
internal sealed class EreCharClass
{
    private const int LONG_S = 0x17F;
    private const int DOTLESS_I = 0x131;

    private readonly bool[] _ascii;
    private readonly bool _negated;
    private readonly EreRanges _ranges;

    private EreCharClass(bool[] ascii, bool negated, EreRanges ranges)
    {
        this._ascii = ascii;
        this._negated = negated;
        this._ranges = ranges;
    }

    public static EreCharClass Any()
    {
        return FromMembers(members: new bool[128], negated: true, ranges: EreRanges.NONE);
    }

    public static EreCharClass Literal(byte literal)
    {
        bool[] members = new bool[128];
        members[ShellText.ToLowerAscii(literal)] = true;

        return FromMembers(members: members, negated: false, ranges: EreRanges.NONE);
    }

    // members holds lower-case letters, digits and other printable ASCII only (the parser refuses upper-case
    // members), indexed by byte; ranges says which ranges they came from
    public static EreCharClass FromMembers(bool[] members, bool negated, EreRanges ranges)
    {
        bool[] ascii = new bool[128];

        for (int value = 0; value < ascii.Length; value++)
        {
            ascii[value] = members[ShellText.ToLowerAscii((byte)value)] != negated;
        }

        if (members['s'])
        {
            ranges |= EreRanges.LONG_S;
        }

        if (members['i'])
        {
            ranges |= EreRanges.DOTLESS_I;
        }

        return new(ascii: ascii, negated: negated, ranges: ranges);
    }

    // Whether the atom takes the character GlibcCharacters.Next read (UNDECODED for a byte glibc cannot decode)
    public bool Matches(int codePoint, SessionTextLocale locale)
    {
        if (codePoint is >= 0 and < 0x80)
        {
            return this._ascii[codePoint];
        }

        if (locale is SessionTextLocale.BYTES or SessionTextLocale.ASCII)
        {
            return this._negated;
        }

        return codePoint != GlibcCharacters.UNDECODED
            && this.IsMember(codePoint: codePoint, locale: locale) != this._negated;
    }

    private bool IsMember(int codePoint, SessionTextLocale locale)
    {
        if ((this._ranges & EreRanges.OTHER) != EreRanges.NONE)
        {
            throw new PodmanRefusedException(
                "a pattern's bracket range other than a-z, 0-9 or 1-9 met a character that is not ASCII"
            );
        }

        bool english = locale == SessionTextLocale.UTF8_ENGLISH;

        return codePoint switch
        {
            LONG_S when this.Has(EreRanges.LONG_S | EreRanges.LETTERS) => true,
            DOTLESS_I when this.Has(EreRanges.DOTLESS_I | EreRanges.LETTERS) => true,
            _ => english && this.IsEnglishMember(codePoint),
        };
    }

    private bool IsEnglishMember(int codePoint)
    {
        return this.Has(EreRanges.LETTERS) && EnglishBracketRanges.IsLetterIgnoringCase(codePoint)
            || this.Has(EreRanges.DIGITS) && EnglishCharacterRanges.IsDigit(codePoint)
            || this.Has(EreRanges.NON_ZERO_DIGITS) && EnglishBracketRanges.IsNonZeroDigit(codePoint);
    }

    private bool Has(EreRanges any)
    {
        return (this._ranges & any) != EreRanges.NONE;
    }
}
