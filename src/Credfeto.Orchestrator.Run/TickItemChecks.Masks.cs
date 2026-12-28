using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run;

// add_secret_mask_podman_args and resolve_agent_container_memory (lib/podman) for the pre-check container: every
// untracked file whose name matches a secret-files pattern (the local list when there is one; # starts a comment) and
// is not one SECRET_FILES_NEVER_SECRET names is masked with /dev/null; a missing or empty list ends the tick. The
// memory limit is the run's when an earlier step set it, else ORCHESTRATOR_CONTAINER_MEMORY when it is a podman size,
// else the host's MemTotal less the larger reserve, never below the floor, else the fallback
public sealed partial class TickItemChecks
{
    private async ValueTask<IReadOnlyList<string>> SecretMasksAsync(
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        List<Regex> patterns = this.SecretPatterns();
        List<string> candidates = [];

        foreach (string file in this._tools.Files(repository.RepoWorkDir) ?? [])
        {
            string name = System.IO.Path.GetFileName(file);

            if (
                !this._settings.SecretFilesNeverSecret.Contains(value: name, comparer: StringComparer.Ordinal)
                && patterns.Exists(pattern => pattern.IsMatch(name))
            )
            {
                candidates.Add(file);
            }
        }

        if (candidates.Count == 0)
        {
            return [];
        }

        HashSet<string>? tracked = await this.TrackedAsync(
            repository: repository,
            cancellationToken: cancellationToken
        );
        List<string> masked = [.. candidates.Where(file => tracked?.Contains(file) != true)];
        List<string> unmasked = [.. candidates.Where(file => tracked?.Contains(file) == true)];

        if (masked.Count > 0)
        {
            await this._tools.WarnAsync(
                message: "Masking secret-bearing files in the agent container: "
                    + string.Join(separator: ' ', values: masked),
                cancellationToken
            );
        }

        if (unmasked.Count > 0)
        {
            await this._tools.WarnAsync(
                message: "Leaving tracked files that match a secret pattern unmasked (already in the repository): "
                    + string.Join(separator: ' ', values: unmasked),
                cancellationToken: cancellationToken
            );
        }

        return
        [
            .. masked.SelectMany(file =>
                new[] { "--volume", "/dev/null:" + this._settings.ContainerRepoPath + "/" + file + ":ro" }
            ),
        ];
    }

    // git ls-files -z, or null (with a warning: every candidate is then masked) when git fails
    private async ValueTask<HashSet<string>?> TrackedAsync(
        TickRepository repository,
        CancellationToken cancellationToken
    )
    {
        TickToolOutput listed = await this._tools.CommandAsync(
            program: "git",
            arguments: ["-C", repository.RepoWorkDir, "ls-files", "-z"],
            cancellationToken: cancellationToken
        );

        if (listed.Status != 0)
        {
            await this._tools.WarnAsync(
                message: "git ls-files failed in "
                    + repository.RepoWorkDir
                    + "; masking every secret-pattern file, tracked or not",
                cancellationToken: cancellationToken
            );

            return null;
        }

        return
        [
            with(StringComparer.Ordinal),
            .. listed.Output.Split(separator: '\0', options: StringSplitOptions.RemoveEmptyEntries),
        ];
    }

    // The patterns of secret-files.local, else secret-files; a list missing or naming nothing ends the tick
    private List<Regex> SecretPatterns()
    {
        string local = this._settings.SecretFilesLocalDir + "/secret-files.local";
        string list = this._tools.IsFile(local) ? local : this._settings.SecretFilesDir + "/secret-files";
        string? text = this._tools.ReadText(list)
            ?? throw new TickDiedException("Secret file pattern list " + list + " is missing or unreadable");
        List<Regex> patterns =
        [
            .. text.Split('\n')
                .Select(static line => line.Split('#')[0].Trim())
                .Where(static line => line.Length > 0)
                .Select(Glob),
        ];

        if (patterns.Count == 0)
        {
            throw new TickDiedException("Secret file pattern list " + list + " lists no pattern");
        }

        return patterns;
    }

    private async ValueTask ResolveMemoryAsync(CancellationToken cancellationToken)
    {
        if (this._run.AgentContainerMemory.Length > 0)
        {
            return;
        }

        TickSettings s = this._settings;

        if (s.OrchestratorContainerMemory.Length > 0)
        {
            if (MemorySize().IsMatch(s.OrchestratorContainerMemory))
            {
                this._run.AgentContainerMemory = s.OrchestratorContainerMemory;

                return;
            }

            await this._tools.WarnAsync(
                message: "ORCHESTRATOR_CONTAINER_MEMORY must be a podman memory size such as 4g or 6144m; ignoring '"
                    + s.OrchestratorContainerMemory
                    + "' and sizing the limit from the host",
                cancellationToken: cancellationToken
            );
        }

        long? total = MemTotalKb(this._tools.ReadText(s.HostMeminfoPath));

        if (total is null)
        {
            this._run.AgentContainerMemory = s.ContainerMemoryFallback;
            await this._tools.WarnAsync(
                message: "Could not read MemTotal from "
                    + s.HostMeminfoPath
                    + "; using the fixed agent container memory limit "
                    + s.ContainerMemoryFallback,
                cancellationToken: cancellationToken
            );

            return;
        }

        long megabytes = total.Value / 1024;
        long reserve = TickNumbers.Count(s.OrchestratorContainerMemoryReserveMb)
            ?? TickNumbers.Long(s.ContainerMemoryReserveDefaultMb);
        long percent = megabytes * TickNumbers.Long(s.ContainerMemoryReservePercent) / 100;
        long floor = TickNumbers.Long(s.ContainerMemoryFloorMb);
        long limit = Math.Max(val1: megabytes - Math.Max(val1: reserve, val2: percent), val2: floor);
        this._run.AgentContainerMemory = limit.ToString(CultureInfo.InvariantCulture) + "m";
    }

    // The first MemTotal line's value in kB, or null when it is not a whole number above 0
    internal static long? MemTotalKb(string? meminfo)
    {
        foreach (string line in (meminfo ?? string.Empty).Split('\n'))
        {
            string[] words = line.Split(separator: [' ', '\t'], options: StringSplitOptions.RemoveEmptyEntries);

            if (words.Length > 0 && StringComparer.Ordinal.Equals(x: words[0], y: "MemTotal:"))
            {
                return words.Length > 1 && TickNumbers.Count(words[1]) is > 0 and { } kilobytes ? kilobytes : null;
            }
        }

        return null;
    }

    // A bash [[ name == pattern ]] glob as a regular expression: *, ? and bracket expressions, the rest literal
    internal static Regex Glob(string pattern)
    {
        StringBuilder expression = new("^");

        int i = 0;

        while (i < pattern.Length)
        {
            char c = pattern[i];
            int found = c == '[' && i + 2 < pattern.Length ? pattern.AsSpan(i + 2).IndexOf(']') : -1;
            int close = found < 0 ? -1 : found + i + 2;

            if (c == '*')
            {
                expression.Append(".*");
            }
            else if (c == '?')
            {
                expression.Append('.');
            }
            else if (close > i)
            {
                string set = pattern[(i + 1)..close];
                expression.Append('[').Append(set[0] == '!' ? "^" + set[1..] : set).Append(']');
                i = close;
            }
            else
            {
                expression.Append(Regex.Escape(c.ToString()));
            }

            ++i;
        }

        return new(
            pattern: expression.Append('$').ToString(),
            options: RegexOptions.CultureInvariant | RegexOptions.Singleline,
            matchTimeout: TimeSpan.FromSeconds(1)
        );
    }

    [GeneratedRegex(
        pattern: "^[1-9][0-9]*[bkmg]?\\z",
        options: RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex MemorySize();
}
