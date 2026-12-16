using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Config;

// credfeto-orchestrator config env: reads orchestrator/.env as load_env_config (lib/core) read it and prints the
// lines it applies (EnvFileAnswer), the value bytes untouched; config required-tools, config validate and config
// disk-space answer check_required_tools, validate_config and disk_space_available_kb (RequiredTools,
// ConfigValidation, DiskSpace)
public sealed class ConfigCommandRunner
{
    public const int Usage = 2;

    // The file cannot be answered for: it could not be read, or bash's answer would depend on the locale
    public const int Refused = 3;

    // Stopped by SIGINT or SIGTERM
    public const int Cancelled = 130;

    private const string PROGRAM = "credfeto-orchestrator";

    private const string CONFIG_HOME = "XDG_CONFIG_HOME";

    private const string HOME = "HOME";

    private const char REPLACEMENT_CHARACTER = '�';

    private const string MISSING_PREFIX = "missing ";

    private const string NOT_LINUX = "the files can only be checked on Linux";

    private const char NEWLINE = '\n';

    private const string USAGE = """
        Usage: credfeto-orchestrator config disk-space [--work <WORK>] [--home <HOME>]
               credfeto-orchestrator config env
               credfeto-orchestrator config required-tools [--path <PATH>] [--home <HOME>]
               credfeto-orchestrator config validate --config-dir <dir> --uid <uid> [--owner <owner>]
                   [--missing GIT_USER_NAME|GIT_USER_EMAIL|GIT_SIGNING_KEY]... [--gh-proxy]

        env reads ${XDG_CONFIG_HOME:-$HOME/.config}/orchestrator/.env as oneshot's load_env_config reads it and prints
        what it applies, one line each, in the file's order: "set NAME=value" for a setting, "warn <message>" where it
        warns (a CI_CHECK_TIMEOUT_MINUTES that is not a positive integer is ignored; a KB_MCP_TOKEN holding a
        character a bearer token cannot hold is set empty), then "export NAME=value" for GH_HOST (lower-cased,
        api.github.com as github.com), GH_ENTERPRISE_TOKEN and, for github.com, GH_TOKEN, when the file sets both
        GH_HOST and GH_TOKEN. A file that is not there, or not a regular file, prints nothing.

        required-tools looks the tools oneshot needs up in --path as bash's command -v does (no --path: PATH unset,
        nothing is found) and prints "missing <name>" for the first one it cannot find, "missing sha256sum or shasum"
        when neither digest tool is there, or nothing when every tool is found. --home is HOME, for a PATH element
        that starts with ~.

        validate checks the files oneshot's validate_config checks under --config-dir (orchestrator/.env,
        gh/hosts.yml unless --gh-proxy says GH_HOST and GH_ENTERPRISE_TOKEN are set, and, with --owner, the token
        file orchestrator/tokens/<owner>, which must be a regular file, not a link, owned by --uid, mode 600 or 400)
        and prints "error <message>" for each problem, with "hint <text>" after a missing .env; each --missing names
        a setting that is empty. Nothing printed means the config is valid.

        disk-space prints the space free to a user who is not root on the file system holding --work (--home when
        --work is empty or not a directory), in KiB rounded up, as the Available column of oneshot's df -k showed it,
        or nothing when df showed no number there (nothing at the path, or a count df shows as negative or unknown).

        Exit codes: 0 success; 2 a usage error; 3 a refusal, with nothing printed: for env, the file is a regular file
        that could not be read, its path is not UTF-8, or GH_HOST holds a character outside ASCII (bash lower-cases
        those by the locale); for required-tools, a value that is not UTF-8 or a PATH element starting with a ~ that
        bash would expand some other way (~user, ~+, ~-, or HOME unset or empty); for validate, a directory or owner
        that is not UTF-8 or holds a newline; for disk-space, a value that is not UTF-8.
        """;

    private readonly Func<string, string?> _getVariable;

    public ConfigCommandRunner(Func<string, string?> getVariable)
    {
        this._getVariable = getVariable;
    }

    public static string EnvFilePath(Func<string, string?> getVariable)
    {
        string? configHome = getVariable(CONFIG_HOME);

        string directory = string.IsNullOrEmpty(configHome)
            ? (getVariable(HOME) ?? string.Empty) + "/.config"
            : configHome;

        return directory + "/orchestrator/.env";
    }

    public async ValueTask<int> RunAsync(
        IReadOnlyList<string> args,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        ConfigCommand? command = ConfigCommandParser.Parse(args: args, error: out string problem);

        if (command is null)
        {
            await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
            await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return Usage;
        }

        try
        {
            return command.Query switch
            {
                ConfigCommandParser.DiskSpace => await DiskSpaceAsync(
                    command: command,
                    output: output,
                    error: error,
                    cancellationToken: cancellationToken
                ),
                ConfigCommandParser.RequiredTools => await RequiredToolsAsync(
                    command: command,
                    output: output,
                    error: error,
                    cancellationToken: cancellationToken
                ),
                ConfigCommandParser.Validate => await ValidateAsync(
                    command: command,
                    output: output,
                    error: error,
                    cancellationToken: cancellationToken
                ),
                _ => await this.EnvAsync(output: output, error: error, cancellationToken: cancellationToken),
            };
        }
        catch (OperationCanceledException)
        {
            return Cancelled;
        }
        catch (StateRefusedException exception)
        {
            return await RefuseAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
    }

    private async ValueTask<int> EnvAsync(Stream output, TextWriter error, CancellationToken cancellationToken)
    {
        string path = EnvFilePath(this._getVariable);

        if (path.Contains(REPLACEMENT_CHARACTER, StringComparison.Ordinal))
        {
            return await RefuseAsync(
                error: error,
                message: "the .env path is not UTF-8",
                cancellationToken: cancellationToken
            );
        }

        if (!StateFile.IsRegularFile(path))
        {
            return 0;
        }

        byte[] content = StateFile.ReadAsCat(path: path, failed: out bool failed);

        if (failed)
        {
            return await RefuseAsync(
                error: error,
                message: $"{path} could not be read",
                cancellationToken: cancellationToken
            );
        }

        byte[]? answer = EnvFileAnswer.Answer(content: content, refusal: out string refusal);

        if (answer is null)
        {
            return await RefuseAsync(error: error, message: refusal, cancellationToken: cancellationToken);
        }

        await output.WriteAsync(answer, cancellationToken);
        await output.FlushAsync(cancellationToken);

        return 0;
    }

    private static async ValueTask<int> RequiredToolsAsync(
        ConfigCommand command,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        if (!OperatingSystem.IsLinux())
        {
            return await RefuseAsync(error: error, message: NOT_LINUX, cancellationToken: cancellationToken);
        }

        string? missing = RequiredTools.FirstMissing(
            path: command.Path,
            home: command.Home,
            refusal: out string refusal
        );

        if (missing is null)
        {
            return await RefuseAsync(error: error, message: refusal, cancellationToken: cancellationToken);
        }

        if (missing.Length != 0)
        {
            await WriteLinesAsync(
                output: output,
                lines: [MISSING_PREFIX + missing],
                cancellationToken: cancellationToken
            );
        }

        return 0;
    }

    private static async ValueTask<int> DiskSpaceAsync(
        ConfigCommand command,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        string home = command.Home ?? string.Empty;

        if (
            command.Work.Contains(REPLACEMENT_CHARACTER, StringComparison.Ordinal)
            || home.Contains(REPLACEMENT_CHARACTER, StringComparison.Ordinal)
        )
        {
            return await RefuseAsync(
                error: error,
                message: "WORK or HOME is not UTF-8",
                cancellationToken: cancellationToken
            );
        }

        if (!OperatingSystem.IsLinux())
        {
            return await RefuseAsync(error: error, message: NOT_LINUX, cancellationToken: cancellationToken);
        }

        string? available = DiskSpace.AvailableKibibytes(DiskSpace.CheckPath(work: command.Work, home: home));

        if (available is not null)
        {
            await WriteLinesAsync(output: output, lines: [available], cancellationToken: cancellationToken);
        }

        return 0;
    }

    private static async ValueTask<int> ValidateAsync(
        ConfigCommand command,
        Stream output,
        TextWriter error,
        CancellationToken cancellationToken
    )
    {
        if (!IsLineSafe(command.ConfigDirectory) || command.Owner is not null && !IsLineSafe(command.Owner))
        {
            return await RefuseAsync(
                error: error,
                message: "the config directory or owner is not UTF-8 or holds a newline",
                cancellationToken: cancellationToken
            );
        }

        if (!OperatingSystem.IsLinux())
        {
            return await RefuseAsync(error: error, message: NOT_LINUX, cancellationToken: cancellationToken);
        }

        IReadOnlyList<string> lines = ConfigValidation.Lines(
            configDirectory: command.ConfigDirectory,
            uid: command.Uid,
            owner: command.Owner,
            missing: command.Missing,
            ghProxy: command.GhProxy
        );

        await WriteLinesAsync(output: output, lines: lines, cancellationToken: cancellationToken);

        return 0;
    }

    private static bool IsLineSafe(string value)
    {
        return !value.Contains(REPLACEMENT_CHARACTER, StringComparison.Ordinal)
            && !value.Contains(NEWLINE, StringComparison.Ordinal);
    }

    private static async ValueTask WriteLinesAsync(
        Stream output,
        IReadOnlyList<string> lines,
        CancellationToken cancellationToken
    )
    {
        StringBuilder text = new();

        foreach (string line in lines)
        {
            text.Append(line).Append(NEWLINE);
        }

        await output.WriteAsync(Encoding.UTF8.GetBytes(text.ToString()), cancellationToken);
        await output.FlushAsync(cancellationToken);
    }

    private static async ValueTask<int> RefuseAsync(
        TextWriter error,
        string message,
        CancellationToken cancellationToken
    )
    {
        await error.WriteLineAsync($"{PROGRAM}: {message}".AsMemory(), cancellationToken);

        return Refused;
    }
}
