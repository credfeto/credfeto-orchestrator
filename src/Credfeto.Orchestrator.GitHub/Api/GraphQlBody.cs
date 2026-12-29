using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace Credfeto.Orchestrator.GitHub.Api;

// The JSON body of a GraphQL call: {"query":..., "variables":{...}}, each -F value typed as gh types it (true, false,
// null and integers as JSON values, anything else a string) and each -f value a string
public static class GraphQlBody
{
    public static ReadOnlyMemory<byte> Of(IReadOnlyList<GraphQlField> fields)
    {
        ArrayBufferWriter<byte> buffer = new();

        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartObject();
            writer.WriteStartObject("variables");

            foreach (GraphQlField field in fields.Where(static field => !IsQuery(field)))
            {
                WriteValue(writer: writer, field: field);
            }

            writer.WriteEndObject();

            foreach (GraphQlField field in fields.Where(IsQuery))
            {
                writer.WriteString(propertyName: "query", value: field.Value);
            }

            writer.WriteEndObject();
        }

        return buffer.WrittenMemory;
    }

    // The query with string variables and the item's number as an integer
    public static ReadOnlyMemory<byte> Of(string query, IReadOnlyList<(string Name, string Value)> strings, int number)
    {
        List<GraphQlField> fields = [new(Name: "query", Value: query, Typed: false)];

        foreach ((string name, string value) in strings)
        {
            fields.Add(new(Name: name, Value: value, Typed: false));
        }

        fields.Add(new(Name: "number", Value: number.ToString(CultureInfo.InvariantCulture), Typed: true));

        return Of(fields);
    }

    private static bool IsQuery(GraphQlField field)
    {
        return StringComparer.Ordinal.Equals(x: field.Name, y: "query");
    }

    private static void WriteValue(Utf8JsonWriter writer, GraphQlField field)
    {
        if (!field.Typed)
        {
            writer.WriteString(propertyName: field.Name, value: field.Value);

            return;
        }

        if (
            StringComparer.Ordinal.Equals(x: field.Value, y: "true")
            || StringComparer.Ordinal.Equals(x: field.Value, y: "false")
        )
        {
            writer.WriteBoolean(
                propertyName: field.Name,
                value: StringComparer.Ordinal.Equals(x: field.Value, y: "true")
            );
        }
        else if (StringComparer.Ordinal.Equals(x: field.Value, y: "null"))
        {
            writer.WriteNull(field.Name);
        }
        else if (
            long.TryParse(
                s: field.Value,
                style: NumberStyles.AllowLeadingSign,
                provider: CultureInfo.InvariantCulture,
                result: out long number
            )
        )
        {
            writer.WriteNumber(propertyName: field.Name, value: number);
        }
        else
        {
            writer.WriteString(propertyName: field.Name, value: field.Value);
        }
    }
}
