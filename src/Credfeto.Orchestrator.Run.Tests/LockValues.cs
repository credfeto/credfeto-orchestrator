using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// The start-up values the run lock and daily digest tests run with
internal static class LockValues
{
    public const string COMMAND = "/s/bin/current/Credfeto.Orchestrator.Cmd";

    public static StartUpValues For(string owner = "", string stateDirectory = "/state")
    {
        return new(
            Command: Encoding.UTF8.GetBytes(COMMAND),
            EnvFile: Encoding.UTF8.GetBytes("/c/orchestrator/.env"),
            OneshotDirectory: "/o",
            CheckoutDirectory: "/o",
            OneshotDirectoryBytes: Encoding.UTF8.GetBytes("/o"),
            CheckoutDirectoryBytes: Encoding.UTF8.GetBytes("/o"),
            User: "me",
            StateDirectory: stateDirectory,
            Owner: owner,
            Path: null,
            Home: null,
            SshAuthSock: null,
            ConfigDirectory: "/c",
            ConfigDirectoryBytes: Encoding.UTF8.GetBytes("/c"),
            SshAuthSockBytes: null,
            BlockedSignals: 0,
            Work: "/w",
            RetentionDays: "30"
        );
    }
}
