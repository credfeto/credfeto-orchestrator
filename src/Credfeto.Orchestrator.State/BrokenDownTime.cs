using System.Diagnostics;

namespace Credfeto.Orchestrator.State;

// glibc's struct tm as __offtime, localtime_r and mktime fill it in: Year counts from 1900, Month from 0 (January),
// Day is the day of the month from 1, YearDay from 0, WeekDay from 0 (Sunday); IsDst is negative when unknown and
// UtcOffset is in seconds east of UTC
[DebuggerDisplay("{Year}-{Month}-{Day} {Hour}:{Minute}:{Second} dst={IsDst} off={UtcOffset}")]
public sealed class BrokenDownTime
{
    public int Second { get; set; }

    public int Minute { get; set; }

    public int Hour { get; set; }

    public int Day { get; set; }

    public int Month { get; set; }

    public int Year { get; set; }

    public int WeekDay { get; set; }

    public int YearDay { get; set; }

    public int IsDst { get; set; }

    public long UtcOffset { get; set; }

    public BrokenDownTime Copy()
    {
        return (BrokenDownTime)this.MemberwiseClone();
    }
}
