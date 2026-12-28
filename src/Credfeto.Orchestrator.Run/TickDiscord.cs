using System;
using System.Collections.Generic;
using System.Text;
using Credfeto.Orchestrator.Discord;
using Credfeto.Orchestrator.Jq;

namespace Credfeto.Orchestrator.Run;

// The Discord library called in this process (slice 128 of 128 of #252), as lib/discord's _discord_payload_from_tool
// and _discord_text_from_tool ran `discord payload <kind>` and `discord <text command>`: the payload as compact JSON,
// or the text with its trailing newlines removed ($(...)); null when the library refuses the values
internal static class TickDiscord
{
    // discord payload <kind> --<name> <value>...
    public static string? Payload(string kind, IReadOnlyList<KeyValuePair<string, string>> options)
    {
        DiscordCommand? command = DiscordCommandParser.Parse(
            args: Arguments(["discord", "payload", kind], options),
            error: out _
        );

        if (command is null)
        {
            return null;
        }

        try
        {
            return JqFormatter.ToJson(DiscordPayloads.Build(command));
        }
        catch (DiscordRefusedException)
        {
            return null;
        }
    }

    // discord <text command> --<name> <value>... with the input as a here-string gives it (one newline added), or none
    public static string? Text(string name, IReadOnlyList<KeyValuePair<string, string>> options, string? input)
    {
        DiscordTextCommand? command = DiscordTextCommandParser.Parse(
            args: Arguments(["discord", name], options),
            error: out _
        );

        if (command is null)
        {
            return null;
        }

        try
        {
            byte[] bytes = command.ReadsInput ? Encoding.UTF8.GetBytes((input ?? string.Empty) + "\n") : [];

            return DiscordTexts.Build(command: command, input: bytes).TrimEnd('\n');
        }
        catch (DiscordRefusedException)
        {
            return null;
        }
    }

    // discord slice --max-length <length>: the first length characters
    public static string Slice(string text, int length)
    {
        return Text(name: "slice", options: [Option("max-length", Number(length))], input: text) ?? text;
    }

    // discord item-field --field <field> of the item JSON gh printed, empty when it cannot be read
    public static string ItemField(string field, string json)
    {
        return Text(name: "item-field", options: [Option("field", field)], input: json) ?? string.Empty;
    }

    public static KeyValuePair<string, string> Option(string name, string value)
    {
        return new(key: name, value: value);
    }

    public static string Number(long value)
    {
        return value.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static List<string> Arguments(
        IReadOnlyList<string> words,
        IReadOnlyList<KeyValuePair<string, string>> options
    )
    {
        List<string> arguments = [.. words];

        foreach (KeyValuePair<string, string> option in options)
        {
            arguments.Add("--" + option.Key);
            arguments.Add(option.Value);
        }

        return arguments;
    }
}
