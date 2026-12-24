using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.Versioning;
using System.Text;
using Credfeto.Orchestrator.State;

namespace Credfeto.Orchestrator.Config;

// What validate_config (lib/core) reported, as the lines config validate prints for it: "error <message>" for each
// problem, in validate_config's order, and "hint <text>" after the missing .env. The settings come from bash (which
// of GIT_USER_NAME, GIT_USER_EMAIL and GIT_SIGNING_KEY are empty, and whether GH_HOST and GH_ENTERPRISE_TOKEN are
// both set); the files are checked here as the bash tests checked them: [ -f ] follows links and wants a regular
// file, a token file must not be a link, must be owned by the given uid (compared as text, as bash compared stat's
// %u) and have permissions 600 or 400 (stat's %a: the octal of the permission and set-id bits)
public static class ConfigValidation
{
    public const string ErrorPrefix = "error ";

    public const string HintPrefix = "hint ";

    public const string GitUserName = "GIT_USER_NAME";

    public const string GitUserEmail = "GIT_USER_EMAIL";

    public const string GitSigningKey = "GIT_SIGNING_KEY";

    private const uint PERMISSION_AND_SET_ID_BITS = 0xFFF;

    private const string ENV_HINT = "Create it with: GIT_USER_NAME, GIT_USER_EMAIL, GIT_SIGNING_KEY, DISCORD_WEBHOOK";

    // validate_config's order
    public static IReadOnlyList<string> Settings { get; } = [GitUserName, GitUserEmail, GitSigningKey];

    [SupportedOSPlatform("linux")]
    public static IReadOnlyList<string> Lines(
        string configDirectory,
        string uid,
        string? owner,
        IReadOnlyCollection<string> missing,
        bool ghProxy
    )
    {
        List<string> lines = [];
        string envFile = configDirectory + "/orchestrator/.env";

        if (!IsRegularFile(envFile))
        {
            lines.Add(ErrorPrefix + envFile + " is missing");
            lines.Add(HintPrefix + ENV_HINT);
        }
        else
        {
            lines.AddRange(
                Settings
                    .Where(setting => missing.Any(name => StringComparer.Ordinal.Equals(x: name, y: setting)))
                    .Select(setting => ErrorPrefix + setting + " is not set in " + envFile)
            );
        }

        string hosts = configDirectory + "/gh/hosts.yml";

        if (!ghProxy && !IsRegularFile(hosts))
        {
            lines.Add(ErrorPrefix + hosts + " is missing - run 'gh auth login' first");
        }

        if (!string.IsNullOrEmpty(owner))
        {
            string tokenFile = configDirectory + "/orchestrator/tokens/" + owner;
            AddTokenLine(lines: lines, tokenFile: tokenFile, uid: uid);
        }

        return lines;
    }

    // token_file_problem (lib/core): why an existing token file must not be used, or empty when it is safe
    [SupportedOSPlatform("linux")]
    public static string TokenFileProblem(string tokenFile, string uid)
    {
        byte[] path = Encoding.UTF8.GetBytes(tokenFile);
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: path,
            follow: false,
            error: out _
        );

        if (status is { IsSymbolicLink: true })
        {
            return "symlink";
        }

        string fileUid = status is { } known ? known.Owner.ToString(CultureInfo.InvariantCulture) : string.Empty;

        if (!StringComparer.Ordinal.Equals(x: fileUid, y: uid))
        {
            return "wrong owner: uid " + fileUid + ", expected uid " + uid;
        }

        string permissions = Convert.ToString(value: (int)(status!.Value.Mode & PERMISSION_AND_SET_ID_BITS), toBase: 8);

        return
            StringComparer.Ordinal.Equals(x: permissions, y: "600")
            || StringComparer.Ordinal.Equals(x: permissions, y: "400")
            ? string.Empty
            : "wrong mode: permissions " + permissions;
    }

    [SupportedOSPlatform("linux")]
    private static void AddTokenLine(List<string> lines, string tokenFile, string uid)
    {
        if (!IsRegularFile(tokenFile))
        {
            lines.Add(ErrorPrefix + tokenFile + " is missing - create it with the Claude OAuth token (chmod 600)");

            return;
        }

        string problem = TokenFileProblem(tokenFile: tokenFile, uid: uid);

        if (problem.Length != 0)
        {
            lines.Add(
                ErrorPrefix
                    + tokenFile
                    + " is unsafe ("
                    + problem
                    + ") - must be a regular file you own with permissions 600 (run: chmod 600 "
                    + tokenFile
                    + ")"
            );
        }
    }

    // [ -f path ]: a regular file, following links
    [SupportedOSPlatform("linux")]
    private static bool IsRegularFile(string path)
    {
        ShellFileStatus? status = UnixFiles.StatusAt(
            directory: UnixFiles.WorkingDirectory,
            path: Encoding.UTF8.GetBytes(path),
            follow: true,
            error: out _
        );

        return status is { IsRegularFile: true };
    }
}
