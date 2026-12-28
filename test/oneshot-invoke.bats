#!/usr/bin/env bats
# shellcheck disable=SC2329  # functions in @test bodies are invoked indirectly via 'run'
# shellcheck disable=SC2030,SC2031  # bats test bodies run in subshells; variable modifications are intentionally scoped
# shellcheck disable=SC2034  # variables set in test bodies are used inside run() subshells where shellcheck cannot trace them

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# --- cleanup_claude_invocation_tmpfiles (#1133 review, Copilot) ----------------

@test "cleanup_claude_invocation_tmpfiles is safe to call twice in a row" {
    # Mirrors the real EXIT-trap backstop calling it again after the explicit call on every
    # normal path already cleared these globals to empty - must not error the second time.
    local tmpfile scratch
    tmpfile=$(mktemp)
    scratch=$(mktemp -d)
    CLAUDE_MD_TMPFILE="${tmpfile}"
    CLAUDE_SCRATCH_TMPDIR="${scratch}"

    cleanup_claude_invocation_tmpfiles
    [ -z "${CLAUDE_MD_TMPFILE}" ]
    [ -z "${CLAUDE_SCRATCH_TMPDIR}" ]
    [ ! -e "${tmpfile}" ]
    [ ! -e "${scratch}" ]

    run cleanup_claude_invocation_tmpfiles
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
}

# --- pre-flight/infra container failure (#1133) --------------------------------

@test "PREFLIGHT_GITHUB_SSH_AUTH_TEXT matches the agent entrypoint's SSH-auth pre-flight message (#1846)" {
    [ -n "${PREFLIGHT_GITHUB_SSH_AUTH_TEXT}" ]
    grep -qF -- "die \"${PREFLIGHT_GITHUB_SSH_AUTH_TEXT}" "${BATS_TEST_DIRNAME}/../containers/agent/entrypoint.sh"
}

# --- lib/globals settings ------------------------------------------------------

@test "CLAUDE_CODE_AUTO_COMPACT_WINDOW defaults to 160000 and falls back to it for an invalid value (#1866)" {
    run bash -c 'BASEDIR="$1"; unset CLAUDE_CODE_AUTO_COMPACT_WINDOW; source "$1/lib/globals"; printf "%s" "${CLAUDE_CODE_AUTO_COMPACT_WINDOW}"' _ "${REPO_ROOT}"
    [ "${output}" = "160000" ]
    run bash -c 'BASEDIR="$1"; CLAUDE_CODE_AUTO_COMPACT_WINDOW=abc; source "$1/lib/globals"; printf "%s" "${CLAUDE_CODE_AUTO_COMPACT_WINDOW}"' _ "${REPO_ROOT}"
    [ "${output}" = "160000" ]
    run bash -c 'BASEDIR="$1"; CLAUDE_CODE_AUTO_COMPACT_WINDOW=0; source "$1/lib/globals"; printf "%s" "${CLAUDE_CODE_AUTO_COMPACT_WINDOW}"' _ "${REPO_ROOT}"
    [ "${output}" = "160000" ]
}

@test "CODEGRAPH_INIT_TIMEOUT_SECS defaults to 900 and falls back to it for an invalid value" {
    run bash -c 'BASEDIR="$1"; unset CODEGRAPH_INIT_TIMEOUT_SECS; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "900" ]
    run bash -c 'BASEDIR="$1"; CODEGRAPH_INIT_TIMEOUT_SECS=abc; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "900" ]
    run bash -c 'BASEDIR="$1"; CODEGRAPH_INIT_TIMEOUT_SECS=0; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "900" ]
}

@test "CODEGRAPH_INIT_TIMEOUT_SECS above half of AGENT_TIMEOUT_SECS is clamped to half of it" {
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; CODEGRAPH_INIT_TIMEOUT_SECS=3600; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "300" ]
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; CODEGRAPH_INIT_TIMEOUT_SECS=600; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "300" ]
    # just below the agent timeout: 599s plus the entrypoint's 10s --kill-after would outlive it
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; CODEGRAPH_INIT_TIMEOUT_SECS=599; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "300" ]
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; CODEGRAPH_INIT_TIMEOUT_SECS=301; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "300" ]
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; unset CODEGRAPH_INIT_TIMEOUT_SECS; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "300" ]
}

@test "CODEGRAPH_INIT_TIMEOUT_SECS at or below half of AGENT_TIMEOUT_SECS is kept" {
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; CODEGRAPH_INIT_TIMEOUT_SECS=300; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "300" ]
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=10; CODEGRAPH_INIT_TIMEOUT_SECS=299; source "$1/lib/globals"; printf "%s" "${CODEGRAPH_INIT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "299" ]
}

@test "CODEGRAPH_INIT_TIMEOUT_SECS clamped at the smallest AGENT_TIMEOUT_SECS still leaves room for the kill-after grace" {
    run bash -c 'BASEDIR="$1"; AGENT_TIMEOUT_MINUTES=1; CODEGRAPH_INIT_TIMEOUT_SECS=59; source "$1/lib/globals"; printf "%s %s" "${CODEGRAPH_INIT_TIMEOUT_SECS}" "${AGENT_TIMEOUT_SECS}"' _ "${REPO_ROOT}"
    [ "${output}" = "30 60" ]
    local init_secs agent_secs
    read -r init_secs agent_secs <<< "${output}"
    # the entrypoint's timeout adds a 10s --kill-after grace before it kills a hung init
    (( init_secs + 10 < agent_secs ))
}
