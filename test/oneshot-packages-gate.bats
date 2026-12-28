#!/usr/bin/env bats

# The registry gate's settings (#1965): while GitHub Packages has a serious incident, oneshot skips pull requests in
# container repositories of the GITHUB_REGISTRY_OWNERS owners. Since slice 127 of 128 of #252 the gate itself is the
# tool's run work-prepare step, tested in C# (WorkPrepareTests); main hands it these settings.

load test_helper
load oneshot_helper

@test "GITHUB_REGISTRY_OWNERS and GITHUB_REGISTRY_COMPONENTS default to credfeto and Packages" {
    [ "${GITHUB_REGISTRY_OWNERS[*]}" = "credfeto" ]
    [ "${GITHUB_REGISTRY_COMPONENTS[*]}" = "Packages" ]
}
