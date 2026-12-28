#!/usr/bin/env bash
# shellcheck shell=bash
#
# A stand-in for the .NET tool, ORCHESTRATOR_CMD (#252), for the bash that still calls it: the self-install's feed
# reads (lib/self-install) and lib/project-status's board reads (create-project). bats tests only the bash around the
# call: that the right command is asked with the right arguments and input, and that its output and exit status are
# handled; the reads themselves are tested in C# (src/). setup_tool_stub installs it as ORCHESTRATOR_CMD.
#
# Every call is logged: one line of space-joined arguments per call in calls (tool_stub_calls), its stdin in stdin.<n>
# (tool_stub_stdin n, 1-based), and the content of each file an option named --*-file points at in file.<n>.<option>
# (tool_stub_file n option).
#
# A call is answered by the oldest unused one-call answer (tool_stub_answer_once), else the newest standing answer
# (tool_stub_answer, tool_stub_answer_run), whose words are the call's first arguments. With none, the stub answers:
#   discovery feed-response-field --field <f>
#                                          reads the feed response on stdin with the self-install's bootstrap jq
#                                          filters (lib/self-install), exit 0; exit 3 when jq fails on it
#   discovery project-status-field --field <f>, discovery project-status-conversion --field <f>
#                                          read the board JSON on stdin, or build a request from the values on stdin
#                                          (split on U+001F, trailing empties kept), with the jq programs
#                                          lib/project-status ran before the tool did, exit 0; exit 3 when jq fails
#                                          on the input. The reads themselves are tested in C#
#                                          (test/fixtures/feed-responses-parity.json, project-status-parity.json,
#                                          project-status-conversion-parity.json)
# and anything else with "tool stub: no answer for <arguments>" on stderr, exit 125.

# Installs the stub as ORCHESTRATOR_CMD (not exported: a script started as a subprocess still finds no tool).
setup_tool_stub() {
    TOOL_STUB_DIR="${TEST_TMP}/tool-stub"
    mkdir -p "${TOOL_STUB_DIR}/answers"
    : > "${TOOL_STUB_DIR}/calls"
    printf '0\n' > "${TOOL_STUB_DIR}/count"
    local tmp="${STUB_BIN}/.orchestrator-tool-stub.$$_${RANDOM}${RANDOM}"
    {
        printf '#!/usr/bin/env bash\n'
        printf 'TOOL_STUB_DIR=%q\n' "${TOOL_STUB_DIR}"
        cat << 'STUB'
n=$(($(cat "${TOOL_STUB_DIR}/count") + 1))
printf '%s\n' "${n}" > "${TOOL_STUB_DIR}/count"
line="$*"
printf '%s\n' "${line//$'\n'/\\n}" >> "${TOOL_STUB_DIR}/calls"
stdin_file="${TOOL_STUB_DIR}/stdin.${n}"
if [ -t 0 ]; then
    : > "${stdin_file}"
else
    cat > "${stdin_file}"
fi
args=("$@")
for ((i = 0; i + 1 < ${#args[@]}; i++)); do
    case "${args[i]}" in
        --*-file) cat -- "${args[i + 1]}" > "${TOOL_STUB_DIR}/file.${n}.${args[i]#--}" 2> /dev/null ;;
    esac
done
# Answers given once come first, oldest first, each used by one call; then the newest standing answer
_answer() {
    local answer="$1"
    if [ -f "${answer}/run" ]; then
        set -- "${args[@]}"
        # shellcheck source=/dev/null
        source "${answer}/run" < "${stdin_file}"
        exit $?
    fi
    cat "${answer}/stdout"
    exit "$(cat "${answer}/status")"
}
_matches() {
    local words
    words=$(cat "$1/words")
    [ "${line}" = "${words}" ] || [[ "${line}" == "${words} "* ]]
}
for answer in $(ls -1 "${TOOL_STUB_DIR}/answers" | sort -n); do
    answer="${TOOL_STUB_DIR}/answers/${answer}"
    if [ -f "${answer}/once" ] && [ ! -f "${answer}/used" ] && _matches "${answer}"; then
        : > "${answer}/used"
        _answer "${answer}"
    fi
done
for answer in $(ls -1 "${TOOL_STUB_DIR}/answers" | sort -rn); do
    answer="${TOOL_STUB_DIR}/answers/${answer}"
    if [ ! -f "${answer}/once" ] && _matches "${answer}"; then
        _answer "${answer}"
    fi
done
case "$1 ${2:-}" in
    "discovery feed-response-field")
        # Stand-ins of the self-install's bootstrap jq filters (lib/self-install), as a minimal tool would read the feed's
        # responses; the reads themselves are tested in C# (DiscoveryParityTests, test/fixtures/feed-responses-parity.json)
        # shellcheck disable=SC2016
        newest='[.versions[]? | strings | ascii_downcase | select(test($pattern))]
            | if length == 0 then empty else max_by(sub("-main$"; "") | split(".") | map(tonumber)) end'
        case "${4:-}" in
            newest-prerelease-version)
                jq -r --arg pattern '^[0-9]+([.][0-9]+){0,3}-main$' "${newest}" "${stdin_file}" 2> /dev/null ;;
            newest-stable-version) jq -r --arg pattern '^[0-9]+([.][0-9]+){0,3}$' "${newest}" "${stdin_file}" 2> /dev/null ;;
            catalog-entry-url)
                jq -r '.catalogEntry | if type == "object" then .["@id"] else . end | strings' "${stdin_file}" 2> /dev/null ;;
            package-sha512)
                jq -r 'select(.packageHashAlgorithm == "SHA512") | .packageHash | strings' "${stdin_file}" 2> /dev/null ;;
            *) false ;;
        esac || exit 3
        exit 0
        ;;
    "discovery project-status-field" | "discovery project-status-conversion")
        # Stand-ins of the jq programs lib/project-status ran before the tool did, as a minimal tool would read the board
        # and build the conversion's requests, whose values come on stdin joined by U+001F; the reads themselves are
        # tested in C# (DiscoveryParityTests, test/fixtures/project-status-parity.json and
        # project-status-conversion-parity.json)
        names='["Not Started","Planning","Approved","Development","AI Simplify","AI Review","AI Security Review","AI Coverage","Human Review","Complete"]'
        states='[{"name":"Not Started","color":"GRAY"},{"name":"Planning","color":"YELLOW"},{"name":"Approved","color":"BLUE"},{"name":"Development","color":"PURPLE"},{"name":"AI Simplify","color":"PURPLE"},{"name":"AI Review","color":"ORANGE"},{"name":"AI Security Review","color":"RED"},{"name":"AI Coverage","color":"RED"},{"name":"Human Review","color":"GREEN"},{"name":"Complete","color":"PINK"}]'
        renames='{"Not Started":"Todo","Development":"In Progress","Complete":"Done"}'
        legacy="Workflow Status"
        wf="Pull request linked to issue"
        # shellcheck disable=SC2016
        has_all='def has_all_states($names): ([(.options // [])[].name]) as $have | all($names[]; . as $n | $have | index($n) != null);'
        target='def target: if .closed then "Complete" else .legacy end;'
        values='split("\u001f") as $v'
        # shellcheck disable=SC2016
        case "${4:-}" in
            board-shape)
                jq -c --arg legacy "${legacy}" '{status: ([(.fields.nodes // [])[] | select(.name? == "Status")] | first),
                    legacy: ([(.fields.nodes // [])[] | select(.name? == $legacy)] | first),
                    workflows: (.workflows.nodes // [])}' "${stdin_file}" ;;
            converted)
                jq -c --argjson names "${names}" --arg wf "${wf}" "${has_all}"'(.status // {} | has_all_states($names))
                    and (.legacy == null)
                    and (([(.workflows // [])[] | select(.name == $wf and .enabled)] | length) == 0)' "${stdin_file}" ;;
            has-all-states) jq -c --argjson names "${names}" "${has_all}"' has_all_states($names)' "${stdin_file}" ;;
            status) jq -c '.status // empty' "${stdin_file}" ;;
            status-node) jq -c '.status' "${stdin_file}" ;;
            status-id) jq -r '.status // empty | .id // empty' "${stdin_file}" ;;
            legacy-id) jq -r '.legacy.id // empty' "${stdin_file}" ;;
            removed-workflow-id)
                jq -r --arg wf "${wf}" '[(.workflows // [])[] | select(.name == $wf and .enabled) | .id] | first // empty' \
                    "${stdin_file}" ;;
            id) jq -r '.id // empty' "${stdin_file}" ;;
            has-errors) jq -c '(.errors // []) | length > 0' "${stdin_file}" ;;
            error-messages) jq -r '(.errors // [])[].message' "${stdin_file}" ;;
            project-node) jq -c '.data.node' "${stdin_file}" ;;
            updated-field) jq -c '.data.updateProjectV2Field.projectV2Field // empty' "${stdin_file}" ;;
            items-page) jq -c '.data.node.items // empty' "${stdin_file}" ;;
            item-rows)
                jq -c '.nodes[] | {id, closed: ((.content.state // "") as $s | $s == "CLOSED" or $s == "MERGED"),
                    legacy: (.legacy.name // null), status: (.status.name // null)}' "${stdin_file}" ;;
            has-next-page) jq -r '.pageInfo.hasNextPage' "${stdin_file}" ;;
            end-cursor) jq -r '.pageInfo.endCursor' "${stdin_file}" ;;
            raw-id) jq -r '.id' "${stdin_file}" ;;
            extra-option-names)
                jq -r --argjson n "${names}" '[.[] | select((.name as $x | $n | index($x)) == null) | .name] | join(", ")' \
                    "${stdin_file}" ;;
            options-input)
                jq -c --argjson states "${states}" --argjson renames "${renames}" '(.options // []) as $opts
                    | [$states[] as $s
                        | ([$opts[] | select(.name == $s.name)] | first) as $same
                        | ([$opts[] | select(.name == ($renames[$s.name] // ""))] | first) as $old
                        | if $same != null then {id: $same.id, name: $s.name, color: ($same.color // $s.color),
                            description: ($same.description // "")}
                          elif $old != null then {id: $old.id, name: $s.name, color: $s.color, description: ""}
                          else {name: $s.name, color: $s.color, description: ""}
                          end] as $wanted
                    | ([$wanted[] | .id // empty]) as $used
                    | $wanted + [$opts[] | select((.id as $i | $used | index($i)) == null)
                        | {id, name, color: (.color // "GRAY"), description: (.description // "")}]' "${stdin_file}" ;;
            item-writes)
                opts=$(head -n 1 "${stdin_file}" | jq -c '.options // []') \
                    && tail -n +2 "${stdin_file}" | jq -rs --argjson opts "${opts}" "${target}"'
                        .[] | select(target != null and target != .status)
                        | target as $t | [.id, ([$opts[] | select(.name == $t) | .id] | first // ""), $t]
                        | join("\u001f")' ;;
            mismatches) jq -sc "${target}"' [.[] | select(target != null and target != .status) | .id]' "${stdin_file}" ;;
            read-project-request)
                jq -Rsc "${values}"' | {query: "query($p:ID!){node(id:$p){... on ProjectV2{fields(first:50){nodes{... on ProjectV2SingleSelectField{id name options{id name color description}}}} workflows(first:30){nodes{id name enabled}}}}}", variables: {p: $v[0]}}' \
                    "${stdin_file}" ;;
            update-field-request)
                jq -Rsc "${values}"' | {query: "mutation($f:ID!,$o:[ProjectV2SingleSelectFieldOptionInput!]!){updateProjectV2Field(input:{fieldId:$f,singleSelectOptions:$o}){projectV2Field{... on ProjectV2SingleSelectField{id name options{id name color description}}}}}", variables: {f: $v[0], o: ($v[1] | fromjson)}}' \
                    "${stdin_file}" ;;
            read-items-request)
                jq -Rsc "${values}"' | {query: "query($p:ID!,$c:String,$legacy:String!){node(id:$p){... on ProjectV2{items(first:100,after:$c){pageInfo{hasNextPage endCursor} nodes{id content{... on Issue{state} ... on PullRequest{state}} legacy:fieldValueByName(name:$legacy){... on ProjectV2ItemFieldSingleSelectValue{name}} status:fieldValueByName(name:\"Status\"){... on ProjectV2ItemFieldSingleSelectValue{name}}}}}}}", variables: ({p: $v[0], legacy: $v[2]} + (if $v[1] == "" then {} else {c: $v[1]} end))}' \
                    "${stdin_file}" ;;
            set-item-request)
                jq -Rsc "${values}"' | {query: "mutation($p:ID!,$i:ID!,$f:ID!,$o:String!){updateProjectV2ItemFieldValue(input:{projectId:$p,itemId:$i,fieldId:$f,value:{singleSelectOptionId:$o}}){projectV2Item{id}}}", variables: {p: $v[0], i: $v[1], f: $v[2], o: $v[3]}}' \
                    "${stdin_file}" ;;
            delete-field-request)
                jq -Rsc "${values}"' | {query: "mutation($f:ID!){deleteProjectV2Field(input:{fieldId:$f}){projectV2Field{... on ProjectV2SingleSelectField{id}}}}", variables: {f: $v[0]}}' \
                    "${stdin_file}" ;;
            delete-workflow-request)
                jq -Rsc "${values}"' | {query: "mutation($w:ID!){deleteProjectV2Workflow(input:{workflowId:$w}){deletedWorkflowId}}", variables: {w: $v[0]}}' \
                    "${stdin_file}" ;;
            *) false ;;
        esac 2> /dev/null || exit 3
        exit 0
        ;;
esac
printf 'tool stub: no answer for %s\n' "$*" >&2
exit 125
STUB
    } > "${tmp}"
    _finalize_stub orchestrator-tool-stub "${tmp}"
    # shellcheck disable=SC2034  # read by the sourced lib/ functions
    ORCHESTRATOR_CMD="${STUB_BIN}/orchestrator-tool-stub"
}

_tool_stub_new_answer() {
    local count
    count=$(find "${TOOL_STUB_DIR}/answers" -mindepth 1 -maxdepth 1 | wc -l)
    TOOL_STUB_ANSWER="${TOOL_STUB_DIR}/answers/$((count + 1))"
    mkdir -p "${TOOL_STUB_ANSWER}"
}

# tool_stub_answer <status> <stdout> <word>...: calls whose arguments start with the words print stdout (as is,
# no newline added) and exit with status. A later answer for the same words wins.
tool_stub_answer() {
    local status="$1" stdout="$2"
    shift 2
    _tool_stub_new_answer
    printf '%s' "$*" > "${TOOL_STUB_ANSWER}/words"
    printf '%s' "${status}" > "${TOOL_STUB_ANSWER}/status"
    printf '%s' "${stdout}" > "${TOOL_STUB_ANSWER}/stdout"
}

# tool_stub_answer_once <status> <stdout> <word>...: as tool_stub_answer, for one call only. Answers given once are
# used before any standing answer, in the order they were given, so a test can script a sequence of answers.
tool_stub_answer_once() {
    tool_stub_answer "$@"
    : > "${TOOL_STUB_ANSWER}/once"
}

# tool_stub_answer_run <body> <word>...: calls whose arguments start with the words run body as bash, with the call's
# arguments as "$@", its stdin as stdin and TOOL_STUB_DIR set; the call exits with body's status. For an answer
# that depends on the input or on how many calls came before.
tool_stub_answer_run() {
    local body="$1"
    shift
    _tool_stub_new_answer
    printf '%s' "$*" > "${TOOL_STUB_ANSWER}/words"
    printf '%s\n' "${body}" > "${TOOL_STUB_ANSWER}/run"
}

# Prints every call made so far, one line of space-joined arguments each (a newline in an argument as \n).
tool_stub_calls() {
    cat "${TOOL_STUB_DIR}/calls"
}

# tool_stub_call_count <word>...: prints how many calls started with the words.
tool_stub_call_count() {
    local line count=0
    while IFS= read -r line; do
        if [ "${line}" = "$*" ] || [[ "${line}" == "$* "* ]]; then
            count=$((count + 1))
        fi
    done < "${TOOL_STUB_DIR}/calls"
    printf '%s\n' "${count}"
}

# tool_stub_stdin <n>: prints what call n (1-based) got on stdin.
tool_stub_stdin() {
    cat "${TOOL_STUB_DIR}/stdin.$1"
}

# tool_stub_file <n> <option>: prints the content of the file call n's --<option> pointed at (option without --).
tool_stub_file() {
    cat "${TOOL_STUB_DIR}/file.$1.$2"
}
