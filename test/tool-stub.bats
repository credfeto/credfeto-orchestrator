#!/usr/bin/env bats
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2016  # answer bodies are expanded by the stub, not here

# The .NET tool's stand-in for bats (test/tool_stub.bash, #252): what it logs, how it answers, and that
# source_oneshot installs it (no area has a switch since slice 96 of ~109).

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

@test "source_oneshot installs the stub as ORCHESTRATOR_CMD, unexported, with no area switch set" {
    [ "${ORCHESTRATOR_CMD}" = "${STUB_BIN}/orchestrator-tool-stub" ]
    [ -x "${ORCHESTRATOR_CMD}" ]
    run bash -c 'printf "%s" "${ORCHESTRATOR_CMD:-unset}"'
    [ "${output}" = "unset" ]
    [ "${ORCHESTRATOR_DOTNET_GITHUB-unset}" = unset ]
    [ "${ORCHESTRATOR_DOTNET_DISCORD-unset}" = unset ]
    local switch="ORCHESTRATOR_DOTNET_""PREDICATES"
    [ "${!switch-unset}" = unset ]
    [ -z "$(tool_stub_calls)" ]
}

@test "the stub logs each call's arguments, stdin and --*-file contents" {
    printf '%s' '{"files":[]}' | "${ORCHESTRATOR_CMD}" predicate pr-has-placeholder-file || true
    printf '%s' 'trusted' > "${TEST_TMP}/t.json"
    printf '%s' 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --trusted-file "${TEST_TMP}/t.json" --schema-version 2 > /dev/null
    "${ORCHESTRATOR_CMD}" predicate pr-is-terminal --review-pipeline-finished $'a\nb' < /dev/null || true
    [ "$(tool_stub_calls)" = "predicate pr-has-placeholder-file
fingerprint pr --trusted-file ${TEST_TMP}/t.json --schema-version 2
predicate pr-is-terminal --review-pipeline-finished a\\nb" ]
    [ "$(tool_stub_stdin 1)" = '{"files":[]}' ]
    [ "$(tool_stub_stdin 2)" = 'item' ]
    [ -z "$(tool_stub_stdin 3)" ]
    [ "$(tool_stub_file 2 trusted-file)" = 'trusted' ]
    [ "$(tool_stub_call_count predicate)" = 2 ]
    [ "$(tool_stub_call_count predicate pr-is-terminal)" = 1 ]
    [ "$(tool_stub_call_count predicate pr-is)" = 0 ]
}

@test "with no answer the stub answers as a tool that knows nothing" {
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal <<< '{}'
    [ "${status}" -eq 3 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-annotate-required-checks --required-file /dev/null <<< '{"a":1}'
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"a":1}' ]
    run "${ORCHESTRATOR_CMD}" predicate pr-latest-trusted-comment-timestamp <<< '{}'
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" podman not-a-command < /dev/null
    [ "${status}" -eq 125 ]
    [ "${stderr}" = "tool stub: no answer for podman not-a-command" ]
}

@test "with no answer the stub answers the discord commands with stand-ins built from what it was given (#252)" {
    run --separate-stderr "${ORCHESTRATOR_CMD}" discord payload work-item --title 'A --b' --url x < /dev/null
    [ "${status}" -eq 0 ]
    [ "$(jq -c . <<< "${output}")" = '{"stub":"discord payload work-item","title":"A --b","url":"x"}' ]
    run "${ORCHESTRATOR_CMD}" discord payload no-work < /dev/null
    [ "$(jq -c . <<< "${output}")" = '{"stub":"discord payload no-work"}' ]
    run "${ORCHESTRATOR_CMD}" discord truncate --max-length 3 <<< 'abcdef'
    [ "${status}" -eq 0 ]
    [ "${output}" = 'abcdef' ]
    run "${ORCHESTRATOR_CMD}" discord item-field --field title <<< '{"title":"T"}'
    [ "${status}" -eq 0 ]
    [ "${output}" = 'T' ]
    run "${ORCHESTRATOR_CMD}" discord item-status --type Issue --id 1 --repo o/r --reason why < /dev/null
    [ "${output}" = '{"type":"Issue","id":"1","repo":"o/r","reason":"why"}' ]
    run "${ORCHESTRATOR_CMD}" discord item-status-log <<< $'{"a":1}\n{"b":2}'
    [ "${output}" = '[{"a":1},{"b":2}]' ]
    run "${ORCHESTRATOR_CMD}" discord no-work-breakdown <<< '[]'
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
}

@test "with no answer the stub answers the checks commands as a minimal tool would (#252)" {
    run "${ORCHESTRATOR_CMD}" checks has-blocked-label <<< '{"labels":[{"name":"x"},{"name":"BLOCKED"}]}'
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" checks has-blocked-label <<< '{"labels":[{"name":"Blocked-ish"}]}'
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" checks priority-for-labels <<< '[{"name":"low"},{"name":"HIGH"}]'
    [ "${status}" -eq 0 ]
    [ "${output}" = High ]
    run "${ORCHESTRATOR_CMD}" checks priority-for-labels <<< 'not json'
    [ "${output}" = Undefined ]
    run "${ORCHESTRATOR_CMD}" checks merge-state-allows-settled --merge-state DIRTY <<< '{}'
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" checks merge-state-allows-settled --merge-state BEHIND <<< '{"reviewDecision":"APPROVED"}'
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" checks merge-state-allows-settled --merge-state BEHIND <<< '{"reviewDecision":"REVIEW_REQUIRED"}'
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" checks session-progress-reason --pre-board A --post-board B --pre-comment-ts '' \
        --post-comment-ts '' --pre-head x --post-head y < /dev/null
    [ "${output}" = "board moved from A to B" ]
    run "${ORCHESTRATOR_CMD}" checks session-progress-reason --pre-board A --post-board A --pre-comment-ts '' \
        --post-comment-ts '' --pre-head x --post-head x < /dev/null
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" checks next-phase --board-status "AI Review" --required-checks-unknown false <<< '{}'
    [ "${output}" = "PHASE E (code review)" ]
    run "${ORCHESTRATOR_CMD}" checks next-phase --board-status Complete --required-checks-unknown false <<< '{}'
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" checks clean-review-comment --status Other < /dev/null
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" checks required-check-names --repo o/r --pr 1 < /dev/null
    [ "${output}" = "[]" ]
    run "${ORCHESTRATOR_CMD}" checks has-running-check-runs --repo o/r --sha abc < /dev/null
    [ "${status}" -eq 1 ]
}

@test "the stub's fingerprint changes exactly when what it was given changes, whatever the temporary file names" {
    local a b c d
    printf 'x' > "${TEST_TMP}/one"
    printf 'x' > "${TEST_TMP}/two"
    a=$(printf 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/one")
    b=$(printf 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/two")
    printf 'y' > "${TEST_TMP}/two"
    c=$(printf 'item' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/two")
    d=$(printf 'other' | "${ORCHESTRATOR_CMD}" fingerprint pr --schema-version 2 --trusted-file "${TEST_TMP}/one")
    [[ "${a}" == "2:stub-"* ]]
    [ "${a}" = "${b}" ]
    [ "${a}" != "${c}" ]
    [ "${a}" != "${d}" ]
}

@test "tool_stub_answer answers calls that start with its words, the newest answer first" {
    tool_stub_answer 0 "first" predicate pr-is-terminal
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal --review-pipeline-finished true < /dev/null
    [ "${status}" -eq 0 ]
    [ "${output}" = "first" ]
    tool_stub_answer 1 "second" predicate pr-is-terminal
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal < /dev/null
    [ "${status}" -eq 1 ]
    [ "${output}" = "second" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-is-terminal-not < /dev/null
    [ "${status}" -eq 3 ]
}

@test "tool_stub_answer_once answers one call each, in order, before any standing answer" {
    tool_stub_answer 3 "" predicate pr-has-pending-ci-checks
    tool_stub_answer_once 0 "a" predicate pr-has-pending-ci-checks
    tool_stub_answer_once 1 "b" predicate pr-has-pending-ci-checks
    run "${ORCHESTRATOR_CMD}" predicate pr-has-pending-ci-checks < /dev/null
    [ "${status}" -eq 0 ]
    [ "${output}" = "a" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-has-pending-ci-checks < /dev/null
    [ "${status}" -eq 1 ]
    [ "${output}" = "b" ]
    run "${ORCHESTRATOR_CMD}" predicate pr-has-pending-ci-checks < /dev/null
    [ "${status}" -eq 3 ]
    [ -z "${output}" ]
}

@test "tool_stub_answer_run runs its body with the call's arguments and stdin" {
    tool_stub_answer_run 'printf "%s|%s" "$*" "$(cat)"; exit 4' github whoami
    run "${ORCHESTRATOR_CMD}" github whoami --x y <<< 'in'
    [ "${status}" -eq 4 ]
    [ "${output}" = "github whoami --x y|in" ]
}

@test "the stub's default prompt answers echo the records and count the prompt (#252)" {
    run "${ORCHESTRATOR_CMD}" prompt issue-launch < <(printf 'repo-full=o/r\0item=7\0')
    [ "${status}" -eq 0 ]
    [ "${output}" = $'tool stub: prompt issue-launch\nrepo-full=o/r\nitem=7' ]
    run "${ORCHESTRATOR_CMD}" prompt check-length --max 3 < <(printf 'abc')
    [ "${status}" -eq 0 ]
    [ "${output}" = "3" ]
    run "${ORCHESTRATOR_CMD}" prompt check-length --max 2 < <(printf 'abc')
    [ "${status}" -eq 3 ]
    [ "${output}" = "3" ]
}

@test "the stub's default podman text answers match the given patterns in any case (#252)" {
    run "${ORCHESTRATOR_CMD}" podman background-stall --ctype C --collate C --pattern 'continue AUTOMATICALLY' \
        <<< "I'll continue automatically."
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" podman diagnostic-refusal --ctype C --collate C --pattern 'is denied' <<< "done"
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" podman tool-denied-quit --ctype C --collate C --mention denied --give-up 'cannot continue' \
        --workaround pushed --negated 'nothing was pushed' <<< "Bash is denied, so I cannot continue. Nothing was pushed."
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" podman review-result-marker --ctype C --collate C --clean-marker 'REVIEW RESULT: CLEAN' \
        --findings-marker 'REVIEW RESULT: FINDINGS' <<< $'done\n  review result: clean \nREVIEW RESULT: FINDINGS'
    [ "${status}" -eq 0 ]
    [ "${output}" = FINDINGS ]
    run "${ORCHESTRATOR_CMD}" podman clean-review --ctype C --collate C --clean-marker 'REVIEW RESULT: CLEAN' \
        --findings-marker 'REVIEW RESULT: FINDINGS' --clean 'no findings' --findings 'fixed' --negated 'nothing was fixed' \
        <<< "No findings; nothing was fixed."
    [ "${status}" -eq 0 ]
}

@test "the stub's default podman reads run the podman commands bash ran before the tool (#252)" {
    make_stub podman 'printf "%s\n" "$*" >> "${TEST_TMP}/podman_args"
        case "$*" in
            "inspect --format {{range .Config.Env}}{{println .}}{{end}} img") printf "PATH=/bin\nIMAGE_SHA_DEVELOPMENT_AGENT=abc\n" ;;
            "inspect c") printf "[{}]\n" ;;
            "inspect --format {{.State.Running}} c") printf "true\n" ;;
            "container exists c") exit 0 ;;
            *) exit 1 ;;
        esac'
    run "${ORCHESTRATOR_CMD}" podman image-sha --image img < /dev/null
    [ "${status}" -eq 0 ]
    [ "${output}" = abc ]
    run "${ORCHESTRATOR_CMD}" podman container-exists --name c < /dev/null
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" podman container-running --name c < /dev/null
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" podman has-container --name c < /dev/null
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" podman image-exists --image img < /dev/null
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" podman container-exists --name other < /dev/null
    [ "${status}" -eq 1 ]
    [ "$(sed -n 5p "${TEST_TMP}/podman_args")" = "image exists img" ]
}

@test "the stub's default pull and secret creation run podman pull and podman secret create as bash did, exit 0 or 1 (#252)" {
    make_stub podman 'printf "%s\n" "$*" >> "${TEST_TMP}/podman_args"
        if [ "$1 $2" = "secret create" ]; then cat >> "${TEST_TMP}/podman_stdin"; fi
        printf "podman stdout\n"
        printf "podman stderr\n" >&2
        if [ -f "${TEST_TMP}/podman_status" ]; then exit "$(cat "${TEST_TMP}/podman_status")"; fi
        exit 0'
    run --separate-stderr "${ORCHESTRATOR_CMD}" podman pull-image --image "an image" < /dev/null
    [ "${status}" -eq 0 ]
    [ "${output}" = "podman stdout" ]
    [ "${stderr}" = "podman stderr" ]
    printf 'not-a-real\tsecret\nsecond line' > "${TEST_TMP}/secret"
    run --separate-stderr "${ORCHESTRATOR_CMD}" podman create-secret --name "a name" < "${TEST_TMP}/secret"
    [ "${status}" -eq 0 ]
    [ "${output}" = "podman stdout" ]
    [ "${stderr}" = "podman stderr" ]
    [ "$(cat "${TEST_TMP}/podman_stdin")" = "$(cat "${TEST_TMP}/secret")" ]
    printf '125' > "${TEST_TMP}/podman_status"
    run "${ORCHESTRATOR_CMD}" podman pull-image --image img < /dev/null
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" podman create-secret --name n < "${TEST_TMP}/secret"
    [ "${status}" -eq 1 ]
    [ "$(cat "${TEST_TMP}/podman_args")" = "pull an image
secret create a name -
pull img
secret create n -" ]
    # The shell no longer passes --dry-run: the stub takes it, or any other argument, for a usage error
    run "${ORCHESTRATOR_CMD}" podman pull-image --image img --dry-run < /dev/null
    [ "${status}" -eq 2 ]
    run "${ORCHESTRATOR_CMD}" podman create-secret --name n --dry-run < /dev/null
    [ "${status}" -eq 2 ]
    run "${ORCHESTRATOR_CMD}" podman create-secret --image n < /dev/null
    [ "${status}" -eq 2 ]
    [ "$(wc -l < "${TEST_TMP}/podman_args")" -eq 4 ]
}

@test "the stub's default git writes run the git commands lib/git ran in bash, with git's output and status (#252)" {
    make_stub git 'printf "%s\n" "$*" >> "${TEST_TMP}/git_args"
        case "$*" in
            *"config --local --name-only --list") printf "user.name\nurl.a.insteadof\nURL.B.PushInsteadOf\n"; exit 0 ;;
            *" config user.email") [ -f "${TEST_TMP}/no_email" ] && exit 1; exit 0 ;;
        esac
        printf "git stdout\n"
        printf "git stderr\n" >&2
        if [ -f "${TEST_TMP}/git_status" ]; then exit "$(cat "${TEST_TMP}/git_status")"; fi
        exit 0'
    mkdir -p "${TEST_TMP}/r/.git"
    local r="${TEST_TMP}/r"
    run --separate-stderr "${ORCHESTRATOR_CMD}" git reset-origin-remote --repo "${r}" --url git@github.com:o/r.git
    [ "${status}" -eq 0 ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" git fetch-prune --repo "${r}"
    [ "${status}" -eq 0 ]
    [ "${output}" = "git stdout" ]
    [ "${stderr}" = "git stderr" ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" git fetch-prune --repo "${r}" --hide-errors
    [ "${output}" = "git stdout" ]
    [ -z "${stderr}" ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" git checkout-branch --repo "${r}" --branch "feat/1 x" --force --hide-errors
    [ "${status}" -eq 0 ]
    [ -z "${stderr}" ]
    "${ORCHESTRATOR_CMD}" git checkout-branch --repo "${r}" --branch main 2> /dev/null > /dev/null
    "${ORCHESTRATOR_CMD}" git rebase-onto --repo "${r}" --upstream origin/main 2> /dev/null > /dev/null
    : > "${TEST_TMP}/no_email"
    run --separate-stderr "${ORCHESTRATOR_CMD}" git stash-push --repo "${r}" --message "a message"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    [ "${stderr}" = "git stderr" ]
    rm "${TEST_TMP}/no_email"
    "${ORCHESTRATOR_CMD}" git stash-push --repo "${r}" --message m > /dev/null 2>&1
    run --separate-stderr "${ORCHESTRATOR_CMD}" git stash-drop --repo "${r}" --ref 'stash@{1}'
    [ -z "${output}" ]
    [ -z "${stderr}" ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" git clone --repo "${TEST_TMP}/new/parent/clone" --url u
    [ "${status}" -eq 0 ]
    [ -d "${TEST_TMP}/new/parent" ]
    "${ORCHESTRATOR_CMD}" git pull-ff-only --repo "${r}" > /dev/null 2>&1
    run --separate-stderr "${ORCHESTRATOR_CMD}" git checkout-detached --repo "${r}" --commit abc
    [ "${output}" = "git stdout" ]
    [ -z "${stderr}" ]
    printf '128' > "${TEST_TMP}/git_status"
    run "${ORCHESTRATOR_CMD}" git checkout-branch --repo "${r}" --branch main
    [ "${status}" -eq 128 ]
    run "${ORCHESTRATOR_CMD}" git reset-origin-remote --repo "${r}" --url u
    [ "${status}" -eq 0 ]
    run "${ORCHESTRATOR_CMD}" git rebase-onto --repo "${r}" --upstream origin/main --abort-on-failure
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" git checkout-tracking-branch --repo "${r}" --branch b --fallback main
    [ "${status}" -eq 1 ]
    printf 'not a directory\n' > "${TEST_TMP}/afile"
    run --separate-stderr "${ORCHESTRATOR_CMD}" git clone --repo "${TEST_TMP}/afile/clone" --url u
    [ "${status}" -eq 3 ]
    [[ "${stderr}" == "mkdir: "* ]]
    [ "$(cat "${TEST_TMP}/git_args")" = "-C ${r} config --local --name-only --list
-C ${r} config --local --unset-all url.a.insteadof
-C ${r} config --local --unset-all URL.B.PushInsteadOf
-C ${r} config --unset-all remote.origin.url
-C ${r} config remote.origin.url git@github.com:o/r.git
-C ${r} config --unset-all remote.origin.pushurl
-C ${r} fetch --prune origin
-C ${r} fetch --prune origin
-C ${r} checkout -f feat/1 x
-C ${r} checkout main
-C ${r} rebase origin/main
-C ${r} config user.email
-C ${r} -c user.name=orchestrator -c user.email=orchestrator@localhost stash push --include-untracked -m a message
-C ${r} config user.email
-C ${r} stash push --include-untracked -m m
-C ${r} stash drop -q stash@{1}
clone u ${TEST_TMP}/new/parent/clone
-C ${r} pull --ff-only
-C ${r} checkout -q --detach abc
-C ${r} checkout main
-C ${r} config --local --name-only --list
-C ${r} config --local --unset-all url.a.insteadof
-C ${r} config --local --unset-all URL.B.PushInsteadOf
-C ${r} config --unset-all remote.origin.url
-C ${r} config remote.origin.url u
-C ${r} config --unset-all remote.origin.pushurl
-C ${r} rebase origin/main
-C ${r} rebase --abort
-C ${r} checkout -B b --track origin/b
-C ${r} checkout -f main" ]
    # The shell no longer passes --dry-run: the stub takes it, a missing or repeated option or any other argument for
    # a usage error, and an empty --repo for a refusal, running no git
    run "${ORCHESTRATOR_CMD}" git fetch-prune --repo "${r}" --dry-run
    [ "${status}" -eq 2 ]
    run "${ORCHESTRATOR_CMD}" git checkout-branch --repo "${r}"
    [ "${status}" -eq 2 ]
    run "${ORCHESTRATOR_CMD}" git stash-drop --repo "${r}" --ref a --ref b
    [ "${status}" -eq 2 ]
    run "${ORCHESTRATOR_CMD}" git checkout-detached --repo "${r}" --branch b
    [ "${status}" -eq 2 ]
    run "${ORCHESTRATOR_CMD}" git clone --repo "" --url u
    [ "${status}" -eq 3 ]
    [ "$(wc -l < "${TEST_TMP}/git_args")" -eq 30 ]
}

@test "the stub's default state reads read the item's file under --session-dir as bash did (#252)" {
    local dir="${TEST_TMP}/session"
    mkdir -p "${dir}"
    printf '3\n' > "${dir}/PullRequest_7.infra-failures"
    printf 'x3\n' > "${dir}/Issue_7.infra-failures"
    printf '2\n' > "${dir}/PullRequest_7.env-unblocks"
    printf '5 2\n' > "${dir}/PullRequest_7.invocations"
    printf '4\n' > "${dir}/PullRequest_8.invocations"
    printf '4 junk\n' > "${dir}/Issue_8.invocations"
    : > "${dir}/Issue_9.plan-block"
    run "${ORCHESTRATOR_CMD}" state infra-failures --session-dir "${dir}" --type PullRequest --id 7 --ctype C --collate C
    [ "${status}" -eq 0 ]
    [ "${output}" = 3 ]
    run "${ORCHESTRATOR_CMD}" state infra-failures --session-dir "${dir}" --type Issue --id 7 --ctype C --collate C
    [ "${output}" = 0 ]
    run "${ORCHESTRATOR_CMD}" state env-unblock-attempts --session-dir "${dir}" --id 7 --ctype C --collate C
    [ "${output}" = 2 ]
    run "${ORCHESTRATOR_CMD}" state env-unblock-attempts --session-dir "${dir}" --id 8 --ctype C --collate C
    [ "${output}" = 0 ]
    run "${ORCHESTRATOR_CMD}" state invocations --session-dir "${dir}" --type PullRequest --id 7 --ctype C --collate C
    [ "${output}" = "5 2" ]
    run "${ORCHESTRATOR_CMD}" state invocations --session-dir "${dir}" --type PullRequest --id 8 --ctype C --collate C
    [ "${output}" = "0 0" ]
    run "${ORCHESTRATOR_CMD}" state invocations --session-dir "${dir}" --type Issue --id 8 --ctype C --collate C
    [ "${output}" = "4 0" ]
    run "${ORCHESTRATOR_CMD}" state invocations --session-dir "${dir}" --type Issue --id 9 --ctype C --collate C
    [ "${status}" -eq 0 ]
    [ "${output}" = "0 0" ]
    run "${ORCHESTRATOR_CMD}" state marker --session-dir "${dir}" --type Issue --id 9 --kind plan-block
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" state marker --session-dir "${dir}" --type Issue --id 9 --kind blocked-replan
    [ "${status}" -eq 1 ]
}

@test "the stub's default rate-limit, pull-duration, last-diagnostic and pre-check reads read the files as bash did (#252)" {
    local state="${TEST_TMP}/state" session="${TEST_TMP}/state/owner/repo"
    mkdir -p "${session}" "${state}/other" "${state}/stale" "${state}/junk"
    printf '99999999999\n' > "${state}/owner/rate-limit"
    printf '1\n' > "${state}/stale/rate-limit"
    printf 'soon\n' > "${state}/junk/rate-limit"
    printf '30\n10\nx\n20\n' > "${state}/owner/pull-durations"
    printf 'diagnostic\n\n' > "${session}/PullRequest_7.last-diagnostic"
    printf 'abc\nfail\n' > "${session}/PullRequest_7.precheck"
    printf 'abc\nbroken\n' > "${session}/main.precheck"
    run "${ORCHESTRATOR_CMD}" state rate-limit --state-dir "${state}" --owner owner --ctype C --collate C
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" state rate-limit --state-dir "${state}" --owner other --ctype C --collate C
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state rate-limit --state-dir "${state}" --owner stale --ctype C --collate C
    [ "${status}" -eq 4 ]
    run "${ORCHESTRATOR_CMD}" state rate-limit --state-dir "${state}" --owner junk --ctype C --collate C
    [ "${status}" -eq 4 ]
    # The stub removes nothing: lib/state has the stale file removed
    [ -f "${state}/stale/rate-limit" ]
    run "${ORCHESTRATOR_CMD}" state pull-duration-baseline --state-dir "${state}" --owner owner --min-samples 3
    [ "${status}" -eq 0 ]
    [ "${output}" = 20 ]
    run "${ORCHESTRATOR_CMD}" state pull-duration-baseline --state-dir "${state}" --owner owner --min-samples 4
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" state pull-duration-baseline --state-dir "${state}" --owner other --min-samples 1
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state pull-duration-baseline --state-dir "${state}" --owner owner --min-samples x
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state last-diagnostic --session-dir "${session}" --type PullRequest --id 7
    [ "${status}" -eq 0 ]
    [ "${output}" = diagnostic ]
    run "${ORCHESTRATOR_CMD}" state last-diagnostic --session-dir "${session}" --type Issue --id 7
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" state precheck-result --session-dir "${session}" --key PullRequest_7 --sha abc
    [ "${status}" -eq 0 ]
    [ "${output}" = fail ]
    run "${ORCHESTRATOR_CMD}" state precheck-result --session-dir "${session}" --key PullRequest_7 --sha def
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state precheck-result --session-dir "${session}" --key main --sha abc
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state precheck-result --session-dir "${session}" --key Issue_1 --sha abc
    [ "${status}" -eq 1 ]
}

@test "the stub's default session-denials summary and digest-due reads answer as bash did (#252)" {
    local state="${TEST_TMP}/state"
    local -a o
    mkdir -p "${state}/owner" "${state}/sent" "${state}/old" "${state}/junk"
    printf 'ts\towner/a\tIssue\t1\t2\t1\t0\tgit,gh\nnot a line\n' > "${state}/owner/session-denials.2026-11-27"
    mkdir "${state}/owner/session-denials.2026-11-26"
    printf '2026-11-25\n' > "${state}/owner/last-digest-sent"
    printf '2026-11-28\n' > "${state}/sent/last-digest-sent"
    printf '2026-01-01\n' > "${state}/old/last-digest-sent"
    printf 'soon\n' > "${state}/junk/last-digest-sent"
    run "${ORCHESTRATOR_CMD}" state session-denials-summary --file "${state}/owner/session-denials.2026-11-27"
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"sessions":1,"denials":2,"stalled":1,"quits":0,"repos":[{"repo":"owner/a","sessions":1,"denials":2,"stalled":1}],"top_commands":[{"name":"gh","count":1},{"name":"git","count":1}]}' ]
    run "${ORCHESTRATOR_CMD}" state session-denials-summary --file "${state}/owner/session-denials.2026-11-26"
    [ "${status}" -eq 0 ]
    [ "${output}" = null ]
    run "${ORCHESTRATOR_CMD}" state session-denials-summary --file "${state}/owner/no-such-file"
    [ "${status}" -eq 0 ]
    [ "${output}" = null ]
    o=(--today 2026-11-28 --retention-days 30 --ctype C --collate C)
    run "${ORCHESTRATOR_CMD}" state digest-due --state-dir "${state}" --owner owner "${o[@]}"
    [ "${status}" -eq 0 ]
    [ "${output}" = 2026-11-25 ]
    run "${ORCHESTRATOR_CMD}" state digest-due --state-dir "${state}" --owner sent "${o[@]}"
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
    run "${ORCHESTRATOR_CMD}" state digest-due --state-dir "${state}" --owner old "${o[@]}"
    [ "${status}" -eq 0 ]
    [ "${output}" = $'2026-10-29\ncatch-up 2026-01-01' ]
    run "${ORCHESTRATOR_CMD}" state digest-due --state-dir "${state}" --owner junk "${o[@]}"
    [ "${status}" -eq 0 ]
    [ "${output}" = 2026-11-27 ]
    run --separate-stderr "${ORCHESTRATOR_CMD}" state digest-due --state-dir "${state}" --owner none --today 2026-13-45 --retention-days 30
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
}

@test "the stub's default project cache read reads project-cache.json as bash did and answers as the tool does (#252)" {
    local session="${TEST_TMP}/session"
    local -a o=(--repo owner/repo --cache-version 2 --ttl 3600)
    mkdir -p "${session}"
    run "${ORCHESTRATOR_CMD}" state project-cache --session-dir "${session}" "${o[@]}" --now 1700000100
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    jq -n '{repo: "owner/repo", project_id: "PVT\\x\ny", status_field_id: "SF",
        option_ids: {"Planning": "o1", "": "skipped", "In Progress": "o\t2"}, cache_version: "2", cached_at: 1700000000}' \
        > "${session}/project-cache.json"
    "${ORCHESTRATOR_CMD}" state project-cache --session-dir "${session}" "${o[@]}" --now 1700003600 > "${TEST_TMP}/out"
    # An empty name's line starts with a tab, which read drops, so its id is read as the name
    cmp "${TEST_TMP}/out" <(printf '%s\n' '' 'PVT\\x\ny' SF Planning o1 skipped '' 'In Progress' $'o\t2')
    run "${ORCHESTRATOR_CMD}" state project-cache --session-dir "${session}" "${o[@]}" --now 1700003601
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state project-cache --session-dir "${session}" --repo owner/other --cache-version 2 \
        --ttl 3600 --now 1700000100
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state project-cache --session-dir "${session}" --repo owner/repo --cache-version 1 \
        --ttl 3600 --now 1700000100
    [ "${status}" -eq 1 ]
    jq -n '{repo: "owner/repo", project_id: "PVT", status_field_id: "", cache_version: "2", cached_at: 1700000000}' \
        > "${session}/project-cache.json"
    run "${ORCHESTRATOR_CMD}" state project-cache --session-dir "${session}" "${o[@]}" --now 1700000100
    [ "${status}" -eq 1 ]
}

@test "the stub's default state writes make the changes bash made, failing where bash's step failed (#252)" {
    local s="${TEST_TMP}/state/owner/repo" d="${TEST_TMP}/state"
    "${ORCHESTRATOR_CMD}" state save-infra-failures --session-dir "${s}" --type PullRequest --id 7 --count 2 < /dev/null
    "${ORCHESTRATOR_CMD}" state save-invocations --session-dir "${s}" --type Issue --id 9 --total 6 --idle 1 < /dev/null
    "${ORCHESTRATOR_CMD}" state save-env-unblock-attempts --session-dir "${s}" --id 7 --total 3 < /dev/null
    "${ORCHESTRATOR_CMD}" state save-rate-limit --state-dir "${d}" --owner owner --reset 1764000000 < /dev/null
    "${ORCHESTRATOR_CMD}" state mark --session-dir "${s}" --type Issue --id 9 --kind plan-block < /dev/null
    "${ORCHESTRATOR_CMD}" state save-digest-marker --state-dir "${d}" --owner owner --day 2026-11-29 < /dev/null
    [ "$(cat "${s}/PullRequest_7.infra-failures")" = 2 ]
    [ "$(cat "${s}/Issue_9.invocations")" = "6 1" ]
    [ "$(cat "${s}/PullRequest_7.env-unblocks")" = 3 ]
    [ "$(cat "${d}/owner/rate-limit")" = 1764000000 ]
    [ -f "${s}/Issue_9.plan-block" ]
    [ "$(cat "${d}/owner/last-digest-sent")" = 2026-11-29 ]
    [ ! -e "${d}/owner/last-digest-sent.tmp" ]
    "${ORCHESTRATOR_CMD}" state clear --session-dir "${s}" --type Issue --id 9 --kind plan-block < /dev/null
    "${ORCHESTRATOR_CMD}" state clear-rate-limit --state-dir "${d}" --owner owner < /dev/null
    [ ! -e "${s}/Issue_9.plan-block" ]
    [ ! -e "${d}/owner/rate-limit" ]
    # An empty type or id stays empty in the path, as bash built it
    "${ORCHESTRATOR_CMD}" state mark --session-dir "${s}" --type "" --id "" --kind background-stall < /dev/null
    [ -f "${s}/_.background-stall" ]
    # Each fails where bash's step failed
    mkdir "${s}/Issue_9.blocked" "${s}/PullRequest_7.invocations"
    run "${ORCHESTRATOR_CMD}" state clear --session-dir "${s}" --type Issue --id 9 --kind blocked < /dev/null
    [ "${status}" -eq 1 ]
    run "${ORCHESTRATOR_CMD}" state save-invocations --session-dir "${s}" --type PullRequest --id 7 --total 1 --idle 0 \
        < /dev/null
    [ "${status}" -eq 1 ]
    : > "${TEST_TMP}/file"
    run "${ORCHESTRATOR_CMD}" state mark --session-dir "${TEST_TMP}/file/x" --type Issue --id 9 --kind plan-block \
        < /dev/null
    [ "${status}" -eq 1 ]
}

@test "the stub's default prune removes the owner's session-denials files dated before the cutoff, as bash did (#252)" {
    local d="${TEST_TMP}/state"
    mkdir -p "${d}/owner/session-denials.2026-01-01"
    : > "${d}/owner/session-denials.2026-10-01"
    : > "${d}/owner/session-denials.2026-11-01"
    : > "${d}/owner/session-denials.2026-11-27"
    : > "${d}/owner/session-denials.old"
    "${ORCHESTRATOR_CMD}" state prune-session-denials --state-dir "${d}" --owner owner --today 2026-11-28 \
        --retention-days 27 < /dev/null
    [ "$(cd "${d}/owner" && printf '%s\n' session-denials.*)" = "session-denials.2026-01-01
session-denials.2026-11-01
session-denials.2026-11-27
session-denials.old" ]
    run "${ORCHESTRATOR_CMD}" state prune-session-denials --state-dir "${d}" --owner owner --today never \
        --retention-days 27 < /dev/null
    [ "${status}" -eq 1 ]
}

@test "the stub's default project cache write writes jq -n's object from either stdin format (#252)" {
    local s="${TEST_TMP}/new/session"
    printf 'Planning\topt1\nIn Progress\to\\2\n' | "${ORCHESTRATOR_CMD}" state save-project-cache --session-dir "${s}" \
        --repo owner/repo --project-id PVT --status-field-id SF --cache-version 2 --cached-at 1700000000
    [ "$(jq -c . "${s}/project-cache.json")" = '{"repo":"owner/repo","project_id":"PVT","status_field_id":"SF","option_ids":{"Planning":"opt1","In Progress":"o\\2"},"cache_version":"2","cached_at":1700000000}' ]
    printf '\nIn\\nProgress\no\\t2\na\\\\b\n\n' | "${ORCHESTRATOR_CMD}" state save-project-cache --session-dir "${s}" \
        --repo owner/repo --project-id PVT --status-field-id SF --cache-version 2 --cached-at 1700000000
    [ "$(jq -c .option_ids "${s}/project-cache.json")" = '{"In\nProgress":"o\t2","a\\b":""}' ]
    "${ORCHESTRATOR_CMD}" state save-project-cache --session-dir "${s}" --repo owner/repo --project-id PVT \
        --status-field-id SF --cache-version 2 --cached-at 1700000000 < /dev/null
    [ "$(jq -c .option_ids "${s}/project-cache.json")" = '{}' ]
    [ "$(head -n 2 "${s}/project-cache.json")" = $'{\n  "repo": "owner/repo",' ]
}
