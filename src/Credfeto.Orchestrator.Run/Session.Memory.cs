using System;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Credfeto.Orchestrator.Run;

// resolve_agent_container_memory (slice 127 of 128 of #252): the agent container's --memory and --memory-swap, once
// per run (a value the run already resolved, by an earlier session or the pre-check, is kept): ORCHESTRATOR_CONTAINER_
// MEMORY when it is a podman size, else the host's MemTotal less the larger of the reserve and its percentage, never
// below the floor, or the fixed fallback when MemTotal cannot be read; logged on stderr
public sealed partial class Session
{
    private void ResolveMemory(SessionState state)
    {
        if (state.Memory.Length > 0)
        {
            return;
        }

        SessionRequest request = state.Request;
        string setting = request.Text("ORCHESTRATOR_CONTAINER_MEMORY");

        if (setting.Length > 0)
        {
            if (MemorySize.IsMatch(setting))
            {
                state.Memory = setting;
                this.Note("Agent container memory limit: " + setting + " (set by ORCHESTRATOR_CONTAINER_MEMORY)");

                return;
            }

            this._tools.Warn(
                "ORCHESTRATOR_CONTAINER_MEMORY must be a podman memory size such as 4g or 6144m; ignoring '"
                    + setting
                    + "' and sizing the limit from the host"
            );
        }

        long reserve = this.Reserve(request);
        long? total = this.MemTotal(request);

        if (total is null)
        {
            state.Memory = request.Text("CONTAINER_MEMORY_FALLBACK");
            this._tools.Warn(
                "Could not read MemTotal from "
                    + request.Text("HOST_MEMINFO_PATH")
                    + "; using the fixed agent container memory limit "
                    + state.Memory
            );
            this.Note("Agent container memory limit: " + state.Memory + " (fallback, host memory unknown)");

            return;
        }

        long megabytes = total.Value / 1024;
        long percent = megabytes * request.Number("CONTAINER_MEMORY_RESERVE_PERCENT") / 100;
        reserve = percent > reserve ? percent : reserve;
        long floor = request.Number("CONTAINER_MEMORY_FLOOR_MB");
        long limit = megabytes - reserve < floor ? floor : megabytes - reserve;
        state.Memory = Text(limit) + "m";
        this.Note(
            "Agent container memory limit: "
                + state.Memory
                + " (host MemTotal "
                + Text(megabytes)
                + " MiB, reserve "
                + Text(reserve)
                + " MiB, floor "
                + Text(floor)
                + " MiB)"
        );
    }

    private long Reserve(SessionRequest request)
    {
        string reserve = request.Text("ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB");

        if (
            WholeNumber.IsMatch(reserve)
            && long.TryParse(s: reserve, provider: CultureInfo.InvariantCulture, result: out long megabytes)
        )
        {
            return megabytes;
        }

        string fallback = request.Text("CONTAINER_MEMORY_RESERVE_DEFAULT_MB");
        this._tools.Warn(
            "ORCHESTRATOR_CONTAINER_MEMORY_RESERVE_MB must be a whole number of MiB; ignoring '"
                + reserve
                + "' and using "
                + fallback
        );

        return request.Number("CONTAINER_MEMORY_RESERVE_DEFAULT_MB");
    }

    // The first MemTotal line's value (awk's $2), or null when it is not a whole number above 0
    private long? MemTotal(SessionRequest request)
    {
        byte[]? content = this._tools.ReadFile(request.Text("HOST_MEMINFO_PATH"));

        if (content is null)
        {
            return null;
        }

        foreach (string line in Encoding.UTF8.GetString(content).Split('\n'))
        {
            string[] words = line.Split(separator: [' ', '\t'], options: System.StringSplitOptions.RemoveEmptyEntries);

            if (words.Length > 0 && StringComparer.Ordinal.Equals(x: words[0], y: "MemTotal:"))
            {
                return
                    words.Length > 1
                    && Positive.IsMatch(words[1])
                    && long.TryParse(s: words[1], provider: CultureInfo.InvariantCulture, result: out long kilobytes)
                    ? kilobytes
                    : null;
            }
        }

        return null;
    }

    [GeneratedRegex(
        pattern: "^(?:0|[1-9][0-9]*)\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex WholeNumber { get; }

    [GeneratedRegex(pattern: "^[1-9][0-9]*\\z", options: RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Positive { get; }
}
