using System.Linq;
using System.Threading.Tasks;
using FunFair.Test.Common;
using Xunit;

namespace Credfeto.Orchestrator.Run.Tests;

public sealed class RunLockTests : TestBase
{
    private const string HELD_LINE = "info Another oneshot instance is already running for 'acme' — exiting cleanly";

    [Fact]
    public async Task TheLockIsTakenOnDescriptorNineInTheOwnersFileAsync()
    {
        FakeStartUpTools tools = new();
        FakeBashLog log = new();

        int? status = await new RunLock(tools: tools, log: log).RunAsync(
            values: LockValues.For(owner: "acme"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Null(status);
        Assert.Equal(
            expected: ["mkdir -p /state/locks", "open /state/locks/acme.lock at 9", "flock 9"],
            actual: tools.Calls
        );
        Assert.Empty(log.Lines);
        Assert.Equal(expected: DescriptorUse.INHERITED, actual: tools.Descriptor(RunLock.LockDescriptor));
    }

    [Fact]
    public async Task WithNoOwnerTheLockFileIsTheGlobalOneAsync()
    {
        FakeStartUpTools tools = new();

        int? status = await new RunLock(tools: tools, log: new FakeBashLog()).RunAsync(
            values: LockValues.For(),
            cancellationToken: this.CancellationToken()
        );

        Assert.Null(status);
        Assert.Equal(expected: "open /state/locks/_global.lock at 9", actual: tools.Calls[1]);
    }

    [Theory]
    [InlineData("acme", HELD_LINE)]
    [InlineData("", "info Another oneshot instance is already running for 'global' — exiting cleanly")]
    public async Task ALockAnotherRunHoldsEndsTheRunWithStatusZeroAndMainsLineAsync(string owner, string line)
    {
        FakeStartUpTools tools = new();
        tools.LockErrors[RunLock.LockDescriptor] = 11;
        FakeBashLog log = new();

        int? status = await new RunLock(tools: tools, log: log).RunAsync(
            values: LockValues.For(owner: owner),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: [line], actual: log.Lines);
    }

    [Fact]
    public async Task AFlockThatFailsOtherwisePrintsFlocksLineFirstAsync()
    {
        FakeStartUpTools tools = new();
        tools.LockErrors[RunLock.LockDescriptor] = 9;
        FakeBashLog log = new();

        int? status = await new RunLock(tools: tools, log: log).RunAsync(
            values: LockValues.For(owner: "acme"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 0, actual: status);
        Assert.Equal(expected: ["text flock: 9: Bad file descriptor\n", HELD_LINE], actual: log.Lines);
    }

    [Theory]
    [InlineData("C.UTF-8", "text mkdir: cannot create directory ‘/state/locks’: Permission denied\n")]
    [InlineData("", "text mkdir: cannot create directory '/state/locks': Permission denied\n")]
    [InlineData("C", "text mkdir: cannot create directory '/state/locks': Permission denied\n")]
    public async Task ALockDirectoryThatCannotBeMadeDiesAfterMkdirsLineAsync(string locale, string line)
    {
        FakeStartUpTools tools = new();
        tools.Unmakeable.Add("/state/locks");
        tools.Variables["LANG"] = locale;
        FakeBashLog log = new();

        int? status = await new RunLock(tools: tools, log: log).RunAsync(
            values: LockValues.For(owner: "acme"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: 1, actual: status);
        Assert.Equal(expected: [line, "die Failed to create lock directory at /state/locks"], actual: log.Lines);
        Assert.Equal(expected: ["mkdir -p /state/locks"], actual: tools.Calls);
    }

    [Fact]
    public async Task ALockFileThatCannotBeOpenedLeavesTheLockToBashSayingNothingAsync()
    {
        FakeStartUpTools tools = new();
        tools.Unopenable.Add("/state/locks/acme.lock");
        FakeBashLog log = new();

        int? status = await new RunLock(tools: tools, log: log).RunAsync(
            values: LockValues.For(owner: "acme"),
            cancellationToken: this.CancellationToken()
        );

        Assert.Equal(expected: RunLock.LeftToBash, actual: status);
        Assert.Empty(log.Lines);
        Assert.Equal(expected: ["mkdir -p /state/locks", "open /state/locks/acme.lock at 9"], actual: tools.Calls);
    }

    [Fact]
    public static void APlainStateDirectoryAndKnownLocaleAreNotRefused()
    {
        FakeStartUpTools tools = new();
        tools.Variables["LANG"] = "en_GB.UTF-8";
        tools.Variables["TZ"] = "Europe/London";

        Assert.Null(new RunLock(tools: tools, log: new FakeBashLog()).Refusal(LockValues.For(owner: "acme")));
    }

    [Theory]
    [InlineData("/st'ate")]
    [InlineData("/st\\ate")]
    [InlineData("-state")]
    [InlineData("/stäte")]
    [InlineData("/st\tate")]
    [InlineData("/st\u007fate")]
    public static void AStateDirectoryMkdirWouldShowOtherwiseIsRefused(string directory)
    {
        Assert.NotNull(
            new RunLock(tools: new FakeStartUpTools(), log: new FakeBashLog()).Refusal(
                LockValues.For(owner: "acme", stateDirectory: directory)
            )
        );
    }

    [Theory]
    [InlineData("LANGUAGE", "de")]
    [InlineData("LC_ALL", "de_DE.UTF-8")]
    [InlineData("LANG", "xx_YY")]
    [InlineData("TZ", "Europe/Lon�don")]
    [InlineData("TZDIR", "/usr/share/zone�info")]
    public static void AnEnvironmentTheToolCannotSpeakForIsRefused(string name, string value)
    {
        FakeStartUpTools tools = new();
        tools.Variables[name] = value;

        Assert.NotNull(new RunLock(tools: tools, log: new FakeBashLog()).Refusal(LockValues.For(owner: "acme")));
    }

    [Fact]
    public static void AnEmptyLanguageIsNotRefused()
    {
        FakeStartUpTools tools = new();
        tools.Variables["LANGUAGE"] = string.Empty;

        Assert.Null(new RunLock(tools: tools, log: new FakeBashLog()).Refusal(LockValues.For(owner: "acme")));
    }

    [Theory]
    [InlineData(RunLock.LockDescriptor)]
    [InlineData(RunLock.FirstVariableDescriptor)]
    public static void ADescriptorBashWouldUseThatIsTheRuntimesIsRefused(int descriptor)
    {
        FakeStartUpTools tools = new();
        tools.Descriptors[descriptor] = DescriptorUse.RUNTIME;

        Assert.NotNull(new RunLock(tools: tools, log: new FakeBashLog()).Refusal(LockValues.For(owner: "acme")));
    }

    [Fact]
    public static void TheDigestDescriptorIsTheLowestFromTenBashHasNotOpen()
    {
        FakeStartUpTools tools = new();
        tools.Descriptors[10] = DescriptorUse.INHERITED;
        tools.Descriptors[11] = DescriptorUse.INHERITED;
        tools.Descriptors[13] = DescriptorUse.INHERITED;
        RunLock runLock = new(tools: tools, log: new FakeBashLog());

        Assert.Equal(expected: 12, actual: runLock.DigestDescriptor());

        tools.Descriptors[12] = DescriptorUse.RUNTIME;
        Assert.Equal(expected: 12, actual: runLock.DigestDescriptor());
        Assert.NotNull(runLock.Refusal(LockValues.For(owner: "acme")));
    }

    [Theory]
    [InlineData("/st*ate", null)]
    [InlineData("/st?ate", null)]
    [InlineData("/st[ate", null)]
    [InlineData("/state", "a*b")]
    [InlineData("/state", "a?b")]
    [InlineData("/state", "a[b")]
    [InlineData("/state", "a\\b")]
    [InlineData("/state", "a�b")]
    public static void WithNoOwnerWhatTheGlobWouldReadAsAPatternIsRefused(string stateDirectory, string? directory)
    {
        FakeStartUpTools tools = new();

        if (directory is not null)
        {
            tools.Directories[stateDirectory] = [directory];
            tools.Directories[stateDirectory + "/" + directory] = [];
        }

        RunLock runLock = new(tools: tools, log: new FakeBashLog());

        Assert.NotNull(runLock.Refusal(LockValues.For(stateDirectory: stateDirectory)));
        // with an owner there is no glob
        Assert.Null(runLock.Refusal(LockValues.For(owner: "acme", stateDirectory: stateDirectory)));
    }

    [Theory]
    [InlineData(".a*b")]
    [InlineData("plain")]
    public static void WithNoOwnerAHiddenOrPlainNameIsNotRefused(string name)
    {
        FakeStartUpTools tools = new();
        tools.Directories["/state"] = [name, "x*y"];
        tools.Directories["/state/" + name] = [];

        // x*y is a file: the glob's */ does not give it
        Assert.Null(new RunLock(tools: tools, log: new FakeBashLog()).Refusal(LockValues.For()));
    }

    [Theory]
    [InlineData("en_GB.UTF-8", 2, false)]
    [InlineData("en_GB.UTF-8", 1, true)]
    [InlineData("en_GB.UTF-8", 0, true)]
    [InlineData("C.UTF-8", 2, true)]
    [InlineData("C", 3, true)]
    public static void WithNoOwnerSeveralOwnersToSortInEnglishAreRefused(string locale, int owners, bool accepted)
    {
        FakeStartUpTools tools = new();
        tools.Variables["LC_COLLATE"] = locale;
        tools.Variables["LC_CTYPE"] = "C.UTF-8";
        string[] names =
        [
            "locks",
            "quiet",
            .. Enumerable
                .Range(start: 0, count: owners)
                .Select(static n => "owner" + n.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        ];
        tools.Directories["/state"] = names;
        tools.Directories["/state/locks"] = ["_global.lock"];
        tools.Directories["/state/quiet"] = ["last-digest-sent"];

        foreach (string name in names.Skip(2))
        {
            tools.Directories["/state/" + name] = ["session-denials.2025-12-16"];
        }

        RunLock runLock = new(tools: tools, log: new FakeBashLog());

        Assert.Equal(expected: accepted, actual: runLock.Refusal(LockValues.For()) is null);
        Assert.Null(runLock.Refusal(LockValues.For(owner: "owner0")));
    }
}
