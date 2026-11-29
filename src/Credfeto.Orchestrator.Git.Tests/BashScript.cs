using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Git.Tests;

// Runs a bash script (bash -c <script> bash <arguments>) from a directory, with environment entries set, or removed
// when null, on top of this process's environment, and returns its status, stdout and stderr
internal static class BashScript
{
    public static async Task<BashResult> RunAsync(
        string directory,
        string script,
        IReadOnlyDictionary<string, string?> environment,
        IReadOnlyList<string> arguments
    )
    {
        ProcessStartInfo info = new("bash")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = directory,
        };
        info.ArgumentList.Add("-c");
        info.ArgumentList.Add(script);
        info.ArgumentList.Add("bash");

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        foreach ((string name, string? value) in environment)
        {
            if (value is null)
            {
                info.Environment.Remove(name);
            }
            else
            {
                info.Environment[name] = value;
            }
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("bash did not start");
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);

        return new(ExitCode: process.ExitCode, Output: await output, Error: await error);
    }
}
