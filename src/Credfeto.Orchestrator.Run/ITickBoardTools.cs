using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Run;

// What TickWorkflowBoard asks of the world (slice 128 of 128 of #252): the log, the clock, gh, the tool's own GitHub
// and discovery reads through the cfwf MCP server, the project cache, the state files and the Discord webhook. Tests
// give a fake; TickBoardTools runs the real commands
public interface ITickBoardTools
{
    void Info(string message);

    void Warn(string message);

    // The clock, in whole seconds since the epoch
    long Now();

    // gh with the arguments (stdin the input, or /dev/null): its status, stdout and stderr
    SessionOutput GitHub(IReadOnlyList<string> arguments, string? input);

    // The tool's own command (github or discovery) with the cfwf MCP URL assigned and stdin /dev/null
    SessionOutput Tool(IReadOnlyList<string> arguments);

    // state project-cache, in process
    ValueTask<StateResult> LoadProjectCacheAsync(
        string sessionDirectory,
        string repository,
        string cacheVersion,
        long ttl,
        long now,
        CancellationToken cancellationToken
    );

    // The file's text, or null when it cannot be read
    string? ReadFile(string path);

    // The directory made when it is missing, then the file written; false when either failed
    bool WriteFile(string directory, string path, string content);

    // The file deleted when it exists, a failure ignored
    void RemoveFile(string path);

    ValueTask PauseAsync(int seconds, CancellationToken cancellationToken);

    // The JSON payload posted to one webhook URL as lib/discord's _discord_post's curl sent it, in this process (WebhookSender): curl's exit status
    int PostWebhook(string url, string payload);
}
