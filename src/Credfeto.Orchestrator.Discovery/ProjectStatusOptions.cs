using System;
using System.Collections.Generic;
using System.Linq;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Discovery;

// The Status option list of the Workflow board conversion (#252, main-loop slice 27): the singleSelectOptions input
// _ps_options_input builds from a Status field, and the names in it that are not workflow states, which
// _ps_convert_options warns it keeps (see ProjectStatusConversion)
internal static class ProjectStatusOptions
{
    private const string DEFAULT_COLOUR = "GRAY";

    // The ten workflow states (PROJECT_STATUS_OPTIONS), in board order, with their colours
    private static readonly IReadOnlyList<(string Name, string Colour)> States =
    [
        ("Not Started", "GRAY"),
        ("Planning", "YELLOW"),
        ("Approved", "BLUE"),
        ("Development", "PURPLE"),
        ("AI Simplify", "PURPLE"),
        ("AI Review", "ORANGE"),
        ("AI Security Review", "RED"),
        ("AI Coverage", "RED"),
        ("Human Review", "GREEN"),
        ("Complete", "PINK"),
    ];

    // The option a state takes over by renaming it (PROJECT_STATUS_RENAMES)
    private static readonly IReadOnlyDictionary<string, string> Renames = new Dictionary<string, string>(
        StringComparer.Ordinal
    )
    {
        ["Not Started"] = "Todo",
        ["Development"] = "In Progress",
        ["Complete"] = "Done",
    };

    // _ps_options_input: jq -c --argjson states <the states> --argjson renames <the renames>
    //   '(.options // []) as $opts | [$states[] as $s | ... ] as $wanted | ([$wanted[] | .id // empty]) as $used
    //    | $wanted + [$opts[] | select((.id as $i | $used | index($i)) == null) | {id, name, color: (.color // "GRAY"),
    //      description: (.description // "")}]'
    // An options object gives its values; .name fails on an option that is not an object or null
    public static void Input(JqValue field, ICollection<string> output)
    {
        IReadOnlyList<JqValue> options = JqOps.Iterate(JqProgramRun.FieldOrEmptyArray(value: field, name: "options"));

        IReadOnlyList<JqValue> wanted = [.. States.Select(state => Wanted(options: options, state: state))];
        JqValue used = JqValue.FromArray([
            .. wanted.Select(static option => JqOps.Field(value: option, name: "id")).Where(static id => id.IsTruthy),
        ]);
        IEnumerable<JqValue> kept = options
            .Where(option => !JqBuiltins.HasIndex(value: used, item: JqOps.Field(value: option, name: "id")))
            .Select(Kept);

        output.Add(JqProgramRun.Compact(JqValue.FromArray([.. wanted, .. kept])));
    }

    // The option a state becomes: the option already named for it, else the option it renames (a state with no
    // rename takes an option named ""), else a new one
    private static JqValue Wanted(IReadOnlyList<JqValue> options, (string Name, string Colour) state)
    {
        JqValue same = Named(options: options, name: state.Name);
        string renamed = Renames.GetValueOrDefault(key: state.Name, defaultValue: string.Empty);
        JqValue old = Named(options: options, name: renamed);

        if (same.Kind != JqKind.NULL)
        {
            return Option(
                id: JqOps.Field(value: same, name: "id"),
                name: state.Name,
                colour: JqOps.Alternative(value: JqOps.Field(value: same, name: "color"), fallback: state.Colour),
                description: JqOps.Alternative(
                    value: JqOps.Field(value: same, name: "description"),
                    fallback: string.Empty
                )
            );
        }

        if (old.Kind != JqKind.NULL)
        {
            return Option(
                id: JqOps.Field(value: old, name: "id"),
                name: state.Name,
                colour: JqValue.FromString(state.Colour),
                description: JqValue.FromString(string.Empty)
            );
        }

        return JqValue.FromObject([
            new(Name: "name", Value: JqValue.FromString(state.Name)),
            new(Name: "color", Value: JqValue.FromString(state.Colour)),
            new(Name: "description", Value: JqValue.FromString(string.Empty)),
        ]);
    }

    // {id, name, color: (.color // "GRAY"), description: (.description // "")} of an option that is not a state
    private static JqValue Kept(JqValue option)
    {
        return JqValue.FromObject([
            new(Name: "id", Value: JqOps.Field(value: option, name: "id")),
            new(Name: "name", Value: JqOps.Field(value: option, name: "name")),
            new(
                Name: "color",
                Value: JqOps.Alternative(value: JqOps.Field(value: option, name: "color"), fallback: DEFAULT_COLOUR)
            ),
            new(
                Name: "description",
                Value: JqOps.Alternative(value: JqOps.Field(value: option, name: "description"), fallback: string.Empty)
            ),
        ]);
    }

    private static JqValue Option(JqValue id, string name, JqValue colour, JqValue description)
    {
        return JqValue.FromObject([
            new(Name: "id", Value: id),
            new(Name: "name", Value: JqValue.FromString(name)),
            new(Name: "color", Value: colour),
            new(Name: "description", Value: description),
        ]);
    }

    // [$opts[] | select(.name == $name)] | first: every option's name is read, so one jq cannot index fails
    private static JqValue Named(IReadOnlyList<JqValue> options, string name)
    {
        return JqProgramRun.First(
            JqValue.FromArray([
                .. options.Where(option =>
                    JqBuiltins.Equal(left: JqOps.Field(value: option, name: "name"), right: name)
                ),
            ])
        );
    }

    // _ps_convert_options: jq -r --argjson n <the state names>
    //   '[.[] | select((.name as $x | $n | index($x)) == null) | .name] | join(", ")'
    // over the option list: an object gives its values, a name that is an array is looked for as a run of state
    // names, and join fails on a name that is an array or object
    public static void ExtraNames(JqValue options, ICollection<string> output)
    {
        JqValue states = JqValue.FromArray([.. States.Select(static state => JqValue.FromString(state.Name))]);
        IReadOnlyList<JqValue> names =
        [
            .. JqOps
                .Iterate(options)
                .Select(static option => JqOps.Field(value: option, name: "name"))
                .Where(name => !JqBuiltins.HasIndex(value: states, item: name)),
        ];

        output.Add(JqProgramRun.Raw(JqValue.FromString(JqOps.Join(values: names, separator: ", "))));
    }
}
