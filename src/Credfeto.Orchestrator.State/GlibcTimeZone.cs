using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Text;

namespace Credfeto.Orchestrator.State;

// The local time zone of one process as glibc 2.44 sets it up from TZ and TZDIR (time/tzset.c tzset_internal,
// __tzset_parse_tz; time/tzfile.c __tzfile_read, __tzfile_default, __tzfile_compute) and converts with it
// (__tz_convert, localtime_r and mktime). TZ unset reads /etc/localtime, an empty TZ the zone file Universal, and any
// other value (a leading colon dropped) first the zone file it names (under TZDIR, or /usr/share/zoneinfo, unless it
// starts with '/'), then, when that cannot be read as a zone file, the POSIX TZ string it is; a DST zone with no rules
// takes its transitions from the posixrules file. That file is read again at each tzset, and glibc's rule_dstoff
// keeps the DST offset of the last read, so from the second tzset (mktime's) on the transitions into standard time
// move with the standard offset and the others not at all. The process state (whether tzset ran, the TZ it read, the
// zone, rule_dstoff, mktime's localtime_offset) lives in the instance: use a new one for each process.
[SupportedOSPlatform("linux")]
public sealed class GlibcTimeZone
{
    private const string DEFAULT_ZONE = "/etc/localtime";
    private const string DEFAULT_DIRECTORY = "/usr/share/zoneinfo";
    private const string DEFAULT_RULES = "posixrules";
    private const string UNIVERSAL = "Universal";

    private const uint TYPE_BITS = 0xF000;
    private const uint REGULAR_FILE = 0x8000;
    private const uint DIRECTORY = 0x4000;
    private const uint SOCKET = 0xC000;

    private readonly string? _directory;
    private readonly string? _timeZone;
    private GlibcTzFile? _file;
    private bool _initialised;
    private long _mktimeOffset;
    private string? _oldTimeZone;
    private long _ruleDaylightOffset;
    private IReadOnlyList<GlibcTzRule> _rules = GlibcPosixTimeZone.NewRules();

    // timeZone and directory are the process's TZ and TZDIR, null when unset
    public GlibcTimeZone(string? timeZone, string? directory)
    {
        this._timeZone = timeZone;
        this._directory = directory;
    }

    // Whether the zone came from the zone file TZ names (or /etc/localtime), rather than a POSIX TZ string or UTC
    public bool FromZoneFile { get; private set; }

    // tzset_internal: always is true for tzset and mktime, false for localtime_r
    public void Tzset(bool always)
    {
        if (this._initialised && !always)
        {
            return;
        }

        this._initialised = true;
        string? name = this._timeZone is { Length: 0 } ? UNIVERSAL : this._timeZone;

        if (name is { Length: > 0 } && name[0] == ':')
        {
            name = name[1..];
        }

        if (
            this._oldTimeZone is not null
            && name is not null
            && StringComparer.Ordinal.Equals(x: name, y: this._oldTimeZone)
        )
        {
            return;
        }

        name ??= DEFAULT_ZONE;
        this._oldTimeZone = name;
        this._file = this.ReadZoneFile(name);
        this.FromZoneFile = this._file is not null;

        if (this._file is not null)
        {
            return;
        }

        if (name.Length == 0 || StringComparer.Ordinal.Equals(x: name, y: DEFAULT_ZONE))
        {
            // UTC
            this._rules = GlibcPosixTimeZone.NewRules();

            return;
        }

        this.ParseTimeZone(Encoding.UTF8.GetBytes(name));
    }

    // localtime_r: null when the year does not fit
    public BrokenDownTime? LocalTime(long time)
    {
        this.Tzset(always: false);
        BrokenDownTime broken = new();
        long correction = 0;
        int hit = 0;

        if (this._file is { } file)
        {
            (GlibcTzType? type, correction, hit) = file.Compute(time);

            if (type is { } found)
            {
                broken.IsDst = found.IsDst;
                broken.UtcOffset = found.Offset;
            }
            else
            {
                FromFooter(file: file, time: time, broken: broken);
            }
        }
        else
        {
            if (!GlibcCalendar.TryOffTime(time: time, offset: 0, broken: broken))
            {
                return null;
            }

            (broken.IsDst, broken.UtcOffset) = GlibcPosixTimeZone.Compute(
                time: time,
                year: broken.Year + GlibcCalendar.TM_YEAR_BASE,
                rules: this._rules
            );
        }

        if (!GlibcCalendar.TryOffTime(time: time, offset: broken.UtcOffset - correction, broken: broken))
        {
            return null;
        }

        broken.Second += hit;

        return broken;
    }

    // mktime (tzset, then __mktime_internal with this process's localtime_offset) for a time whose daylight saving is
    // unknown: the time, with broken normalised; null when mktime fails
    public long? Mktime(BrokenDownTime broken)
    {
        this.Tzset(always: true);

        return GlibcMktime.Mktime(broken: broken, convert: this.LocalTime, offset: ref this._mktimeOffset);
    }

    // After the last transition: the footer's POSIX rules, read afresh each time, for the UTC year; the last
    // transition's type when the year does not fit
    private static void FromFooter(GlibcTzFile file, long time, BrokenDownTime broken)
    {
        IReadOnlyList<GlibcTzRule> rules = GlibcPosixTimeZone.NewRules();
        GlibcPosixTimeZone.ReadZones(text: file.Footer ?? [], rules: rules, wantsDefault: out bool wantsDefault);

        if (wantsDefault)
        {
            throw new StateRefusedException(
                "the zone file's TZ string names a DST zone with no rules, which makes glibc reread posixrules"
            );
        }

        if (!GlibcCalendar.TryOffTime(time: time, offset: 0, broken: broken))
        {
            GlibcTzType last = file.LastType();
            broken.IsDst = last.IsDst;
            broken.UtcOffset = last.Offset;

            return;
        }

        (broken.IsDst, broken.UtcOffset) = GlibcPosixTimeZone.Compute(
            time: time,
            year: broken.Year + GlibcCalendar.TM_YEAR_BASE,
            rules: rules
        );
    }

    // __tzset_parse_tz for TZ itself, with __tzfile_default for a DST zone with no rules
    private void ParseTimeZone(byte[] text)
    {
        IReadOnlyList<GlibcTzRule> rules = GlibcPosixTimeZone.NewRules();
        int position = GlibcPosixTimeZone.ReadZones(text: text, rules: rules, wantsDefault: out bool wantsDefault);
        this._rules = rules;

        if (!wantsDefault)
        {
            return;
        }

        this.DefaultRules(standardOffset: rules[0].Offset, daylightOffset: rules[1].Offset);

        if (this._file is not null)
        {
            // glibc forgets the TZ it read, so the next tzset reads it all again
            this._oldTimeZone = null;

            return;
        }

        GlibcPosixTimeZone.ReadRules(text: text, position: position, rules: rules);
    }

    // __tzfile_default
    private void DefaultRules(long standardOffset, long daylightOffset)
    {
        GlibcTzFile? rules = this.ReadZoneFile(DEFAULT_RULES);

        if (rules is null)
        {
            return;
        }

        if (rules.DaylightOffset is { } offset)
        {
            this._ruleDaylightOffset = offset;
        }

        if (rules.Types.Length < 2)
        {
            this._file = null;

            return;
        }

        this._file = rules.WithDefaultRules(
            standardOffset: standardOffset,
            daylightOffset: daylightOffset,
            ruleDaylightOffset: this._ruleDaylightOffset
        );
        this._ruleDaylightOffset = daylightOffset;
    }

    // __tzfile_read: null when glibc cannot use the file (nothing there, not a zone file, a directory, unreadable)
    private GlibcTzFile? ReadZoneFile(string name)
    {
        this._file = null;

        if (name.Length == 0)
        {
            return null;
        }

        string directory = this._directory is { Length: > 0 } given ? given : DEFAULT_DIRECTORY;
        string path = name[0] == '/' ? name : directory + "/" + name;

        return ReadBytes(path) is { } content ? GlibcTzFile.Read(content) : null;
    }

    // What fopen and fread give glibc: a regular file's bytes; nothing for a directory, a socket or a path that
    // cannot be opened. A FIFO or a device is refused: glibc would wait on it or read the device
    private static byte[]? ReadBytes(string path)
    {
        if (UnixFiles.ModeFollowingLinks(path) is not { } mode)
        {
            return null;
        }

        switch (mode & TYPE_BITS)
        {
            case REGULAR_FILE:
                byte[] content = UnixFiles.ReadAsCat(path: path, failed: out bool failed);

                return failed ? null : content;
            case DIRECTORY:
            case SOCKET:
                return null;
            default:
                throw new StateRefusedException($"TZ names {path}, which is not a regular file glibc can read at once");
        }
    }
}
