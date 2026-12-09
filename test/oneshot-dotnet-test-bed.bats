#!/usr/bin/env bats
# shellcheck disable=SC2016  # the bash -c bodies are expanded by the inner shell, not here

# The .NET test bed (#2164): for an owner in ORCHESTRATOR_DOTNET_TESTBED_OWNERS, apply_dotnet_test_bed_defaults sets
# each switch in ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS, except one the environment set, and leaves any other owner on
# the lib/globals defaults. The real list is empty once every switch is on by default (slice 66 of ~70), so these
# tests set a fixture list, the write areas in dry run as the test bed last ran them, after sourcing oneshot.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Prints NAME=value for the switches the tests look at, after apply_dotnet_test_bed_defaults OWNER, in a fresh shell
# that sources oneshot with the given extra environment.
switches_after() {
    local owner="$1"
    shift
    env -u ORCHESTRATOR_DOTNET_SELF_INSTALL -u ORCHESTRATOR_DOTNET_GIT_WRITES -u ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_GIT_PUSH_DRY_RUN -u ORCHESTRATOR_DOTNET_GIT_CLEAN_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_PODMAN_WRITES -u ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_PODMAN_REMOVE_DRY_RUN -u ORCHESTRATOR_DOTNET_PODMAN_RUN_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_TESTBED_OWNERS "$@" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"
            ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS=(ORCHESTRATOR_DOTNET_GIT_WRITES=1 ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=1
                ORCHESTRATOR_DOTNET_PODMAN_WRITES=1 ORCHESTRATOR_DOTNET_PODMAN_WRITES_DRY_RUN=1)
            apply_dotnet_test_bed_defaults "'"${owner}"'" >/dev/null 2>&1
            for n in SELF_INSTALL GIT_WRITES GIT_WRITES_DRY_RUN GIT_PUSH_DRY_RUN GIT_CLEAN_DRY_RUN \
                PODMAN_WRITES PODMAN_WRITES_DRY_RUN PODMAN_REMOVE_DRY_RUN PODMAN_RUN_DRY_RUN; do
                v="ORCHESTRATOR_DOTNET_${n}"
                printf "%s=%s " "${n}" "${!v}"
            done'
}

@test "a test-bed owner gets every listed switch (#2164)" {
    run switches_after funfair-tech
    [ "${status}" -eq 0 ]
    [ "${output}" = "SELF_INSTALL=1 GIT_WRITES=1 GIT_WRITES_DRY_RUN=1 GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 PODMAN_WRITES=1 PODMAN_WRITES_DRY_RUN=1 PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 " ]
}

@test "any other owner keeps the lib/globals defaults (#2164)" {
    run switches_after credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "SELF_INSTALL=1 GIT_WRITES=0 GIT_WRITES_DRY_RUN=0 GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 PODMAN_WRITES=0 PODMAN_WRITES_DRY_RUN=0 PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 " ]
}

@test "no owner keeps the lib/globals defaults (#2164)" {
    run switches_after ""
    [ "${status}" -eq 0 ]
    [ "${output}" = "SELF_INSTALL=1 GIT_WRITES=0 GIT_WRITES_DRY_RUN=0 GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 PODMAN_WRITES=0 PODMAN_WRITES_DRY_RUN=0 PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 " ]
}

@test "a switch the environment sets to 0 stays 0 for a test-bed owner (#2164)" {
    run switches_after funfair-tech ORCHESTRATOR_DOTNET_PODMAN_WRITES=0 ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN=0
    [ "${status}" -eq 0 ]
    [ "${output}" = "SELF_INSTALL=1 GIT_WRITES=1 GIT_WRITES_DRY_RUN=0 GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 PODMAN_WRITES=0 PODMAN_WRITES_DRY_RUN=1 PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 " ]
}

@test "a switch the environment sets to 1 stays 1 for any other owner (#2164)" {
    run switches_after credfeto ORCHESTRATOR_DOTNET_GIT_WRITES=1
    [ "${status}" -eq 0 ]
    [ "${output}" = "SELF_INSTALL=1 GIT_WRITES=1 GIT_WRITES_DRY_RUN=0 GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 PODMAN_WRITES=0 PODMAN_WRITES_DRY_RUN=0 PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 " ]
}

@test "the per-action dry runs that default to 1 stay 1 for a test-bed owner (#2164)" {
    run switches_after funfair-tech
    [ "${status}" -eq 0 ]
    [[ "${output}" == *"GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 "* ]]
    [[ "${output}" == *"PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 "* ]]
}

@test "an empty ORCHESTRATOR_DOTNET_TESTBED_OWNERS turns the test bed off (#2164)" {
    run switches_after funfair-tech ORCHESTRATOR_DOTNET_TESTBED_OWNERS=
    [ "${status}" -eq 0 ]
    [ "${output}" = "SELF_INSTALL=1 GIT_WRITES=0 GIT_WRITES_DRY_RUN=0 GIT_PUSH_DRY_RUN=1 GIT_CLEAN_DRY_RUN=1 PODMAN_WRITES=0 PODMAN_WRITES_DRY_RUN=0 PODMAN_REMOVE_DRY_RUN=1 PODMAN_RUN_DRY_RUN=1 " ]
}

@test "ORCHESTRATOR_DOTNET_TESTBED_OWNERS can name another owner (#2164)" {
    run switches_after acme ORCHESTRATOR_DOTNET_TESTBED_OWNERS="other acme"
    [ "${status}" -eq 0 ]
    [[ "${output}" == "SELF_INSTALL=1 GIT_WRITES=1 GIT_WRITES_DRY_RUN=1 "* ]]
}

@test "every test-bed default names a switch lib/globals declares, and none turns off a dry run that defaults to 1 (#2164)" {
    run bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        for e in "${ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS[@]}"; do
            n="${e%%=*}"; v="${e#*=}"
            grep -q "^${n}=\"\${${n}:-" "'"${REPO_ROOT}"'/lib/globals" || { echo "undeclared ${n}"; exit 1; }
            if grep -q "^${n}=\"\${${n}:-1}\"" "'"${REPO_ROOT}"'/lib/globals" && [ "${v}" != 1 ]; then echo "turns off ${n}"; exit 1; fi
        done'
    [ "${status}" -eq 0 ]
    [ -z "${output}" ]
}

@test "oneshot applies the test-bed defaults right after --owner is parsed, before the self-install (#2164)" {
    local apply_line self_install_line
    apply_line=$(grep -n 'apply_dotnet_test_bed_defaults "${owner_filter}"' "${REPO_ROOT}/oneshot" | cut -d: -f1)
    self_install_line=$(grep -n '^    self_install_orchestrator_cmd$' "${REPO_ROOT}/oneshot" | cut -d: -f1)
    [ -n "${apply_line}" ]
    [ -n "${self_install_line}" ]
    [ "${apply_line}" -lt "${self_install_line}" ]
}

@test "the shipped test-bed list is empty now that every switch is on by default, and an empty list changes nothing (#252)" {
    run bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        printf "%s|" "${#ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS[@]}"
        apply_dotnet_test_bed_defaults funfair-tech
        printf "%s" "${ORCHESTRATOR_DOTNET_GIT_WRITES_DRY_RUN}"'
    [ "${status}" -eq 0 ]
    [ "${output}" = "0|0" ]
}
