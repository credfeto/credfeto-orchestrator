using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Credfeto.Orchestrator.Jq;

// One entry of jq's parser stack: an array or object being read, or the key of an object waiting for its value
[DebuggerDisplay("{Kind}: {Name}")]
internal sealed class JqParseFrame
{
    private readonly List<JqValue> _items = [];
    private readonly Dictionary<string, int> _places = [with(StringComparer.Ordinal)];
    private readonly List<JqProperty> _properties = [];

    private JqParseFrame(JqParseFrameKind kind, string name)
    {
        this.Kind = kind;
        this.Name = name;
    }

    public JqParseFrameKind Kind { get; }

    // The key, for a key
    public string Name { get; }

    public bool IsEmpty => this._items.Count == 0 && this._properties.Count == 0;

    public static JqParseFrame Array()
    {
        return new(kind: JqParseFrameKind.ARRAY, name: string.Empty);
    }

    public static JqParseFrame Object()
    {
        return new(kind: JqParseFrameKind.OBJECT, name: string.Empty);
    }

    public static JqParseFrame Key(string name)
    {
        return new(kind: JqParseFrameKind.KEY, name: name);
    }

    public void Add(JqValue item)
    {
        this._items.Add(item);
    }

    // A repeated key keeps its first place and takes its last value, as jq's object does
    public void Set(string name, JqValue value)
    {
        JqProperty property = new(Name: name, Value: value);

        if (this._places.TryGetValue(key: name, value: out int place))
        {
            this._properties[place] = property;

            return;
        }

        this._places.Add(key: name, value: this._properties.Count);
        this._properties.Add(property);
    }

    public JqValue ToValue()
    {
        return this.Kind == JqParseFrameKind.ARRAY
            ? JqValue.FromArray(this._items)
            : JqValue.FromObject(this._properties);
    }
}
