using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Config;

// credfeto-orchestrator config env: reads orchestrator/.env as load_env_config (lib/core) read it and prints the
// lines it applies (EnvFileAnswer), the value bytes untouched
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

    private const string USAGE = """
        Usage: credfeto-orchestrator config env

        env reads ${XDG_CONFIG_HOME:-$HOME/.config}/orchestrator/.env as oneshot's load_env_config reads it and prints
        what it applies, one line each, in the file's order: "set NAME=value" for a setting, "warn <message>" where it
        warns (a CI_CHECK_TIMEOUT_MINUTES that is not a positive integer is ignored; a KB_MCP_TOKEN holding a
        character a bearer token cannot hold is set empty), then "export NAME=value" for GH_HOST (lower-cased,
        api.github.com as github.com), GH_ENTERPRISE_TOKEN and, for github.com, GH_TOKEN, when the file sets both
        GH_HOST and GH_TOKEN. A file that is not there, or not a regular file, prints nothing.

        Exit codes: 0 success; 2 a usage error; 3 the file is a regular file that could not be read, its path is not
        UTF-8, or GH_HOST holds a character outside ASCII (bash lower-cases those by the locale); nothing is printed
        then.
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
        if (!ConfigCommandParser.TryParse(args: args, error: out string problem))
        {
            await error.WriteLineAsync($"{PROGRAM}: {problem}".AsMemory(), cancellationToken);
            await error.WriteLineAsync(USAGE.AsMemory(), cancellationToken);

            return Usage;
        }

        try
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
        catch (OperationCanceledException)
        {
            return Cancelled;
        }
        catch (StateRefusedException exception)
        {
            return await RefuseAsync(error: error, message: exception.Message, cancellationToken: cancellationToken);
        }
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
