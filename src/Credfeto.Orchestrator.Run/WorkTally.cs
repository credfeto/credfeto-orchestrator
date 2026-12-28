using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// What a step of oneshot's Work block (slice 127 of 128 of #252) has counted and recorded so far, and the answer it
// gives: the step's name, the verdict, how many errors, unchanged and Blocked items main adds, whether the repository
// is unmarked from skip_repos ("always", "new" when it was not active before this item, or empty), die's message (or
// another line the shell prints), the step's values, then each status main records, all NUL-ended
public sealed class WorkTally
{
    public const string CONTINUE = "continue";

    public const string SKIP = "skip";

    public const string DIED = "died";

    public const string UNMARK_ALWAYS = "always";

    public const string UNMARK_NEW = "new";

    private readonly List<string> _statuses = [];

    public WorkTally(string step)
    {
        this.Step = step;
    }

    public string Step { get; }

    public int Errors { get; private set; }

    public int Unchanged { get; private set; }

    public int Blocked { get; private set; }

    public string Unmark { get; set; } = string.Empty;

    public IReadOnlyList<string> Statuses => this._statuses;

    // An error main counts, with the status it records for it
    public void Error(string status)
    {
        ++this.Errors;
        this._statuses.Add(status);
    }

    // An error main counts with nothing recorded
    public void Error()
    {
        ++this.Errors;
    }

    public void CountUnchanged(string status)
    {
        ++this.Unchanged;
        this._statuses.Add(status);
    }

    public void CountBlocked(string status)
    {
        ++this.Blocked;
        this._statuses.Add(status);
    }

    // A status main records with nothing counted
    public void Record(string status)
    {
        this._statuses.Add(status);
    }

    public WorkAnswer Answer(string verdict, IReadOnlyList<string> values, string message)
    {
        return new(Tally: this, Verdict: verdict, Values: values, Message: message);
    }

    public WorkAnswer Answer(string verdict, IReadOnlyList<string> values)
    {
        return this.Answer(verdict: verdict, values: values, message: string.Empty);
    }

    // The answer of a step that died, with die's message, its values empty
    public WorkAnswer Death(string message, int valueCount)
    {
        return this.Answer(verdict: DIED, values: new string[valueCount], message: message);
    }

    public byte[] Bytes(WorkAnswer answer)
    {
        StringBuilder text = new();
        string[] head =
        [
            this.Step,
            answer.Verdict,
            Digit(this.Errors),
            Digit(this.Unchanged),
            Digit(this.Blocked),
            this.Unmark,
            answer.Message,
        ];

        foreach (string field in (IEnumerable<string>)[.. head, .. answer.Values, .. this._statuses])
        {
            text.Append(field).Append('\0');
        }

        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string Digit(int count)
    {
        return ((char)('0' + count)).ToString();
    }
}
