#!/usr/bin/env bats
# shellcheck disable=SC2154  # stderr is set by run --separate-stderr
#
# mcp_call, cfwf's client of the workflow MCP server (#1995), against cfwf_mcp_stub's stand-in for
# the server: the handshake, JSON and event-stream replies, how each failure exits, the retry, and
# that the token is only ever on curl's stdin.

bats_require_minimum_version 1.5.0

load test_helper
load cfwf_helper
load cfwf_mcp_stub

# Runs mcp_call with the arguments given, in a script that sources cfwf and installs its EXIT trap
# as main does, with every temporary file cfwf makes in MCP_PRIVATE_DIR.
run_mcp_call() {
    export MCP_PRIVATE_DIR="${TEST_TMP}/private"
    export CFWF_UNDER_TEST="${SCRIPT}"
    mkdir -p "${MCP_PRIVATE_DIR}"
    local driver="${TEST_TMP}/mcp-call"
    if [ ! -f "${driver}" ]; then
        cat > "${driver}" << 'DRIVER'
#!/usr/bin/env bash
TMPDIR="${MCP_PRIVATE_DIR}"
export TMPDIR
# shellcheck source=/dev/null
source "${CFWF_UNDER_TEST}"
trap cleanup EXIT
mcp_call "$@"
DRIVER
        chmod +x "${driver}"
    fi
    run --separate-stderr "${driver}" "$@"
}

# Prints the JSON-RPC methods posted to the server, one a line, in order.
posted_methods() {
    jq -r '.method' "${CURL_BODY_LOG}"
}

# Prints the curl config the call numbered $1 (from 1) read from its stdin.
curl_config() {
    awk -v want="$1" '$0 == "---" { n++; next } n + 1 == want' "${CURL_CONFIG_LOG}"
}

# Succeeds when the server was never called.
called_no_server() {
    [ ! -f "${CURL_LOG}" ]
}

@test "mcp_call opens a session, sends the initialized notification, calls the tool and prints its structured content" {
    jq -n '{answer: 42, name: "thing", list: [1, 2]}' > "${MCP_FIXTURES}/tool-echo.json"
    run_mcp_call echo '{"repo":"credfeto/credfeto-orchestrator","pr":7}'
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"answer":42,"name":"thing","list":[1,2]}' ]
    [ -z "${stderr}" ]
    [ "$(posted_methods)" = $'initialize\nnotifications/initialized\ntools/call' ]
    [ "$(mcp_tool_arguments echo)" = '{"repo":"credfeto/credfeto-orchestrator","pr":7}' ]
    [ "$(jq -r 'select(.method == "initialize") | .params.protocolVersion' "${CURL_BODY_LOG}")" = "2025-06-18" ]
    [ "$(jq -r 'select(.method == "tools/call") | .id' "${CURL_BODY_LOG}")" = 2 ]

    # The first request has no session yet; each one after it carries the session and the version.
    local call
    for call in 1 2 3; do
        curl_config "${call}" | grep -qxF 'url = "https://mcp.example.test/mcp"'
        curl_config "${call}" | grep -qxF 'header = "Accept: application/json, text/event-stream"'
        curl_config "${call}" | grep -qxF 'header = "Content-Type: application/json"'
    done
    [ "$(curl_config 1 | grep -c -e 'Mcp-Session-Id' -e 'MCP-Protocol-Version')" -eq 0 ]
    for call in 2 3; do
        curl_config "${call}" | grep -qxF 'header = "Mcp-Session-Id: stub-session-1"'
        curl_config "${call}" | grep -qxF 'header = "MCP-Protocol-Version: 2025-06-18"'
    done

    # Every private file is gone once it has finished.
    [ -z "$(ls -A "${MCP_PRIVATE_DIR}")" ]
}

@test "mcp_call reads a reply sent as a server-sent event stream, skipping a priming event and a notification" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    touch "${MCP_FIXTURES}/sse"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"answer":42}' ]
    [ -z "${stderr}" ]
    curl_config 3 | grep -qxF 'header = "Mcp-Session-Id: stub-session-1"'
}

@test "mcp_call prints a tool's text content when it gives no structured content" {
    printf 'plain answer' > "${MCP_FIXTURES}/tool-echo.text"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "plain answer" ]

    touch "${MCP_FIXTURES}/sse"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "${output}" = "plain answer" ]
}

@test "mcp_call works with a server that gives no session id, sending none" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    touch "${MCP_FIXTURES}/no-session"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"answer":42}' ]
    [ "$(grep -c 'Mcp-Session-Id' "${CURL_CONFIG_LOG}")" -eq 0 ]
    curl_config 3 | grep -qxF 'header = "MCP-Protocol-Version: 2025-06-18"'
}

@test "mcp_call maps a tool error to its exit code by its kind, and by its text when it gives none" {
    local -a cases=(
        "refused|the board is not yours|8"
        "Refused|whatever it says|8"
        "not_found|no such pull request|9"
        "not-found|no such pull request|9"
        "NotFound|no such pull request|9"
        "|pull request a/b#1 was not found|9"
        "|the request was refused by policy|8"
        "|GitHub answered HTTP 502|1"
        "conflict|the pull request was not found|1"
    )
    local case kind text code
    for case in "${cases[@]}"; do
        IFS='|' read -r kind text code <<< "${case}"
        printf '%s' "${text}" > "${MCP_FIXTURES}/tool-echo.error"
        if [ -n "${kind}" ]; then
            printf '%s' "${kind}" > "${MCP_FIXTURES}/tool-echo.kind"
        else
            rm -f "${MCP_FIXTURES}/tool-echo.kind"
        fi
        run_mcp_call echo '{}'
        [ "${status}" -eq "${code}" ] || {
            echo "${case}: ${status}" >&2
            return 1
        }
        [ -z "${output}" ]
        [ "${stderr}" = "cfwf: ${text}" ] || {
            echo "${case}: ${stderr}" >&2
            return 1
        }
    done

    # Only the first line is quoted, with no terminal escape, and an empty message is still named.
    rm -f "${MCP_FIXTURES}/tool-echo.kind"
    printf 'first \033[31mline\nsecond line' > "${MCP_FIXTURES}/tool-echo.error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "cfwf: first [31mline" ]

    printf '' > "${MCP_FIXTURES}/tool-echo.error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "cfwf: the workflow MCP server reported a failure" ]
}

@test "mcp_call maps a JSON-RPC error the same way, a tool the server does not have included" {
    jq -nc '{code: -32000, message: "the label is not yours", data: {kind: "refused"}}' > "${MCP_FIXTURES}/tool-echo.rpc-error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 8 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: the label is not yours" ]

    jq -nc '{code: -32000, message: "issue a/b#3 was not found"}' > "${MCP_FIXTURES}/tool-echo.rpc-error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 9 ]

    touch "${MCP_FIXTURES}/sse"
    run_mcp_call echo '{}'
    [ "${status}" -eq 9 ]

    run_mcp_call missing '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: Unknown tool: missing" ]
}

@test "mcp_call never reads a JSON-RPC protocol error's text as not found or refused (exit 1), only its kind" {
    local code
    for code in -32700 -32601 -32602 -32603 -32100; do
        jq -nc --argjson code "${code}" '{code: $code, message: "Method not found: tools/call refused"}' > "${MCP_FIXTURES}/tool-echo.rpc-error"
        run_mcp_call echo '{}'
        [ "${status}" -eq 1 ]
        [ -z "${output}" ]
        [ "${stderr}" = "cfwf: Method not found: tools/call refused" ]
    done

    jq -nc '{code: -32602, message: "Tool not found: echo", data: {kind: "not-found"}}' > "${MCP_FIXTURES}/tool-echo.rpc-error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 9 ]

    # Just past the protocol range is a server's own error, whose text still decides.
    jq -nc '{code: -32099, message: "pull request not found"}' > "${MCP_FIXTURES}/tool-echo.rpc-error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 9 ]
}

@test "mcp_call fails (exit 1) on an HTTP status other than 200, naming it" {
    printf '401' > "${MCP_FIXTURES}/initialize.http"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: the workflow MCP server answered HTTP 401" ]
    [ "$(wc -l < "${CURL_LOG}")" -eq 1 ]

    rm -f "${MCP_FIXTURES}/initialize.http"
    printf '404' > "${MCP_FIXTURES}/initialized.http"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "cfwf: the workflow MCP server answered HTTP 404" ]

    rm -f "${MCP_FIXTURES}/initialized.http"
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    printf '500' > "${MCP_FIXTURES}/tool-echo.http"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: the workflow MCP server answered HTTP 500" ]

    # The initialized notification may be answered 200 as well as 202.
    rm -f "${MCP_FIXTURES}/tool-echo.http"
    printf '200' > "${MCP_FIXTURES}/initialized.http"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "${output}" = '{"answer":42}' ]
}

@test "mcp_call fails (exit 1) on a reply that is neither JSON nor an event stream, or holds no answer" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    printf 'text/html' > "${MCP_FIXTURES}/tool-echo.content-type"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: the workflow MCP server returned an unexpected reply" ]

    # A JSON reply whose only message answers another request holds no answer.
    rm -f "${MCP_FIXTURES}/tool-echo.content-type"
    printf '{"jsonrpc":"2.0","id":3,"result":{"structuredContent":{"answer":42}}}' > "${MCP_FIXTURES}/tool-echo.raw"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: the workflow MCP server returned an unexpected reply" ]

    # So does an answer whose result is not an object.
    local result
    for result in '"answer"' '[1]' 'null' '42'; do
        printf '{"jsonrpc":"2.0","id":2,"result":%s}' "${result}" > "${MCP_FIXTURES}/tool-echo.raw"
        run_mcp_call echo '{}'
        [ "${status}" -eq 1 ] || {
            echo "${result}: ${status} ${stderr}" >&2
            return 1
        }
        [ -z "${output}" ]
        [ "${stderr}" = "cfwf: the workflow MCP server returned an unexpected reply" ]
    done
}

@test "mcp_call ends with the server's error when initialize is answered with a JSON-RPC error, calling no tool" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    jq -nc '{code: -32602, message: "Unsupported protocol version"}' > "${MCP_FIXTURES}/initialize.rpc-error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: Unsupported protocol version" ]
    [ "$(posted_methods)" = "initialize" ]
}

@test "mcp_call names curl's exit code when a failed curl prints nothing" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    touch "${MCP_FIXTURES}/curl-quiet"
    printf '60\n' > "${MCP_FIXTURES}/curl-fail"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: could not reach the workflow MCP server: curl exited 60" ]
}

@test "mcp_call tries once more when the server cannot be reached, then fails (exit 1) with curl's error" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    local code
    for code in 6 7 28 35 52 56; do
        reset_mcp_logs
        printf '%s\n' "${code}" > "${MCP_FIXTURES}/curl-fail"
        run_mcp_call echo '{}'
        [ "${status}" -eq 0 ] || {
            echo "${code}: ${status} ${stderr}" >&2
            return 1
        }
        [ "${output}" = '{"answer":42}' ]
        [ "$(wc -l < "${CURL_LOG}")" -eq 4 ]
    done

    reset_mcp_logs
    printf '7\n7\n' > "${MCP_FIXTURES}/curl-fail"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: could not reach the workflow MCP server: curl: (7) stub failure" ]
    [ "$(wc -l < "${CURL_LOG}")" -eq 2 ]

    # Any other failure is not tried again.
    reset_mcp_logs
    printf '60\n' > "${MCP_FIXTURES}/curl-fail"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ "${stderr}" = "cfwf: could not reach the workflow MCP server: curl: (60) stub failure" ]
    [ "$(wc -l < "${CURL_LOG}")" -eq 1 ]
    [ -z "$(ls -A "${MCP_PRIVATE_DIR}")" ]
}

@test "mcp_call passes the token on curl's stdin only, never in an argument or the output, with its limits on the command line" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "$(grep -c "Authorization: Bearer ${MCP_STUB_TOKEN}" "${CURL_CONFIG_LOG}")" -eq 3 ]
    [ "$(grep -c -F -e "${MCP_STUB_TOKEN}" -e "mcp.example.test" "${CURL_LOG}")" -eq 0 ]
    [[ "${output}${stderr}" != *"${MCP_STUB_TOKEN}"* ]]
    local line
    while IFS= read -r line; do
        [[ " ${line} " == *" --config - "* ]]
        [[ " ${line} " == *" --proto =https "* ]]
        [[ " ${line} " == *" --connect-timeout 10 "* ]]
        [[ " ${line} " == *" --max-time 60 "* ]]
    done < "${CURL_LOG}"

    # A failure names neither the token nor the URL's secrets.
    printf 'nope' > "${MCP_FIXTURES}/tool-echo.error"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [[ "${output}${stderr}" != *"${MCP_STUB_TOKEN}"* ]]
}

@test "mcp_call sends GH_ENTERPRISE_TOKEN before GH_TOKEN" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    export GH_ENTERPRISE_TOKEN="ghe_enterpriseToken456"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "$(grep -c 'Authorization: Bearer ghe_enterpriseToken456' "${CURL_CONFIG_LOG}")" -eq 3 ]
    [ "$(grep -c -F "${MCP_STUB_TOKEN}" "${CURL_CONFIG_LOG}")" -eq 0 ]
}

@test "mcp_call fails (exit 1) with no token, or one a bearer token cannot hold, before calling the server" {
    unset GH_TOKEN
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: no GitHub token for the workflow MCP server: set GH_ENTERPRISE_TOKEN or GH_TOKEN" ]
    called_no_server

    local token
    for token in 'ghs_a"b' 'ghs_a b' $'ghs_a\nheader = "X: y"' 'ghs_a\b'; do
        export GH_TOKEN="${token}"
        run_mcp_call echo '{}'
        [ "${status}" -eq 1 ] || {
            echo "accepted: ${token}" >&2
            return 1
        }
        [ "${stderr}" = "cfwf: the GitHub token holds characters a bearer token cannot contain" ]
        called_no_server
    done
}

@test "mcp_call fails (exit 1) with no server configured, before calling it" {
    unset CFWF_MCP_URL
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [ -z "${output}" ]
    [ "${stderr}" = "cfwf: no workflow MCP server is configured: set CFWF_MCP_URL, or the cfwf entry's url in ${CFWF_MCP_CONFIG}" ]
    called_no_server

    printf 'not json' > "${CFWF_MCP_CONFIG}"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == "cfwf: no workflow MCP server is configured"* ]]

    jq -n '{mcpServers: {cfwf: {type: "http", url: 7}}}' > "${CFWF_MCP_CONFIG}"
    run_mcp_call echo '{}'
    [ "${status}" -eq 1 ]
    [[ "${stderr}" == "cfwf: no workflow MCP server is configured"* ]]
    called_no_server
}

@test "mcp_call reads the server's URL from the cfwf entry of the MCP config, with CFWF_MCP_URL first" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    jq -n '{mcpServers: {cfwf: {type: "http", url: "https://from-config.example.test/mcp", headersHelper: "/usr/local/bin/cfwf-mcp-headers"}}}' > "${CFWF_MCP_CONFIG}"
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "$(grep -c 'url = "https://mcp.example.test/mcp"' "${CURL_CONFIG_LOG}")" -eq 3 ]

    reset_mcp_logs
    unset CFWF_MCP_URL
    run_mcp_call echo '{}'
    [ "${status}" -eq 0 ]
    [ "$(grep -c 'url = "https://from-config.example.test/mcp"' "${CURL_CONFIG_LOG}")" -eq 3 ]
}

@test "mcp_call refuses a URL that is not https or could break curl's config (exit 1), without echoing it" {
    local url
    for url in "http://mcp.example.test/mcp" "ftp://mcp.example.test/" "mcp.example.test" 'https://a.example.test/"x' \
        'https://a.example.test/\x' "https://a.example.test/ x" $'https://a.example.test/\nheader = "X: y"' "https://"; do
        export CFWF_MCP_URL="${url}"
        run_mcp_call echo '{}'
        [ "${status}" -eq 1 ] || {
            echo "accepted: ${url}" >&2
            return 1
        }
        [ "${stderr}" = "cfwf: the workflow MCP server's URL must be an https URL with no space, control character, double quote or backslash" ]
        called_no_server
    done
}

@test "mcp_call refuses a session id or protocol version that could break curl's config (exit 1)" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    local id
    for id in 'bad"id' 'bad\id' 'bad id' $'bad\x01id'; do
        reset_mcp_logs
        printf '%s' "${id}" > "${MCP_FIXTURES}/session-id"
        run_mcp_call echo '{}'
        [ "${status}" -eq 1 ] || {
            echo "accepted: ${id}" >&2
            return 1
        }
        [ -z "${output}" ]
        [ "${stderr}" = "cfwf: the workflow MCP server returned an invalid session id" ]
        [ "$(wc -l < "${CURL_LOG}")" -eq 1 ]
    done

    rm -f "${MCP_FIXTURES}/session-id"
    local version
    for version in '2025 06 18' '2025"06' ''; do
        printf '%s' "${version}" > "${MCP_FIXTURES}/protocol-version"
        run_mcp_call echo '{}'
        [ "${status}" -eq 1 ] || {
            echo "accepted: ${version}" >&2
            return 1
        }
        [ "${stderr}" = "cfwf: the workflow MCP server returned an invalid protocol version" ]
    done
}

@test "mcp_call refuses arguments that are not a JSON object (exit 1), never calling the tool" {
    jq -n '{answer: 42}' > "${MCP_FIXTURES}/tool-echo.json"
    local arguments
    for arguments in '[1]' '"text"' 'not json' ''; do
        reset_mcp_logs
        run_mcp_call echo "${arguments}"
        [ "${status}" -eq 1 ] || {
            echo "accepted: ${arguments}" >&2
            return 1
        }
        [ -z "${output}" ]
        [ "${stderr}" = "cfwf: the arguments of the echo tool are not a JSON object" ]
        [ "$(mcp_tool_call_count)" -eq 0 ]
    done
}
