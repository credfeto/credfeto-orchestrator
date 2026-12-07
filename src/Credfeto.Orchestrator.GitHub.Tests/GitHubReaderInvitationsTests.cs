using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.GitHub.Tests;

public sealed class GitHubReaderInvitationsTests : TestBase
{
    [Fact]
    public async Task InvitationsAreAskedOfRepoInvitationListAndReturnedInTheServersOrderAsync()
    {
        FakeMcpToolCaller tools = new(
            result: """{"owner":"credfeto","invitations":[{"id":"1","repository":"credfeto/a","inviter":"x","permission":"write","createdAt":"2026-12-01T17:40:22+00:00","expired":true},{"id":"2","repository":"credfeto/b","expired":false}]}""",
            error: null
        );

        IReadOnlyList<RepositoryInvitation> invitations = await new GitHubReader(tools).RepositoryInvitationsAsync(
            owner: "credfeto",
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(
            expected:
            [
                new RepositoryInvitation(Id: "1", Repository: "credfeto/a", Expired: true),
                new RepositoryInvitation(Id: "2", Repository: "credfeto/b", Expired: false),
            ],
            actual: invitations
        );
        Assert.Equal(expected: "repo_invitation_list", actual: tools.Tool);
        Assert.Equal(
            expected: new Dictionary<string, string>(StringComparer.Ordinal) { ["owner"] = "credfeto" },
            actual: tools.Arguments
        );
    }

    [Theory]
    [InlineData("""{"owner":"credfeto"}""")]
    [InlineData("""{"invitations":null}""")]
    [InlineData("""{"invitations":[null]}""")]
    [InlineData("""{"invitations":[{"repository":"credfeto/a","expired":false}]}""")]
    [InlineData("""{"invitations":[{"id":"","repository":"credfeto/a","expired":false}]}""")]
    [InlineData("""{"invitations":[{"id":"1","expired":false}]}""")]
    [InlineData("""{"invitations":[{"id":"1","repository":"","expired":false}]}""")]
    [InlineData("""{"invitations":[{"id":"1","repository":"credfeto/a"}]}""")]
    [InlineData("""{"invitations":[{"id":"1","repository":"credfeto/a","expired":null}]}""")]
    [InlineData("null")]
    public async Task AnInvitationListInAnotherShapeIsAFailedReadAsync(string result)
    {
        GitHubReadException exception = await Assert.ThrowsAsync<GitHubReadException>(() =>
            ReadAsync(result: result, cancellationToken: this.CancellationToken())
        );

        Assert.Equal(
            expected: "the cfwf MCP server's repo_invitation_list result is not in the expected shape",
            actual: exception.Message
        );
    }

    private static async Task<IReadOnlyList<RepositoryInvitation>> ReadAsync(
        string result,
        CancellationToken cancellationToken
    )
    {
        return await new GitHubReader(new FakeMcpToolCaller(result: result, error: null)).RepositoryInvitationsAsync(
            owner: "credfeto",
            cancellationToken: cancellationToken
        );
    }
}
