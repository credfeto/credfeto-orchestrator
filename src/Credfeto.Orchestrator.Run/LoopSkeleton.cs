using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Credfeto.Orchestrator.Run;

// oneshot's per-item loop driven by the tool's run (slice 118 of ~123 of #252): before each item the child oneshot asks
// with the fields "next" and the index of the item it would run next (from 0), each ended by a NUL; the answer is
// "item" and the index of the next item in the work queue's order, or, once every item has been given, "end". The
// child takes only the item it would run next itself, or the end once it has run every item (lib/pinned-exec's
// run_loop_next_item), and finishes the loop itself on any other answer. With a pull request reader (--pr-read, slice
// 119 of ~126) the child may also ask for the pull request read of the item it is running: the fields "pr", the item's
// index (the one given last), the request's twelve values (PullRequestReadRequest: the number, repository, login,
// retry count and delay, command, MCP URL, "set" or nothing and PATH, "set" or nothing and HOME, and the count of
// environment entries) and that many entries, each ended by a NUL; the answer is the reader's (PullRequestRead), or
// "refused" for an index that is not the item given last. With the Blocked step too (--pr-blocked, slice 120 of ~127)
// the child may then ask for the Blocked step of the pull request read last: the fields "blocked", the item's index,
// the request's nine values (PullRequestBlockedRequest: the number, repository, session directory, command, "set" or
// nothing and PATH, "set" or nothing and HOME, and the count of environment entries) and that many entries, each ended
// by a NUL; the answer is the step's (PullRequestBlocked) for the item given last whose pull request the reader read
// last, open, with the same number and repository, once, or "refused". Take returns the answers to every whole request
// in what the child wrote, or null once the child wrote anything that is not a request: the run then stops answering.
// With the Blocked side too (--pr-blocked-side, slice 121 of ~128) the child may then ask for the Blocked side of the
// pull request whose Blocked step was answered last: the fields "blocked-side", the item's index, the request's
// thirteen values (PullRequestBlockedSideRequest: the number, repository, session directory, command, image, the
// three caps, "set" or nothing and PATH, "set" or nothing and HOME, and the count of environment entries) and that many
// entries, each ended by a NUL; the answer is the side's (PullRequestBlockedSide), from the JSON of the run's own read,
// for the item given last whose Blocked step was answered last, blocked or still-blocked, with the same number and
// repository, once, or "refused". With the Discord blocked notice too (--pr-blocked-notice, slice 122 of ~128) the
// child may then ask for the notice of the pull request whose Blocked side was answered last: the fields
// "blocked-notice", the item's index, the request's seventeen values (PullRequestBlockedNoticeRequest: the number,
// repository, REPO_FULL, session directory, command, webhook list, the four board cache values, the option count and
// options, "set" or nothing and PATH, "set" or nothing and HOME, and the count of environment entries) and that many
// entries, each ended by a NUL; the answer is the notice's (PullRequestBlockedNotice) for the item given last whose
// Blocked side was answered last, blocked or blocked-unmarked, with the same number and repository, once, or
// "refused". With the stand-off check too (--pr-standoff, slice 123 of ~132) the child may ask, after the Blocked step
// was answered unblocked, for the stand-off check of that pull request: the fields "standoff", the item's index, the
// request's eighteen values (PullRequestStandOffRequest: the number, repository, REPO_FULL, OWNER, command, MCP URL,
// whitelist, Apps list, PR create bot, retry count and delay, login, e-mail, "set" or nothing and PATH, "set" or
// nothing and HOME, and the count of environment entries) and that many entries, each ended by a NUL; the answer is the
// check's (PullRequestStandOff), from the JSON of the run's own read, for the item given last whose Blocked step was
// answered unblocked last, with the same number and repository, once, or "refused".
public sealed class LoopSkeleton
{
    // The most digits an index in a request may have, as the work queue's counts
    private const int MAX_INDEX_DIGITS = 9;

    // The fields of a pull request read request after "pr" and the index, and the most digits its entry count and the
    // most bytes it may have
    private const int READ_FIELDS = 12;

    // and of a Blocked step request after "blocked" and the index
    private const int BLOCKED_FIELDS = 9;

    private const int MAX_ENTRY_DIGITS = 6;

    private const int MAX_REQUEST_BYTES = 16 * 1024 * 1024;

    // Where the set marks and values of PATH and HOME are among the values after the index
    private const int PATH_SET = 7;

    private const int PATH_VALUE = 8;

    private const int HOME_SET = 9;

    private const int HOME_VALUE = 10;

    // and among a Blocked step request's
    private const int BLOCKED_PATH_SET = 4;

    private const int BLOCKED_HOME_SET = 6;

    // and after "blocked-side" and the index
    private const int SIDE_FIELDS = 13;

    private const int SIDE_PATH_SET = 8;

    private const int SIDE_HOME_SET = 10;

    // and after "blocked-notice" and the index
    private const int NOTICE_FIELDS = 17;

    private const int NOTICE_PATH_SET = 12;

    private const int NOTICE_HOME_SET = 14;

    // and after "standoff" and the index
    private const int STANDOFF_FIELDS = 18;

    private const int STANDOFF_PATH_SET = 13;

    private const int STANDOFF_HOME_SET = 15;

    // and after "rest" and the index
    private const int REST_FIELDS = 38;

    private const int REST_PATH_SET = 33;

    private const int REST_HOME_SET = 35;

    // and after "issue" and the index (slice 125 of 128)
    private const int ISSUE_FIELDS = 15;

    private static readonly byte[] Next = "next"u8.ToArray();

    private static readonly byte[] Read = "pr"u8.ToArray();

    private static readonly byte[] Blocked = "blocked"u8.ToArray();

    private static readonly byte[] BlockedSide = "blocked-side"u8.ToArray();

    private static readonly byte[] BlockedNotice = "blocked-notice"u8.ToArray();

    private static readonly byte[] StandOff = "standoff"u8.ToArray();

    private static readonly byte[] Rest = "rest"u8.ToArray();

    private static readonly byte[] Issue = "issue"u8.ToArray();

    private readonly PullRequestBlocked? _blocked;
    private readonly int _count;
    private readonly PullRequestBlockedNotice? _notice;
    private readonly List<byte> _pending = [];
    private readonly PullRequestRead? _reader;
    private readonly PullRequestBlockedSide? _side;
    private readonly PullRequestStandOff? _standOff;
    private readonly PullRequestRest? _rest;
    private readonly IssuePath? _issue;

    // The item whose Blocked step was answered last, blocked or still-blocked, and its read; null otherwise
    private (int Index, PullRequestOpenRead Read)? _lastBlocked;

    // The item whose Blocked side was answered last, blocked or blocked-unmarked, and its read; null otherwise
    private (int Index, PullRequestOpenRead Read)? _lastSide;

    // The item whose Blocked step was answered last, unblocked, and its read; null otherwise
    private (int Index, PullRequestOpenRead Read)? _lastUnblocked;

    // The item whose stand-off check was answered last, none, its read and the trusted logins; null otherwise
    private (int Index, PullRequestOpenRead Read, byte[] Logins)? _lastNone;

    // The item whose pull request the reader read last, open, and what it read; null when the last read was not one
    private (int Index, PullRequestOpenRead Read)? _lastOpen;
    private bool _stopped;

    public LoopSkeleton(
        int count,
        PullRequestRead? reader = null,
        PullRequestBlocked? blocked = null,
        PullRequestBlockedSide? side = null,
        PullRequestBlockedNotice? notice = null,
        PullRequestStandOff? standOff = null,
        PullRequestRest? rest = null,
        IssuePath? issue = null
    )
    {
        this._count = count;
        this._reader = reader;
        this._blocked = reader is null ? null : blocked;
        this._side = this._blocked is null ? null : side;
        this._notice = this._side is null ? null : notice;
        this._standOff = this._blocked is null ? null : standOff;
        this._rest = this._standOff is null ? null : rest;
        this._issue = issue;
    }

    // How many items have been given
    public int Given { get; private set; }

    // The child oneshot's pid, in whose working directory a pull request read's commands run
    public int Child { get; set; }

    public byte[]? Take(ReadOnlySpan<byte> written)
    {
        if (this._stopped)
        {
            return null;
        }

        this._pending.AddRange(written);
        List<byte> answers = [];

        while (true)
        {
            int? used = this.TakeOne(answers);

            if (used is null)
            {
                this._stopped = true;

                return null;
            }

            if (used.Value == 0)
            {
                return [.. answers];
            }

            this._pending.RemoveRange(index: 0, count: used.Value);
        }
    }

    // Answers the request at the start of what is pending: the bytes it used (0 when it is not whole yet), or null when
    // it is not a request
    private int? TakeOne(List<byte> answers)
    {
        int first = this._pending.IndexOf(0);

        if (first < 0)
        {
            return this.PendingStartsAKind() ? 0 : null;
        }

        if (this.TryTakeKind(first: first, answers: answers, used: out int? used))
        {
            return used;
        }

        if (first != Next.Length || !this.PendingStartsWith(Next))
        {
            return null;
        }

        int second = this._pending.IndexOf(item: 0, index: first + 1);

        if (second < 0)
        {
            return this._pending.Count - (first + 1) <= MAX_INDEX_DIGITS ? 0 : null;
        }

        int digits = second - (first + 1);

        if (digits is 0 or > MAX_INDEX_DIGITS || !this.AllDigits(from: first + 1, count: digits))
        {
            return null;
        }

        this.ForgetLast();
        answers.AddRange(this.Answer());

        return second + 1;
    }

    // A request of one of the pull-request kinds at the start of what is pending, first its first NUL: whether it is
    // one, and if so the bytes it used as TakeOne answers them
    private bool TryTakeKind(int first, List<byte> answers, out int? used)
    {
        if (first == Read.Length && this.PendingStartsWith(Read))
        {
            used = this.TakeRead(answers);

            return true;
        }

        if (first == Blocked.Length && this.PendingStartsWith(Blocked))
        {
            used = this.TakeBlocked(answers);

            return true;
        }

        if (first == BlockedSide.Length && this.PendingStartsWith(BlockedSide))
        {
            used = this.TakeBlockedSide(answers);

            return true;
        }

        if (first == BlockedNotice.Length && this.PendingStartsWith(BlockedNotice))
        {
            used = this.TakeBlockedNotice(answers);

            return true;
        }

        if (first == StandOff.Length && this.PendingStartsWith(StandOff))
        {
            used = this.TakeStandOff(answers);

            return true;
        }

        if (first == Rest.Length && this.PendingStartsWith(Rest))
        {
            used = this.TakeRest(answers);

            return true;
        }

        if (first == Issue.Length && this.PendingStartsWith(Issue))
        {
            used = this.TakeIssue(answers);

            return true;
        }

        used = null;

        return false;
    }

    // A pull request read request at the start of what is pending: the bytes it used (0 when it is not whole yet), or
    // null when it is not one, or the run has no reader
    private int? TakeRead(List<byte> answers)
    {
        if (this._reader is null)
        {
            return null;
        }

        List<byte[]> fields = [];
        int? at = this.Fields(start: Read.Length + 1, values: READ_FIELDS, fields: fields);

        if (at is not > 0)
        {
            return at;
        }

        PullRequestReadRequest? request = Request(fields);

        if (request is null)
        {
            return null;
        }

        this.ForgetLast();

        if (this.Given > 0 && request.Index == this.Given - 1)
        {
            byte[] answer = this._reader.Read(request: request, child: this.Child);
            answers.AddRange(answer);

            if (this._reader.LastOpen is { } read)
            {
                this._lastOpen = (request.Index, read);
            }
        }
        else
        {
            answers.AddRange(PullRequestRead.RefusedAnswer);
        }

        return at;
    }

    // A Blocked step request at the start of what is pending, as TakeRead: answered for the pull request read last,
    // open, of the item given last, with the same number and repository, else refused; the read is used up either way
    private int? TakeBlocked(List<byte> answers)
    {
        if (this._blocked is null)
        {
            return null;
        }

        List<byte[]> fields = [];
        int? at = this.Fields(start: Blocked.Length + 1, values: BLOCKED_FIELDS, fields: fields);

        if (at is not > 0)
        {
            return at;
        }

        PullRequestBlockedRequest? request = BlockedRequest(fields);

        if (request is null)
        {
            return null;
        }

        (int Index, PullRequestOpenRead Read)? last = this._lastOpen;
        this.ForgetLast();

        if (last is { } open && this.IsLastOpen(request: request, open: open))
        {
            byte[] answer = this._blocked.Take(request: request, blocked: open.Read.Blocked, child: this.Child);
            answers.AddRange(answer);

            if (this._blocked.LeftBlocked)
            {
                this._lastBlocked = open;
            }

            if (this._blocked.LeftUnblocked)
            {
                this._lastUnblocked = open;
            }
        }
        else
        {
            answers.AddRange(PullRequestBlocked.RefusedAnswer);
        }

        return at;
    }

    // A Blocked side request at the start of what is pending, as TakeBlocked: answered for the pull request whose
    // Blocked step was answered last, blocked or still-blocked, of the item given last, with the same number and
    // repository, from that read's JSON, else refused; the Blocked answer is used up either way
    private int? TakeBlockedSide(List<byte> answers)
    {
        PullRequestBlockedSide? side = this._side;

        return side is null
            ? null
            : this.Whole(start: BlockedSide.Length + 1, values: SIDE_FIELDS, answers: answers, answer: fields =>
                this.AnswerSide(side: side, fields: fields)
            );
    }

    // A request whose fields Fields reads from start, answered by answer: the bytes it used (0 when it is not whole
    // yet), or null when it is not one (answer gave null)
    private int? Whole(int start, int values, List<byte> answers, Func<List<byte[]>, byte[]?> answer)
    {
        List<byte[]> fields = [];
        int? at = this.Fields(start: start, values: values, fields: fields);

        if (at is not > 0)
        {
            return at;
        }

        byte[]? answered = answer(fields);

        if (answered is null)
        {
            return null;
        }

        answers.AddRange(answered);

        return at;
    }

    // The side's answer to the request in fields, or null when they are not one
    private byte[]? AnswerSide(PullRequestBlockedSide side, List<byte[]> fields)
    {
        PullRequestBlockedSideRequest? request = SideRequest(fields);
        (int Index, PullRequestOpenRead Read)? last = this._lastBlocked;

        if (request is null)
        {
            return null;
        }

        this.ForgetLast();

        if (last is not { } kept || !this.IsLastSide(request: request, kept: kept))
        {
            return PullRequestBlockedSide.RefusedAnswer;
        }

        byte[] answer = side.Take(request: request, json: kept.Read.Json, child: this.Child);

        if (side.LeftBlocked)
        {
            this._lastSide = kept;
        }

        return answer;
    }

    // A notice request at the start of what is pending, as TakeBlockedSide: answered for the pull request whose Blocked
    // side was answered last, blocked or blocked-unmarked, of the item given last, with the same number and
    // repository, else refused; the side's answer is used up either way
    private int? TakeBlockedNotice(List<byte> answers)
    {
        PullRequestBlockedNotice? notice = this._notice;

        return notice is null
            ? null
            : this.Whole(start: BlockedNotice.Length + 1, values: NOTICE_FIELDS, answers: answers, answer: fields =>
                this.AnswerNotice(notice: notice, fields: fields)
            );
    }

    // The notice's answer to the request in fields, or null when they are not one
    private byte[]? AnswerNotice(PullRequestBlockedNotice notice, List<byte[]> fields)
    {
        PullRequestBlockedNoticeRequest? request = NoticeRequest(fields);
        (int Index, PullRequestOpenRead Read)? last = this._lastSide;

        if (request is null)
        {
            return null;
        }

        this.ForgetLast();

        bool kept =
            last is { } side
            && this.IsLast(index: request.Index, number: request.Number, repository: request.Repository, last: side);

        return kept ? notice.Take(request: request, child: this.Child) : PullRequestBlockedNotice.RefusedAnswer;
    }

    // A stand-off request at the start of what is pending, as TakeBlockedSide: answered for the pull request whose
    // Blocked step was answered last, unblocked, of the item given last, with the same number and repository, from that
    // read's JSON, else refused; the Blocked answer is used up either way
    private int? TakeStandOff(List<byte> answers)
    {
        PullRequestStandOff? standOff = this._standOff;

        return standOff is null
            ? null
            : this.Whole(start: StandOff.Length + 1, values: STANDOFF_FIELDS, answers: answers, answer: fields =>
                this.AnswerStandOff(standOff: standOff, fields: fields)
            );
    }

    // The check's answer to the request in fields, or null when they are not one
    private byte[]? AnswerStandOff(PullRequestStandOff standOff, List<byte[]> fields)
    {
        PullRequestStandOffRequest? request = StandOffRequest(fields);
        (int Index, PullRequestOpenRead Read)? last = this._lastUnblocked;

        if (request is null)
        {
            return null;
        }

        this.ForgetLast();

        return last is { } unblocked && this.IsLastUnblocked(request: request, unblocked: unblocked)
            ? this.CheckStandOff(standOff: standOff, request: request, unblocked: unblocked)
            : PullRequestStandOff.RefusedAnswer;
    }

    // The check's answer for the pull request given last, kept with the trusted logins when it was none
    private byte[] CheckStandOff(
        PullRequestStandOff standOff,
        PullRequestStandOffRequest request,
        (int Index, PullRequestOpenRead Read) unblocked
    )
    {
        byte[] answer = standOff.Take(request: request, json: unblocked.Read.Json, child: this.Child);

        if (standOff.LeftNone is { } logins)
        {
            this._lastNone = (unblocked.Index, unblocked.Read, logins);
        }

        return answer;
    }

    // A request for the rest of the pull-request path at the start of what is pending, as TakeStandOff: answered for
    // the pull request whose stand-off check was answered last, none, of the item given last, with the same number and
    // repository, from that read's JSON and fields and the check's trusted logins, else refused; the stand-off answer
    // is used up either way
    private int? TakeRest(List<byte> answers)
    {
        PullRequestRest? rest = this._rest;

        return rest is null
            ? null
            : this.Whole(start: Rest.Length + 1, values: REST_FIELDS, answers: answers, answer: fields =>
                this.AnswerRest(rest: rest, fields: fields)
            );
    }

    // The path's answer to the request in fields, or null when they are not one
    private byte[]? AnswerRest(PullRequestRest rest, List<byte[]> fields)
    {
        PullRequestRestRequest? request = RestRequest(fields);
        (int Index, PullRequestOpenRead Read, byte[] Logins)? last = this._lastNone;

        if (request is null)
        {
            return null;
        }

        this.ForgetLast();

        return
            last is { } none
            && this.IsLast(
                index: request.Index,
                number: request.Number,
                repository: request.Repository,
                last: (none.Index, none.Read)
            )
            ? rest.Take(request: request, read: none.Read, trustedLogins: none.Logins, child: this.Child)
            : PullRequestRest.RefusedAnswer;
    }

    // A request for an Issue's path from its fingerprint on (slice 125 of 128) at the start of what is pending: answered
    // for the item given last, else refused
    private int? TakeIssue(List<byte> answers)
    {
        IssuePath? issue = this._issue;

        return issue is null
            ? null
            : this.Whole(start: Issue.Length + 1, values: ISSUE_FIELDS, answers: answers, answer: fields =>
                this.AnswerIssue(issue: issue, fields: fields)
            );
    }

    // The path's answer to the request in fields, or null when they are not one
    private byte[]? AnswerIssue(IssuePath issue, List<byte[]> fields)
    {
        IssuePathRequest? request = IssueRequest(fields);

        if (request is null)
        {
            return null;
        }

        this.ForgetLast();

        return this.Given > 0 && request.Index == this.Given - 1 ? issue.Take(request) : IssuePath.RefusedAnswer;
    }

    // The request in the fields after "issue" (the index first), or null when a number or a flag is not one
    private static IssuePathRequest? IssueRequest(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);
        int? schema = Digits(field: fields[9], most: MAX_ENTRY_DIGITS);
        int? maxIdle = Digits(field: fields[10], most: MAX_ENTRY_DIGITS);
        bool? approved = Flag(fields[12]);
        bool? orLater = Flag(fields[13]);

        return index is null || schema is null || maxIdle is null || approved is null || orLater is null
            ? null
            : ReadIssueRequest(
                fields: fields,
                index: index.Value,
                schema: schema.Value,
                maxIdle: maxIdle.Value,
                approved: approved.Value,
                orLater: orLater.Value
            );
    }

    // The request in the fields after "issue", its numbers and flags already read
    private static IssuePathRequest ReadIssueRequest(
        List<byte[]> fields,
        int index,
        int schema,
        int maxIdle,
        bool approved,
        bool orLater
    )
    {
        return new(
            Index: index,
            Number: Encoding.UTF8.GetString(fields[1]),
            Repository: Encoding.UTF8.GetString(fields[2]),
            Command: Encoding.UTF8.GetString(fields[3]),
            CheckoutDirectory: Encoding.UTF8.GetString(fields[4]),
            SessionDirectory: Encoding.UTF8.GetString(fields[5]),
            CharacterType: Encoding.UTF8.GetString(fields[6]),
            Collation: Encoding.UTF8.GetString(fields[7]),
            SchemaVersion: schema,
            MaxIdle: maxIdle,
            Me: Encoding.UTF8.GetString(fields[11]),
            PlanApproved: approved,
            PlanApprovedOrLater: orLater,
            TrustedLogins: Encoding.UTF8.GetString(fields[14]),
            IssueJson: Encoding.UTF8.GetString(fields[8])
        );
    }

    // "true" or "false", as bash's board reads print them; null for anything else
    private static bool? Flag(byte[] field)
    {
        ReadOnlySpan<byte> value = field;
        bool isTrue = value.SequenceEqual("true"u8);
        bool? whenNotTrue = value.SequenceEqual("false"u8) ? false : null;

        return isTrue ? true : whenNotTrue;
    }

    // The request in the fields after "rest" (the index first), or null when the index or a set mark is not one
    private static PullRequestRestRequest? RestRequest(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        bool marked = Mark(fields[1 + REST_PATH_SET]) && Mark(fields[1 + REST_HOME_SET]);

        return index is null || !marked ? null : RestRequest(fields: fields, index: index.Value);
    }

    // The request in the fields after "rest", its index and set marks already checked
    private static PullRequestRestRequest RestRequest(List<byte[]> fields, int index)
    {
        List<ReadOnlyMemory<byte>> values = fields
            .GetRange(index: 1, count: REST_PATH_SET)
            .ConvertAll(static value => (ReadOnlyMemory<byte>)value);

        return new(
            Index: index,
            Number: values[0],
            Repository: values[1],
            RepositoryFull: values[2],
            SessionDirectory: values[3],
            StateDirectory: values[4],
            Command: values[5],
            McpUrl: values[6],
            Login: values[7],
            Priority: values[8],
            Attempts: values[9],
            Delay: values[10],
            SchemaVersion: values[11],
            CiTimeoutMinutes: values[12],
            UnknownMergeStateMinutes: values[13],
            MaxIdle: values[14],
            WorkItemWebhooks: values[15],
            BlockedWebhooks: values[16],
            ApprovalWebhooks: values[17],
            CharacterType: values[18],
            Collation: values[19],
            ProjectId: values[20],
            Fetched: values[21],
            CachedOptionId: values[22],
            CachedPresence: values[23],
            OptionCount: values[24],
            Options: values[25],
            AutoMergeAllowed: values[26],
            MaxTotalInvocations: values[27],
            SimplifyCap: values[28],
            ReviewCap: values[29],
            SecurityCap: values[30],
            CoverageCap: values[31],
            WorkDirectory: values[32],
            Path: SetValue(fields: fields, at: 1 + REST_PATH_SET),
            Home: SetValue(fields: fields, at: 1 + REST_HOME_SET),
            Environment: [.. fields.Skip(1 + REST_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry)]
        );
    }

    private bool IsLastUnblocked(PullRequestStandOffRequest request, (int Index, PullRequestOpenRead Read) unblocked)
    {
        return this.IsLast(
            index: request.Index,
            number: request.Number,
            repository: request.Repository,
            last: unblocked
        );
    }

    // The request in the fields after "standoff" (the index first), or null when the index or a set mark is not one
    private static PullRequestStandOffRequest? StandOffRequest(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        bool marked = Mark(fields[1 + STANDOFF_PATH_SET]) && Mark(fields[1 + STANDOFF_HOME_SET]);

        return index is null || !marked ? null : StandOffRequest(fields: fields, index: index.Value);
    }

    // The request in the fields after "standoff", its index and set marks already checked
    private static PullRequestStandOffRequest StandOffRequest(List<byte[]> fields, int index)
    {
        return new(
            Index: index,
            Number: Value(fields: fields, value: 0),
            Repository: Value(fields: fields, value: 1),
            RepositoryFull: Value(fields: fields, value: 2),
            Owner: Value(fields: fields, value: 3),
            Command: Value(fields: fields, value: 4),
            McpUrl: Value(fields: fields, value: 5),
            Whitelist: Value(fields: fields, value: 6),
            Apps: Value(fields: fields, value: 7),
            Creator: Value(fields: fields, value: 8),
            Attempts: Value(fields: fields, value: 9),
            Delay: Value(fields: fields, value: 10),
            Login: Value(fields: fields, value: 11),
            Email: Value(fields: fields, value: 12),
            Path: SetValue(fields: fields, at: 1 + STANDOFF_PATH_SET),
            Home: SetValue(fields: fields, at: 1 + STANDOFF_HOME_SET),
            Environment: [.. fields.Skip(1 + STANDOFF_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry)]
        );
    }

    // Forgets the pull requests the earlier answers were for
    private void ForgetLast()
    {
        this._lastOpen = null;
        this._lastBlocked = null;
        this._lastSide = null;
        this._lastUnblocked = null;
        this._lastNone = null;
    }

    // The value at its place among those after the index
    private static ReadOnlyMemory<byte> Value(List<byte[]> fields, int value)
    {
        return fields[1 + value];
    }

    // Reads a request's fields from start: the index, values more (an entry count the last) and that many entries,
    // into fields; the bytes the request used, 0 when it is not whole yet, or null when it is not one
    private int? Fields(int start, int values, List<byte[]> fields)
    {
        int at = start;
        int? entries = null;

        while (entries is null || fields.Count < 1 + values + entries.Value)
        {
            int end = this._pending.IndexOf(item: 0, index: at);

            if (end < 0)
            {
                return this._pending.Count <= MAX_REQUEST_BYTES ? 0 : null;
            }

            fields.Add([.. this._pending.GetRange(index: at, count: end - at)]);
            at = end + 1;

            if (fields.Count == 1 + values)
            {
                entries = Digits(field: fields[^1], most: MAX_ENTRY_DIGITS);

                if (entries is null)
                {
                    return null;
                }
            }
        }

        return at;
    }

    // The request in the fields after "pr" (the index first), or null when the index or a set mark is not one
    private static PullRequestReadRequest? Request(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        if (index is null || !Mark(fields[1 + PATH_SET]) || !Mark(fields[1 + HOME_SET]))
        {
            return null;
        }

        return new(
            Index: index.Value,
            Number: fields[1],
            Repository: fields[2],
            Login: fields[3],
            Attempts: fields[4],
            Delay: fields[5],
            Command: fields[6],
            McpUrl: fields[7],
            Path: Optional(set: fields[1 + PATH_SET], value: fields[1 + PATH_VALUE]),
            Home: Optional(set: fields[1 + HOME_SET], value: fields[1 + HOME_VALUE]),
            Environment: [.. fields.Skip(1 + READ_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry)]
        );
    }

    // Whether the Blocked step request is for the pull request read last: the item given last, read at that index,
    // with the same number and repository
    private bool IsLastOpen(PullRequestBlockedRequest request, (int Index, PullRequestOpenRead Read) open)
    {
        return this.IsLast(index: request.Index, number: request.Number, repository: request.Repository, last: open);
    }

    private bool IsLastSide(PullRequestBlockedSideRequest request, (int Index, PullRequestOpenRead Read) kept)
    {
        return this.IsLast(index: request.Index, number: request.Number, repository: request.Repository, last: kept);
    }

    // Whether a request is for the item given last, with the index, number and repository of what was kept for it
    private bool IsLast(
        int index,
        ReadOnlyMemory<byte> number,
        ReadOnlyMemory<byte> repository,
        (int Index, PullRequestOpenRead Read) last
    )
    {
        if (this.Given <= 0 || index != this.Given - 1 || last.Index != index)
        {
            return false;
        }

        bool sameNumber = last.Read.Number.Span.SequenceEqual(number.Span);
        bool sameRepository = last.Read.Repository.Span.SequenceEqual(repository.Span);

        return sameNumber && sameRepository;
    }

    // The request in the fields after "blocked-side" (the index first), or null when the index or a set mark is not one
    private static PullRequestBlockedSideRequest? SideRequest(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        bool marked = Mark(fields[1 + SIDE_PATH_SET]) && Mark(fields[1 + SIDE_HOME_SET]);

        return index is null || !marked ? null : SideRequest(fields: fields, index: index.Value);
    }

    // The request in the fields after "blocked-side", its index and set marks already checked
    private static PullRequestBlockedSideRequest SideRequest(List<byte[]> fields, int index)
    {
        return new(
            Index: index,
            Number: fields[1],
            Repository: fields[2],
            SessionDirectory: fields[3],
            Command: fields[4],
            Image: fields[5],
            MaxEnvUnblocks: fields[6],
            MaxTotal: fields[7],
            MaxIdle: fields[8],
            Path: SetValue(fields: fields, at: 1 + SIDE_PATH_SET),
            Home: SetValue(fields: fields, at: 1 + SIDE_HOME_SET),
            Environment: [.. fields.Skip(1 + SIDE_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry)]
        );
    }

    // The request in the fields after "blocked-notice" (the index first), or null when the index or a set mark is not
    // one
    private static PullRequestBlockedNoticeRequest? NoticeRequest(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        bool marked = Mark(fields[1 + NOTICE_PATH_SET]) && Mark(fields[1 + NOTICE_HOME_SET]);

        return index is null || !marked ? null : NoticeRequest(fields: fields, index: index.Value);
    }

    // The request in the fields after "blocked-notice", its index and set marks already checked
    private static PullRequestBlockedNoticeRequest NoticeRequest(List<byte[]> fields, int index)
    {
        ReadOnlyMemory<byte>? path = SetValue(fields: fields, at: 1 + NOTICE_PATH_SET);
        ReadOnlyMemory<byte>? home = SetValue(fields: fields, at: 1 + NOTICE_HOME_SET);
        IReadOnlyList<ReadOnlyMemory<byte>> environment =
        [
            .. fields.Skip(1 + NOTICE_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry),
        ];

        return new(
            Index: index,
            Number: fields[1],
            Repository: fields[2],
            RepositoryFull: fields[3],
            SessionDirectory: fields[4],
            Command: fields[5],
            Webhooks: fields[6],
            ProjectId: fields[7],
            Fetched: fields[8],
            CachedOption: fields[9],
            CachedPresence: fields[10],
            OptionCount: fields[11],
            Options: fields[12],
            Path: path,
            Home: home,
            Environment: environment
        );
    }

    // The value after the set mark at, or null when it is not set
    private static ReadOnlyMemory<byte>? SetValue(List<byte[]> fields, int at)
    {
        return Optional(set: fields[at], value: fields[at + 1]);
    }

    // The request in the fields after "blocked" (the index first), or null when the index or a set mark is not one
    private static PullRequestBlockedRequest? BlockedRequest(List<byte[]> fields)
    {
        int? index = Digits(field: fields[0], most: MAX_INDEX_DIGITS);

        bool marked = Mark(fields[1 + BLOCKED_PATH_SET]) && Mark(fields[1 + BLOCKED_HOME_SET]);

        return index is null || !marked ? null : BlockedRequest(fields: fields, index: index.Value);
    }

    // The request in the fields after "blocked", its index and set marks already checked
    private static PullRequestBlockedRequest BlockedRequest(List<byte[]> fields, int index)
    {
        ReadOnlyMemory<byte>? path = Optional(
            set: fields[1 + BLOCKED_PATH_SET],
            value: fields[1 + BLOCKED_PATH_SET + 1]
        );
        ReadOnlyMemory<byte>? home = Optional(
            set: fields[1 + BLOCKED_HOME_SET],
            value: fields[1 + BLOCKED_HOME_SET + 1]
        );
        IReadOnlyList<ReadOnlyMemory<byte>> environment =
        [
            .. fields.Skip(1 + BLOCKED_FIELDS).Select(static entry => (ReadOnlyMemory<byte>)entry),
        ];

        return new(
            Index: index,
            Number: fields[1],
            Repository: fields[2],
            SessionDirectory: fields[3],
            Command: fields[4],
            Path: path,
            Home: home,
            Environment: environment
        );
    }

    // "set" or nothing
    private static bool Mark(byte[] set)
    {
        return set.Length == 0 || set.AsSpan().SequenceEqual("set"u8);
    }

    // null for unset (an if, not ?:, whose null would convert through byte[] to an empty value)
    private static ReadOnlyMemory<byte>? Optional(byte[] set, byte[] value)
    {
        if (set.Length == 0)
        {
            return null;
        }

        return value;
    }

    // 1 to most ASCII digits, as a number, else null
    private static int? Digits(byte[] field, int most)
    {
        if (field.Length == 0 || field.Length > most)
        {
            return null;
        }

        int value = 0;

        foreach (byte digit in field)
        {
            if (digit is < (byte)'0' or > (byte)'9')
            {
                return null;
            }

            value = value * 10 + digit - '0';
        }

        return value;
    }

    private byte[] Answer()
    {
        if (this.Given >= this._count)
        {
            return "end\0"u8.ToArray();
        }

        string index = this.Given.ToString(CultureInfo.InvariantCulture);
        ++this.Given;

        return Encoding.ASCII.GetBytes("item\0" + index + "\0");
    }

    // Whether what is pending, with no NUL yet, could still become a request's kind
    private bool PendingStartsAKind()
    {
        return this.PendingIsPrefixOf(Next)
            || this.PendingIsPrefixOf(Read)
            || this.PendingIsPrefixOf(Blocked)
            || this.PendingIsPrefixOf(BlockedSide)
            || this.PendingIsPrefixOf(BlockedNotice)
            || this.PendingIsPrefixOf(StandOff)
            || this.PendingIsPrefixOf(Rest)
            || this.PendingIsPrefixOf(Issue);
    }

    private bool PendingIsPrefixOf(byte[] kind)
    {
        return this._pending.Count <= kind.Length && this.PendingStartsWith(kind[..this._pending.Count]);
    }

    private bool PendingStartsWith(byte[] prefix)
    {
        for (int i = 0; i < prefix.Length; ++i)
        {
            if (this._pending[i] != prefix[i])
            {
                return false;
            }
        }

        return true;
    }

    private bool AllDigits(int from, int count)
    {
        for (int i = from; i < from + count; ++i)
        {
            if (this._pending[i] is < (byte)'0' or > (byte)'9')
            {
                return false;
            }
        }

        return true;
    }
}
