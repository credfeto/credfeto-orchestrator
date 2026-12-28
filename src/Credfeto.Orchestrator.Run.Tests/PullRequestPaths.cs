using System;
using System.Collections.Generic;
using System.Text;

namespace Credfeto.Orchestrator.Run.Tests;

// Requests for PullRequestPath's tests: oneshot's values for item number in acme/r1, with one value changed where asked
internal static class PullRequestPaths
{
    // Every value after the mode and the number, the login tenth
    private static readonly string[] Rest =
    [
        "acme/r1",
        "acme/r1",
        "acme",
        "/sessions",
        "/state",
        "/bin/orchestrator",
        "http://mcp",
        "bot",
        "3",
        "3",
        "0",
        "3",
        "0",
        "5",
        "60",
        "30",
        "4",
        "40",
        "4",
        "40",
        "2",
        "image",
        "hooks",
        "blocked-hooks",
        "approval-hooks",
        "C.UTF-8",
        "C.UTF-8",
        "PVT_1",
        "1",
        "acme/r1/5\u001fopt-5\u001eacme/r1/6\u001fopt-6\u001e",
        "acme/r1/5\u001f1\u001e",
        "1",
        "Approved\u001fopt-a\u001e",
        "true",
        "3",
        "3",
        "3",
        "3",
        "/work",
        "",
        "",
        "prpixie",
        "3",
        "0",
        "bot@example.com",
        "",
        "false",
    ];

    public static List<byte[]> Values(string mode = "direct", string number = "5", string login = "bot")
    {
        List<byte[]> fields = [Encoding.UTF8.GetBytes(mode), Encoding.UTF8.GetBytes(number)];

        foreach (string value in Rest)
        {
            fields.Add(Encoding.UTF8.GetBytes(value));
        }

        fields[9] = Encoding.UTF8.GetBytes(login);

        return fields;
    }

    public static PullRequestPathRequest Request(string mode = "direct", string login = "bot")
    {
        string number = StringComparer.Ordinal.Equals(x: mode, y: "pivot") ? "42" : "5";

        return PullRequestPathRequest.Read(Values(mode: mode, number: number, login: login))!;
    }
}
