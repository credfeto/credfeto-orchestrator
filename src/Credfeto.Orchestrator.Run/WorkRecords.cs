using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// The name=value records oneshot's Work block sends a step of the tool's run (slice 127 of 128 of #252), each ended by
// a NUL byte, so a value may hold newlines and '='. A name may come more than once, for a list
public sealed class WorkRecords
{
    private readonly Dictionary<string, List<string>> _records;

    private WorkRecords(Dictionary<string, List<string>> records)
    {
        this._records = records;
    }

    // The records in the NUL-ended fields, or null when a field has no '=' or a name is empty
    public static WorkRecords? Read(IReadOnlyList<byte[]> fields)
    {
        Dictionary<string, List<string>> records = [with(StringComparer.Ordinal)];

        foreach (byte[] field in fields)
        {
            string record = Encoding.UTF8.GetString(field);
            int separator = record.IndexOf('=', StringComparison.Ordinal);

            if (separator <= 0)
            {
                return null;
            }

            string name = record[..separator];

            if (!records.TryGetValue(key: name, value: out List<string>? values))
            {
                values = [];
                records.Add(key: name, value: values);
            }

            values.Add(record[(separator + 1)..]);
        }

        return new(records);
    }

    // The value of a record sent once, or null when it was not sent exactly once
    public string? Text(string name)
    {
        return this._records.TryGetValue(key: name, value: out List<string>? values) && values.Count == 1
            ? values[0]
            : null;
    }

    // Every value sent for the name, none when it was not sent
    public IReadOnlyList<string> All(string name)
    {
        return this._records.TryGetValue(key: name, value: out List<string>? values) ? values : [];
    }

    // A record sent once holding only digits (as the shell's counters print them), or null
    public int? Number(string name)
    {
        string? text = this.Text(name);

        return
            text is { Length: > 0 and < 10 }
            && int.TryParse(
                s: text,
                style: NumberStyles.None,
                provider: CultureInfo.InvariantCulture,
                result: out int number
            )
            ? number
            : null;
    }
}
