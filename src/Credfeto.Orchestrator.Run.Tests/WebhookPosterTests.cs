using System.Linq;
using System.Text;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class WebhookPosterTests : TestBase
{
    [Theory]
    [InlineData("a", "a")]
    [InlineData("a b", "a|b")]
    [InlineData(" \ta\n\nb\t ", "a|b")]
    [InlineData("a\rb", "a\rb")]
    [InlineData("a\u00a0b", "a\u00a0b")]
    [InlineData("", "")]
    [InlineData(" \t\n", "")]
    public static void TheListIsSplitAtBashsWhiteSpace(string list, string words)
    {
        Assert.Equal(
            expected: words,
            actual: string.Join(
                separator: '|',
                values: WebhookPoster
                    .Split(Encoding.UTF8.GetBytes(list))
                    .Select(static w => Encoding.UTF8.GetString(w.Span))
            )
        );
    }
}
