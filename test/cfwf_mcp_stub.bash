#!/usr/bin/env bash
# shellcheck shell=bash
#
# A stand-in for the workflow MCP server (#1995), for the cfwf-*.bats files that test mcp_call
# and the commands built on it. Load it after cfwf_helper: cfwf_helper's setup() then calls
# setup_mcp_stub, which puts a curl stub first on PATH. The stub plays the server's side of MCP's
# Streamable HTTP transport (initialize, the initialized notification, tools/call) from the files a
# test writes into MCP_FIXTURES:
#
#   tool-<name>.json         the tool's structured content; for arguments with a fields list only
#                            those fields (by their camelCase names) and pr are returned
#   tool-<name>.text         the tool's text content, with no structured content
#   tool-<name>.error        a tool result marked isError, with this text
#   tool-<name>.kind         the kind given in that error's structured content
#   tool-<name>.rpc-error    a JSON-RPC error object answered for the call
#   tool-<name>.http         an HTTP status answered for the call, with a plain-text body
#   tool-<name>.content-type the Content-Type the call's reply is sent with
#   tool-<name>.raw          the whole reply body sent for the call, as it is
#   initialize.http          an HTTP status answered for initialize
#   initialize.rpc-error     a JSON-RPC error object answered for initialize
#   initialized.http         an HTTP status answered for the initialized notification
#   protocol-version         the protocol version initialize answers (2025-06-18 when absent)
#   session-id               the session id initialize answers (stub-session-1 when absent)
#   no-session               initialize answers no session id
#   sse                      every reply is a server-sent event stream rather than JSON
#   curl-fail                one curl exit code a line; each call takes the first and fails with it
#   curl-quiet               a failing call prints nothing on stderr
#
# A tool with no file is answered with a JSON-RPC error. The stub logs each call's arguments to
# CURL_LOG, the config read from stdin (with a "---" line after it) to CURL_CONFIG_LOG, and the
# JSON-RPC message posted to CURL_BODY_LOG, one a line.

# The token every test sends; a test asserts it never appears in an argument or the output.
readonly MCP_STUB_TOKEN="ghs_stubToken123"

setup_mcp_stub() {
    export MCP_FIXTURES="${TEST_TMP}/mcp"
    export CURL_LOG="${TEST_TMP}/curl.log"
    export CURL_CONFIG_LOG="${TEST_TMP}/curl-config.log"
    export CURL_BODY_LOG="${TEST_TMP}/curl-body.log"
    export CFWF_MCP_URL="https://mcp.example.test/mcp"
    # Never the real managed config, which names the live server.
    export CFWF_MCP_CONFIG="${TEST_TMP}/no-managed-mcp.json"
    export GH_TOKEN="${MCP_STUB_TOKEN}"
    unset GH_ENTERPRISE_TOKEN
    mkdir -p "${MCP_FIXTURES}"

    local tmp="${STUB_BIN}/.curl.$$_${RANDOM}${RANDOM}"
    cat > "${tmp}" << 'STUB'
#!/usr/bin/env bash
set -u
printf '%s\n' "$*" >> "${CURL_LOG}"
headers="" output="" body_file=""
while [ "$#" -gt 0 ]; do
    case "$1" in
        --dump-header) headers="$2"; shift 2 ;;
        --output) output="$2"; shift 2 ;;
        --data-binary) body_file="${2#@}"; shift 2 ;;
        --config | --proto | --connect-timeout | --max-time | --request | --write-out) shift 2 ;;
        *) shift ;;
    esac
done
printf '%s\n---\n' "$(cat)" >> "${CURL_CONFIG_LOG}"
body=$(< "${body_file}")
printf '%s\n' "${body}" >> "${CURL_BODY_LOG}"

fails="${MCP_FIXTURES}/curl-fail"
if [ -s "${fails}" ]; then
    code=$(head -n 1 "${fails}")
    sed -i 1d "${fails}"
    [ -f "${MCP_FIXTURES}/curl-quiet" ] || printf 'curl: (%s) stub failure\n' "${code}" >&2
    exit "${code}"
fi

method=$(jq -r '.method // ""' <<< "${body}")
id=$(jq -c '.id // null' <<< "${body}")
status=200 content_type="application/json" session="" reply=""
rpc_error() {
    reply=$(jq -nc --argjson id "${id}" --argjson error "$1" '{jsonrpc: "2.0", id: $id, error: $error}')
}
result() {
    reply=$(jq -nc --argjson id "${id}" --argjson result "$1" '{jsonrpc: "2.0", id: $id, result: $result}')
}
case "${method}" in
    initialize)
        version="2025-06-18"
        [ ! -f "${MCP_FIXTURES}/protocol-version" ] || version=$(< "${MCP_FIXTURES}/protocol-version")
        result "$(jq -nc --arg version "${version}" '{protocolVersion: $version, capabilities: {tools: {}}, serverInfo: {name: "stub", version: "1"}}')"
        if [ ! -f "${MCP_FIXTURES}/no-session" ]; then
            session="stub-session-1"
            [ ! -f "${MCP_FIXTURES}/session-id" ] || session=$(< "${MCP_FIXTURES}/session-id")
        fi
        [ ! -f "${MCP_FIXTURES}/initialize.http" ] || status=$(< "${MCP_FIXTURES}/initialize.http")
        [ ! -f "${MCP_FIXTURES}/initialize.rpc-error" ] || rpc_error "$(< "${MCP_FIXTURES}/initialize.rpc-error")"
        ;;
    notifications/initialized)
        status=202 content_type=""
        [ ! -f "${MCP_FIXTURES}/initialized.http" ] || status=$(< "${MCP_FIXTURES}/initialized.http")
        ;;
    tools/call)
        name=$(jq -r '.params.name' <<< "${body}")
        arguments=$(jq -c '.params.arguments' <<< "${body}")
        f="${MCP_FIXTURES}/tool-${name}"
        if [ -f "${f}.http" ]; then
            status=$(< "${f}.http")
        elif [ -f "${f}.raw" ]; then
            reply=$(< "${f}.raw")
        elif [ -f "${f}.rpc-error" ]; then
            rpc_error "$(< "${f}.rpc-error")"
        elif [ -f "${f}.error" ]; then
            kind=""
            [ ! -f "${f}.kind" ] || kind=$(< "${f}.kind")
            result "$(jq -nc --rawfile text "${f}.error" --arg kind "${kind}" \
                '{content: [{type: "text", text: $text}], isError: true} + (if $kind == "" then {} else {structuredContent: {kind: $kind}} end)')"
        elif [ -f "${f}.text" ]; then
            result "$(jq -nc --rawfile text "${f}.text" '{content: [{type: "text", text: $text}]}')"
        elif [ -f "${f}.json" ]; then
            content=$(jq -c --argjson arguments "${arguments}" '
                def camel: split("-") | .[0] + ([.[1:][] | (.[:1] | ascii_upcase) + .[1:]] | join(""));
                . as $view
                | if ($arguments.fields? | type) == "array"
                  then reduce ($arguments.fields[] | camel) as $key ({}; if $view | has($key) then .[$key] = $view[$key] else . end)
                      | if $view | has("pr") then .pr = $view.pr else . end
                  else $view end' "${f}.json")
            result "$(jq -nc --argjson content "${content}" '{content: [{type: "text", text: ($content | tojson)}], structuredContent: $content}')"
        else
            rpc_error "$(jq -nc --arg name "${name}" '{code: -32602, message: ("Unknown tool: " + $name)}')"
        fi
        [ ! -f "${f}.content-type" ] || content_type=$(< "${f}.content-type")
        ;;
    *)
        rpc_error "$(jq -nc --arg method "${method}" '{code: -32601, message: ("Method not found: " + $method)}')"
        ;;
esac

if [ "${status}" != 200 ]; then
    reply=""
    [ "${status}" = 202 ] || { content_type="text/plain"; reply="stub HTTP ${status}"; }
elif [ -f "${MCP_FIXTURES}/sse" ] && [ "${content_type}" = "application/json" ]; then
    content_type="text/event-stream"
    # A priming event with no data, a notification with no id, then the answer split over two data
    # lines (a JSON text with a space after its opening brace once they are joined).
    reply=$(printf 'id: 0\r\ndata:\r\n\r\nevent: message\r\ndata: {"jsonrpc":"2.0","method":"notifications/message","params":{"level":"info","data":"stub"}}\r\n\r\nevent: message\r\ndata: {\r\ndata: %s\r\n\r\n' "${reply:1}")
fi

{
    printf 'HTTP/1.1 %s Stub\r\n' "${status}"
    [ -z "${content_type}" ] || printf 'Content-Type: %s\r\n' "${content_type}"
    [ -z "${session}" ] || printf 'Mcp-Session-Id: %s\r\n' "${session}"
    printf '\r\n'
} > "${headers}"
printf '%s' "${reply}" > "${output}"
printf '%s' "${status}"
STUB
    _finalize_stub curl "${tmp}"
}

# Prints how many tools/call requests reached the stub.
mcp_tool_call_count() {
    if [ ! -f "${CURL_BODY_LOG}" ]; then
        printf '0\n'
        return
    fi
    jq -s '[.[] | select(.method == "tools/call")] | length' "${CURL_BODY_LOG}"
}

# Prints the arguments of each call of the tool $1 that reached the stub, compact, one a line.
mcp_tool_arguments() {
    [ -f "${CURL_BODY_LOG}" ] || return 0
    # $tool is a jq variable, not a shell one.
    # shellcheck disable=SC2016
    jq -c --arg tool "$1" 'select(.method == "tools/call" and .params.name == $tool) | .params.arguments' "${CURL_BODY_LOG}"
}

# Forgets every call the stub has logged.
reset_mcp_logs() {
    rm -f "${CURL_LOG}" "${CURL_CONFIG_LOG}" "${CURL_BODY_LOG}"
}
