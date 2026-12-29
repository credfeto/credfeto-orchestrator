using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace Credfeto.Orchestrator.Run.Tests;

// The world a whole tick runs in for WholeTickTests: a home with the .env, gh's hosts.yml and the owner's token, a
// checkout that is a git repository of one commit, stand-ins for podman and gpg that log each call to the log
// directory, a wrapper the tick runs as ORCHESTRATOR_CMD, which runs the built tool and points the work queue's read at
// the local feed, and the system directories' programs linked into one directory without gh, so the tick has no gh on
// its PATH (#2348). Removed on dispose
[SupportedOSPlatform("linux")]
internal sealed class WholeTickSandbox : IDisposable
{
    public const string OWNER = "smoke-owner";

    private const UnixFileMode EXECUTABLE = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    private const UnixFileMode PRIVATE = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private const string TEST_PROJECT = "Credfeto.Orchestrator.Run.Tests";

    private static readonly string[] SystemDirectories = ["/usr/local/bin", "/usr/bin", "/bin"];

    // The tick's start-up skips the tick below 10 GiB free where its work directory is, so that directory goes where
    // there is room with a margin: the temporary directory, else beside this test's build
    private const long ROOM_BYTES = (DiskSpaceGuard.MinimumKibibytes + 1024 * 1024) * 1024;

    public WholeTickSandbox(string work)
    {
        this.Work = work;
        this.Root = Directory.CreateTempSubdirectory("tick-").FullName;
        this.Home = this.Make("home");
        this.Checkout = this.Make("checkout");
        this.Bin = this.Make("bin");
        this.Programs = this.Make("system");
        this.Log = this.Make("log");
    }

    public string Root { get; }

    // XDG_PROJECTS_DIR, the directory the disk-space guard measures
    public string Work { get; }

    public string Home { get; }

    public string Checkout { get; }

    public string Bin { get; }

    // The system directories' programs but gh, each linked under its name (the first directory's of a name wins)
    public string Programs { get; }

    public string Log { get; }

    public string Tool => Path.Combine(path1: this.Root, path2: "tool");

    public void Dispose()
    {
        Directory.Delete(path: this.Root, recursive: true);
        Directory.Delete(path: this.Work, recursive: true);
    }

    // A new directory with room for the disk-space guard, null when neither place has it
    public static string? WorkWithRoom()
    {
        foreach (string place in new[] { Path.GetTempPath(), AppContext.BaseDirectory })
        {
            if (new DriveInfo(place).AvailableFreeSpace >= ROOM_BYTES)
            {
                string name = "tick-work-" + Guid.NewGuid().ToString("N");

                return Directory.CreateDirectory(Path.Combine(path1: place, path2: name)).FullName;
            }
        }

        return null;
    }

    // Where a program is found on the system directories the tick's PATH holds after the stand-ins, null when not
    public static string? Find(string name)
    {
        return SystemDirectories
            .Select(directory => Path.Combine(path1: directory, path2: name))
            .FirstOrDefault(File.Exists);
    }

    // The built tool next to this test assembly's build: the same configuration and framework directory under the
    // Cmd project, with the dotnet host that runs these tests; null when it has not been built
    public static (string Host, string Assembly)? BuiltTool()
    {
        string tests = AppContext.BaseDirectory;
        DirectoryInfo? project = new(tests);

        while (project is not null && !StringComparer.Ordinal.Equals(x: project.Name, y: TEST_PROJECT))
        {
            project = project.Parent;
        }

        if (project?.Parent is not { } source)
        {
            return null;
        }

        string assembly = Path.Combine(
            path1: source.FullName,
            path2: "Credfeto.Orchestrator.Cmd",
            path3: Path.GetRelativePath(relativeTo: project.FullName, path: tests),
            path4: "Credfeto.Orchestrator.Cmd.dll"
        );
        DirectoryInfo? runtime = new DirectoryInfo(RuntimeEnvironment.GetRuntimeDirectory()).Parent?.Parent?.Parent;
        string? host = runtime is null ? null : Path.Combine(path1: runtime.FullName, path2: "dotnet");

        return File.Exists(assembly) && host is not null && File.Exists(host) ? (host, assembly) : null;
    }

    public async ValueTask WriteAsync(
        string feedUrl,
        (string Host, string Assembly) tool,
        CancellationToken cancellationToken
    )
    {
        string config = this.Make("home/.config");
        await this.WriteFileAsync(
            path: Path.Combine(path1: config, path2: "orchestrator/.env"),
            text: "GIT_USER_NAME=Smoke\nGIT_USER_EMAIL=smoke@example.invalid\nORCHESTRATOR_SKIP_REPOS="
                + OWNER
                + "/skipme\nGIT_SIGNING_KEY=ABCDEF0123456789\n",
            mode: PRIVATE,
            cancellationToken: cancellationToken
        );
        await this.WriteFileAsync(
            path: Path.Combine(path1: config, path2: "orchestrator/tokens/" + OWNER),
            text: "not-a-real-token\n",
            mode: PRIVATE,
            cancellationToken: cancellationToken
        );
        await this.WriteFileAsync(
            path: Path.Combine(path1: config, path2: "gh/hosts.yml"),
            text: "github.com:\n    user: smoke-bot\n",
            mode: PRIVATE,
            cancellationToken: cancellationToken
        );
        this.LinkSystemPrograms();
        await this.StandInAsync(name: "podman", status: 1, cancellationToken: cancellationToken);
        await this.StandInAsync(name: "gpg", status: 0, cancellationToken: cancellationToken);
        await this.WriteFileAsync(
            path: this.Tool,
            text: this.ToolWrapper(feedUrl: feedUrl, tool: tool),
            mode: EXECUTABLE,
            cancellationToken: cancellationToken
        );
        await GitAsync(
            directory: this.Checkout,
            arguments: ["init", "-q", "-b", "main"],
            cancellationToken: cancellationToken
        );
        await GitAsync(
            directory: this.Checkout,
            arguments:
            [
                "-c",
                "user.name=Smoke",
                "-c",
                "user.email=smoke@example.invalid",
                "commit",
                "-q",
                "--allow-empty",
                "-m",
                "init",
            ],
            cancellationToken: cancellationToken
        );
    }

    public async ValueTask<string> ShortHeadAsync(CancellationToken cancellationToken)
    {
        string head = await GitAsync(
            directory: this.Checkout,
            arguments: ["rev-parse", "--short", "HEAD"],
            cancellationToken: cancellationToken
        );

        return head.Trim();
    }

    // The lines a stand-in or the wrapper logged, none when it was never run
    public async ValueTask<IReadOnlyList<string>> CallsAsync(string name, CancellationToken cancellationToken)
    {
        string path = Path.Combine(path1: this.Log, path2: name + ".log");

        return File.Exists(path) ? await File.ReadAllLinesAsync(path: path, cancellationToken: cancellationToken) : [];
    }

    // Whether a program of that name is on the tick's PATH: the stand-ins' directory, then the linked system one
    public bool OnPath(string name)
    {
        return File.Exists(Path.Combine(path1: this.Bin, path2: name))
            || File.Exists(Path.Combine(path1: this.Programs, path2: name));
    }

    private void LinkSystemPrograms()
    {
        HashSet<string> linked = [with(StringComparer.Ordinal)];
        IEnumerable<string> programs = SystemDirectories
            .Where(Directory.Exists)
            .SelectMany(Directory.EnumerateFiles)
            .Where(static program => !StringComparer.Ordinal.Equals(x: Path.GetFileName(program), y: "gh"));

        foreach (string program in programs)
        {
            string name = Path.GetFileName(program);

            if (linked.Add(name))
            {
                _ = File.CreateSymbolicLink(
                    path: Path.Combine(path1: this.Programs, path2: name),
                    pathToTarget: program
                );
            }
        }
    }

    private string Make(string relative)
    {
        return Directory.CreateDirectory(Path.Combine(path1: this.Root, path2: relative)).FullName;
    }

    private async ValueTask WriteFileAsync(
        string path,
        string text,
        UnixFileMode mode,
        CancellationToken cancellationToken
    )
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? this.Root);
        await File.WriteAllTextAsync(path: path, contents: text, cancellationToken: cancellationToken);
        File.SetUnixFileMode(path: path, mode: mode);
    }

    // A stand-in that logs "<name> <arguments>" a line and exits with the status given, saying on stderr it had no
    // answer when that status is a failure
    private ValueTask StandInAsync(string name, int status, CancellationToken cancellationToken)
    {
        string complaint = status == 0 ? string.Empty : "printf 'fake " + name + ": no answer for: %s\\n' \"$*\" >&2\n";

        return this.WriteFileAsync(
            path: Path.Combine(path1: this.Bin, path2: name),
            text: "#!/bin/bash\nprintf '%s\\n' \""
                + name
                + " $*\" >> '"
                + Path.Combine(path1: this.Log, path2: name + ".log")
                + "'\n"
                + complaint
                + "exit "
                + status.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + "\n",
            mode: EXECUTABLE,
            cancellationToken: cancellationToken
        );
    }

    // Logs each call's arguments to tool.log and runs the built tool with them, the value after --url of a
    // discovery work-queue read replaced by the local feed's (the priorities endpoint is not a setting)
    private string ToolWrapper(string feedUrl, (string Host, string Assembly) tool)
    {
        return "#!/bin/bash\nprintf '%s\\n' \"$*\" >> '"
            + Path.Combine(path1: this.Log, path2: "tool.log")
            + "'\nargs=()\nnext=0\nfor arg in \"$@\"; do\n"
            + "    if [ \"${next}\" = 1 ]; then arg='"
            + feedUrl
            + "'; next=0; fi\n"
            + "    if [ \"$1 $2 ${arg}\" = 'discovery work-queue --url' ]; then next=1; fi\n"
            + "    args+=(\"${arg}\")\ndone\nexec '"
            + tool.Host
            + "' '"
            + tool.Assembly
            + "' \"${args[@]}\"\n";
    }

    // git with no system or global config, so no hooks or signing settings of the machine apply; its stdout
    private static async ValueTask<string> GitAsync(
        string directory,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken
    )
    {
        ProcessStartInfo info = new("git")
        {
            UseShellExecute = false,
            WorkingDirectory = directory,
            RedirectStandardOutput = true,
            Environment = { ["GIT_CONFIG_NOSYSTEM"] = "1", ["GIT_CONFIG_GLOBAL"] = "/dev/null" },
        };

        foreach (string argument in arguments)
        {
            info.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("git did not start");
        string output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);

        return process.ExitCode == 0
            ? output
            : throw new InvalidOperationException("git " + string.Join(separator: ' ', values: arguments) + " failed");
    }
}
