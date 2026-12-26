#!/usr/bin/env bats
# shellcheck disable=SC2016  # the bash -c bodies are expanded by the inner shell, not here

# The .NET test bed (#2164): for an owner in ORCHESTRATOR_DOTNET_TESTBED_OWNERS, apply_dotnet_test_bed_defaults sets
# each switch in ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS, except one the environment set, and leaves any other owner on
# the lib/globals defaults. The real list is empty once every switch is on by default (slice 66 of ~70), so these
# tests set a fixture list after sourcing oneshot: no switch is left since slice 96 of ~109 deleted PREDICATES, so a
# stand-in read switch (EXAMPLE, default 0 as PREDICATES was with no tool on the PATH) and a stand-in write switch with
# its dry run (EXAMPLE_WRITES, declared as lib/globals declared the deleted write switches, default 0), the write area
# in dry run as the test bed last ran them.

bats_require_minimum_version 1.5.0

load test_helper
load oneshot_helper

# Prints NAME=value for the switches the tests look at, after apply_dotnet_test_bed_defaults OWNER, in a fresh shell
# that sources oneshot with the given extra environment.
switches_after() {
    local owner="$1"
    shift
    env -u ORCHESTRATOR_DOTNET_EXAMPLE \
        -u ORCHESTRATOR_DOTNET_EXAMPLE_WRITES -u ORCHESTRATOR_DOTNET_EXAMPLE_WRITES_DRY_RUN \
        -u ORCHESTRATOR_DOTNET_TESTBED_OWNERS "$@" \
        bash -c 'source "'"${REPO_ROOT}"'/oneshot"
            ORCHESTRATOR_DOTNET_EXAMPLE="${ORCHESTRATOR_DOTNET_EXAMPLE:-0}"
            ORCHESTRATOR_DOTNET_EXAMPLE_WRITES="${ORCHESTRATOR_DOTNET_EXAMPLE_WRITES:-0}"
            ORCHESTRATOR_DOTNET_EXAMPLE_WRITES_DRY_RUN="${ORCHESTRATOR_DOTNET_EXAMPLE_WRITES_DRY_RUN:-0}"
            ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS=(ORCHESTRATOR_DOTNET_EXAMPLE=1
                ORCHESTRATOR_DOTNET_EXAMPLE_WRITES=1 ORCHESTRATOR_DOTNET_EXAMPLE_WRITES_DRY_RUN=1)
            apply_dotnet_test_bed_defaults "'"${owner}"'" >/dev/null 2>&1
            for n in EXAMPLE \
                EXAMPLE_WRITES EXAMPLE_WRITES_DRY_RUN; do
                v="ORCHESTRATOR_DOTNET_${n}"
                printf "%s=%s " "${n}" "${!v}"
            done'
}

@test "a test-bed owner gets every listed switch (#2164)" {
    run switches_after funfair-tech
    [ "${status}" -eq 0 ]
    [ "${output}" = "EXAMPLE=1 EXAMPLE_WRITES=1 EXAMPLE_WRITES_DRY_RUN=1 " ]
}

@test "any other owner keeps the lib/globals defaults (#2164)" {
    run switches_after credfeto
    [ "${status}" -eq 0 ]
    [ "${output}" = "EXAMPLE=0 EXAMPLE_WRITES=0 EXAMPLE_WRITES_DRY_RUN=0 " ]
}

@test "no owner keeps the lib/globals defaults (#2164)" {
    run switches_after ""
    [ "${status}" -eq 0 ]
    [ "${output}" = "EXAMPLE=0 EXAMPLE_WRITES=0 EXAMPLE_WRITES_DRY_RUN=0 " ]
}

@test "a switch the environment sets to 0 stays 0 for a test-bed owner (#2164)" {
    run switches_after funfair-tech ORCHESTRATOR_DOTNET_EXAMPLE=0 ORCHESTRATOR_DOTNET_EXAMPLE_WRITES_DRY_RUN=0
    [ "${status}" -eq 0 ]
    [ "${output}" = "EXAMPLE=0 EXAMPLE_WRITES=1 EXAMPLE_WRITES_DRY_RUN=0 " ]
}

@test "a switch the environment sets to 1 stays 1 for any other owner (#2164)" {
    run switches_after credfeto ORCHESTRATOR_DOTNET_EXAMPLE_WRITES=1
    [ "${status}" -eq 0 ]
    [ "${output}" = "EXAMPLE=0 EXAMPLE_WRITES=1 EXAMPLE_WRITES_DRY_RUN=0 " ]
}

@test "an empty ORCHESTRATOR_DOTNET_TESTBED_OWNERS turns the test bed off (#2164)" {
    run switches_after funfair-tech ORCHESTRATOR_DOTNET_TESTBED_OWNERS=
    [ "${status}" -eq 0 ]
    [ "${output}" = "EXAMPLE=0 EXAMPLE_WRITES=0 EXAMPLE_WRITES_DRY_RUN=0 " ]
}

@test "ORCHESTRATOR_DOTNET_TESTBED_OWNERS can name another owner (#2164)" {
    run switches_after acme ORCHESTRATOR_DOTNET_TESTBED_OWNERS="other acme"
    [ "${status}" -eq 0 ]
    [[ "${output}" == "EXAMPLE=1 EXAMPLE_WRITES=1 "* ]]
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

@test "the shipped test-bed list holds only RUN, which it turns on for the test bed and no other owner (#252)" {
    run env -u ORCHESTRATOR_DOTNET_TESTBED_OWNERS -u ORCHESTRATOR_DOTNET_RUN bash -c 'source "'"${REPO_ROOT}"'/oneshot"
        printf "%s|" "${ORCHESTRATOR_DOTNET_TESTBED_DEFAULTS[*]}"
        apply_dotnet_test_bed_defaults credfeto
        printf "%s|" "${ORCHESTRATOR_DOTNET_RUN}"
        apply_dotnet_test_bed_defaults funfair-tech > /dev/null 2>&1
        printf "%s|" "${ORCHESTRATOR_DOTNET_RUN}"
        compgen -v ORCHESTRATOR_DOTNET_ | grep -vxE "ORCHESTRATOR_DOTNET_(TESTBED_OWNERS|TESTBED_DEFAULTS|SET_IN_ENV|RUN)" | wc -l'
    [ "${status}" -eq 0 ]
    [ "${output}" = "ORCHESTRATOR_DOTNET_RUN=1|0|1|0" ]
}
