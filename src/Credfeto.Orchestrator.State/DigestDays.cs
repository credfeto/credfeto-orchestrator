using System.Runtime.Versioning;

namespace Credfeto.Orchestrator.State;

// The days the digest works out with date_days_before, each run of date at most once, when bash would first run it:
// yesterday (today -1 day) and the earliest day still on record (today minus the retention period)
[SupportedOSPlatform("linux")]
public sealed class DigestDays
{
    private bool _earliestKnown;
    private string? _earliest;
    private bool _yesterdayKnown;
    private string? _yesterday;

    public DigestDays(string today, string retentionDays, string? timeZone, string? directory)
    {
        this.Today = today;
        this.RetentionDays = retentionDays;
        this.TimeZone = timeZone;
        this.Directory = directory;
    }

    public string Today { get; }

    public string RetentionDays { get; }

    public string? TimeZone { get; }

    public string? Directory { get; }

    // date_days_before today 1: null when date fails
    public string? Yesterday()
    {
        if (!this._yesterdayKnown)
        {
            this._yesterday = StateCalendar.DaysBefore(
                day: this.Today,
                days: "1",
                timeZone: this.TimeZone,
                directory: this.Directory
            );
            this._yesterdayKnown = true;
        }

        return this._yesterday;
    }

    // date_days_before today retention: null when date fails
    public string? Earliest()
    {
        if (!this._earliestKnown)
        {
            this._earliest = StateCalendar.DaysBefore(
                day: this.Today,
                days: this.RetentionDays,
                timeZone: this.TimeZone,
                directory: this.Directory
            );
            this._earliestKnown = true;
        }

        return this._earliest;
    }
}
