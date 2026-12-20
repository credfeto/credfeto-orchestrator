using System;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class CgroupLeafTests : TestBase
{
    private const string OWN = "/proc/self/cgroup";

    private const string SERVICE = "/sys/fs/cgroup/system.slice/o.service";

    private const string LEAF = SERVICE + "/init";

    private const string SUBTREE = SERVICE + "/cgroup.subtree_control";

    private const string LIMITS = " — container resource limits may not apply";

    [Theory]
    [InlineData("0::/system.slice/o.service\n", "/system.slice/o.service\n")]
    [InlineData("0::/a:b\n", "/a\n")]
    [InlineData("no colon\n", "no colon\n")]
    [InlineData("a:b\n", "\n")]
    [InlineData("12:pids:/x\n0::/y", "/x\n/y\n")]
    [InlineData("\n\n", "\n\n")]
    [InlineData("", "")]
    public static void TheCgroupIsCutsThirdField(string content, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: Encoding.UTF8.GetString(CgroupLeaf.Cut(Encoding.UTF8.GetBytes(content)))
        );
    }

    [Theory]
    [InlineData("1 2\n3", "1|2|3")]
    [InlineData("  \t1\t\t2  \n\n", "1|2")]
    [InlineData("", "")]
    [InlineData(" \n\t", "")]
    [InlineData("a*b", "a*b")]
    public static void TheProcessesAreTheWordsBashSplits(string text, string expected)
    {
        Assert.Equal(
            expected: expected,
            actual: string.Join(
                separator: '|',
                values: CgroupLeaf.Words(Encoding.UTF8.GetBytes(text)).Select(static w => Encoding.UTF8.GetString(w))
            )
        );
    }

    [Theory]
    [InlineData("0::/user.slice/user-1.slice/session-1.scope\n")]
    [InlineData("0::/\n")]
    [InlineData("0::/system.slice\n")]
    [InlineData("0::/x/system.slice/o.service\n")]
    public async Task OutsideASystemServiceNothingIsDoneAsync(string cgroup)
    {
        FakeStartUpTools tools = new();
        tools.Readable[OWN] = Encoding.UTF8.GetBytes(cgroup);

        (string parent, FakeBashLog log) = await this.RunAsync(tools);

        Assert.Equal(expected: string.Empty, actual: parent);
        Assert.Empty(tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task AnUnreadableCgroupDoesNothingAsync()
    {
        FakeStartUpTools tools = new();

        (string parent, _) = await this.RunAsync(tools);

        Assert.Equal(expected: string.Empty, actual: parent);
        Assert.Empty(tools.Calls);
    }

    [Theory]
    [InlineData("0::/system.slice/o.service/0\n", "/system.slice/o.service")]
    [InlineData("0::/system.slice/o.service/a/b\n\n", "/system.slice/o.service/a")]
    [InlineData("0::/system.slice//\n", "/system.slice/")]
    public async Task InALeafTheServiceIsTheParentAndNothingIsWrittenAsync(string cgroup, string expected)
    {
        FakeStartUpTools tools = new();
        tools.Readable[OWN] = Encoding.UTF8.GetBytes(cgroup);

        (string parent, FakeBashLog log) = await this.RunAsync(tools);

        Assert.Equal(expected: expected, actual: parent);
        Assert.Empty(tools.Calls);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task InTheServiceEveryProcessMovesThenTheControllersAreEnabledAsync()
    {
        FakeStartUpTools tools = new();
        tools.Readable[OWN] = "0::/system.slice/o.service\n"u8.ToArray();
        tools.Readable[SERVICE + "/cgroup.procs"] = "12\n345\n"u8.ToArray();
        tools.Unwritable.Add(SUBTREE);

        (string parent, FakeBashLog log) = await this.RunAsync(tools);

        Assert.Equal(expected: "/system.slice/o.service", actual: parent);
        Assert.Equal(
            expected:
            [
                "mkdir " + LEAF,
                "write " + LEAF + "/cgroup.procs 12\n",
                "write " + LEAF + "/cgroup.procs 345\n",
                "write " + SUBTREE + " +cpu\n",
                "write " + SUBTREE + " +memory\n",
                "write " + SUBTREE + " +pids\n",
                "write " + SUBTREE + " +io\n",
            ],
            actual: tools.Calls
        );
        Assert.Equal(
            expected:
            [
                "warn Cannot enable cpu controller in /system.slice/o.service" + LIMITS,
                "warn Cannot enable memory controller in /system.slice/o.service" + LIMITS,
                "warn Cannot enable pids controller in /system.slice/o.service" + LIMITS,
                "warn Cannot enable io controller in /system.slice/o.service" + LIMITS,
            ],
            actual: log.Lines
        );
    }

    [Fact]
    public async Task NoProcessesToReadMovesNoneAsync()
    {
        FakeStartUpTools tools = new();
        tools.Readable[OWN] = "0::/system.slice/o.service"u8.ToArray();

        (string parent, FakeBashLog log) = await this.RunAsync(tools);

        Assert.Equal(expected: "/system.slice/o.service", actual: parent);
        Assert.Equal(expected: 5, actual: tools.Calls.Count);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task ALeafThatCannotBeMadeSetsNoParentAsync()
    {
        FakeStartUpTools tools = new();
        tools.Readable[OWN] = "0::/system.slice/o.service\n"u8.ToArray();
        tools.Unmakeable.Add(LEAF);

        (string parent, FakeBashLog log) = await this.RunAsync(tools);

        Assert.Equal(expected: string.Empty, actual: parent);
        Assert.Equal(expected: ["mkdir " + LEAF], actual: tools.Calls);
        Assert.Equal(expected: ["warn Cannot create leaf cgroup " + LEAF + LIMITS], actual: log.Lines);
    }

    [Theory]
    [InlineData("303a3a2fc3", false)]
    [InlineData("303a002f", false)]
    [InlineData("303a3a2fc3a9", true)]
    public static void ACgroupThatIsNotUtf8IsRefused(string content, bool accepted)
    {
        FakeStartUpTools tools = new();
        tools.Readable[OWN] = Convert.FromHexString(content);

        Assert.Equal(
            expected: accepted,
            actual: new CgroupLeaf(tools: tools, log: new FakeBashLog()).Refusal() is null
        );
    }

    [Fact]
    public static void NoCgroupToReadIsNotRefused()
    {
        Assert.Null(new CgroupLeaf(tools: new FakeStartUpTools(), log: new FakeBashLog()).Refusal());
    }

    private async Task<(string Parent, FakeBashLog Log)> RunAsync(FakeStartUpTools tools)
    {
        FakeBashLog log = new();
        byte[] parent = await new CgroupLeaf(tools: tools, log: log).RunAsync(this.CancellationToken());

        return (Encoding.UTF8.GetString(parent), log);
    }
}
