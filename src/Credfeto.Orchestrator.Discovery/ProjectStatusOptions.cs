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
    // Every option must be an object whose id, name, colour and description are each a string or null
    public static string? Input(JqValue field, out string problem)
    {
        JqValue options = JqOps.Alternative(
            value: JqOps.Field(value: field, name: "options"),
            fallback: JqValue.EmptyArray
        );

        if (options.Kind != JqKind.ARRAY || !options.Items.All(IsPlainOption))
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "the options are not an array of objects of strings"
            );
        }

        IReadOnlyList<JqValue> wanted = [.. States.Select(state => Wanted(options: options.Items, state: state))];
        IReadOnlyList<JqValue> used =
        [
            .. wanted.Select(static option => JqOps.Field(value: option, name: "id")).Where(static id => id.IsTruthy),
        ];
        IEnumerable<JqValue> kept = options
            .Items.Where(option => !used.Any(id => JqBuiltins.Equal(left: id, right: IdOf(option))))
            .Select(Kept);

        return ProjectStatusFields.Json(
            value: JqValue.FromArray([.. wanted, .. kept]),
            name: "the option list",
            problem: out problem
        );
    }

    private static JqValue IdOf(JqValue option)
    {
        return JqOps.Field(value: option, name: "id");
    }

    // The option a state becomes: the option already named for it, else the option it renames, else a new one
    private static JqValue Wanted(IReadOnlyList<JqValue> options, (string Name, string Colour) state)
    {
        JqValue? same = Named(options: options, name: state.Name);

        if (same is not null)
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

        string renamed = Renames.GetValueOrDefault(key: state.Name, defaultValue: string.Empty);
        JqValue? old = Named(options: options, name: renamed);

        if (old is not null)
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

    // [$opts[] | select(.name == $name)] | first
    private static JqValue? Named(IReadOnlyList<JqValue> options, string name)
    {
        return options.FirstOrDefault(option =>
            JqBuiltins.Equal(left: JqOps.Field(value: option, name: "name"), right: name)
        );
    }

    private static bool IsPlainOption(JqValue option)
    {
        return option.Kind == JqKind.DICTIONARY
            && option.Properties.All(static property => property.Value.Kind is JqKind.TEXT or JqKind.NULL);
    }

    // _ps_convert_options: jq -r --argjson n <the state names>
    //   '[.[] | select((.name as $x | $n | index($x)) == null) | .name] | join(", ")'
    // over the option list; every option must be an object whose name is a string or null
    public static string? ExtraNames(JqValue options, out string problem)
    {
        if (
            options.Kind != JqKind.ARRAY
            || options.Items.Any(static option =>
                option.Kind != JqKind.DICTIONARY
                || JqOps.Field(value: option, name: "name").Kind is not (JqKind.TEXT or JqKind.NULL)
            )
        )
        {
            return ProjectStatusFields.Refuse(
                problem: out problem,
                reason: "the option list is not an array of named objects"
            );
        }

        IEnumerable<string> names = options
            .Items.Select(static option => JqOps.Field(value: option, name: "name"))
            .Where(static name => !States.Any(state => JqBuiltins.Equal(left: name, right: state.Name)))
            .Select(static name => name.Kind == JqKind.TEXT ? name.Text : string.Empty);

        string? joined = ProjectStatusConversion.PlainText(
            text: string.Join(separator: ", ", values: names),
            name: "the names",
            problem: out problem
        );

        return joined is null ? null : joined + "\n";
    }
}
