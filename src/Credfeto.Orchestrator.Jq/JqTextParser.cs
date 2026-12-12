using System;
using System.Buffers;
using System.Collections.Generic;

namespace Credfeto.Orchestrator.Jq;

// jq 1.8.2's parser (jv_parse.c without --stream or --seq), a byte at a time: scan, parse_token, check_literal and
// found_string. The texts it completes are kept; at the first error it stops. Like jq, it completes a top-level number,
// true, false, null or nan when the character after it arrives, and that same character can raise an error (1, or
// true}), which loses the value.
internal sealed class JqTextParser
{
    private const int MAXIMUM_DEPTH = 10000;

    private readonly List<JqParseFrame> _stack = [];
    private readonly ArrayBufferWriter<byte> _token = new();
    private readonly List<JqValue> _values = [];
    private JqValue? _next;
    private JqParserState _state = JqParserState.NORMAL;

    private JqParseFrame? Top => this._stack.Count == 0 ? null : this._stack[^1];

    public JqInput Read(ReadOnlySpan<byte> bytes)
    {
        try
        {
            foreach (byte current in bytes)
            {
                this.Scan(current);
            }

            this.Finish();

            return new(Values: this._values, Complete: true);
        }
        catch (JqException)
        {
            return new(Values: this._values, Complete: false);
        }
    }

    private void Scan(byte current)
    {
        if (this._state == JqParserState.NORMAL)
        {
            this.ScanNormal(current);

            return;
        }

        if (current == '"' && this._state == JqParserState.STRING)
        {
            this.Value(JqValue.FromString(JqStringToken.Decode(this._token.WrittenSpan)));
            this._token.ResetWrittenCount();
            this._state = JqParserState.NORMAL;
            this.Complete(this.TakeDone());

            return;
        }

        this.AddToToken(current);
        this._state =
            current == '\\' && this._state == JqParserState.STRING ? JqParserState.STRING_ESCAPE : JqParserState.STRING;
    }

    private void ScanNormal(byte current)
    {
        JqValue? done = null;
        bool literal =
            current is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)'"') && !IsStructure(current);

        if (!literal)
        {
            this.CheckLiteral();
            done = this.TakeDone();
        }

        if (literal)
        {
            this.AddToToken(current);
        }
        else if (current == '"')
        {
            this._state = JqParserState.STRING;
        }
        else if (IsStructure(current))
        {
            // A value completed by this character is lost when the character is an error
            this.Structure(current);
        }

        this.Complete(done ?? this.TakeDone());
    }

    private static bool IsStructure(byte current)
    {
        return current is (byte)'[' or (byte)',' or (byte)']' or (byte)'{' or (byte)':' or (byte)'}';
    }

    // The end of the input: an open string, a literal that is not one, or an open array or object fails
    private void Finish()
    {
        if (this._state != JqParserState.NORMAL)
        {
            throw new JqException("Unfinished string at EOF");
        }

        this.CheckLiteral();

        if (this._stack.Count != 0)
        {
            throw new JqException("Unfinished JSON term at EOF");
        }

        this.Complete(this.TakeDone());
    }

    private void Complete(JqValue? done)
    {
        if (done is not null)
        {
            this._values.Add(done);
        }
    }

    private void AddToToken(byte current)
    {
        this._token.GetSpan(1)[0] = current;
        this._token.Advance(1);
    }

    // check_literal: the literal gathered so far, if any, becomes the next value
    private void CheckLiteral()
    {
        if (this._token.WrittenCount == 0)
        {
            return;
        }

        this.Value(JqLiteral.Read(this._token.WrittenSpan));
        this._token.ResetWrittenCount();
    }

    // check_done: a complete value outside any array or object is a text
    private JqValue? TakeDone()
    {
        if (this._stack.Count != 0 || this._next is null)
        {
            return null;
        }

        JqValue done = this._next;
        this._next = null;

        return done;
    }

    private void Value(JqValue value)
    {
        if (this._next is not null)
        {
            throw new JqException("Expected separator between values");
        }

        this._next = value;
    }

    // parse_token
    private void Structure(byte current)
    {
        switch (current)
        {
            case (byte)'[':
                this.Open(JqParseFrame.Array());

                break;
            case (byte)'{':
                this.Open(JqParseFrame.Object());

                break;
            case (byte)':':
                this.Key();

                break;
            case (byte)',':
                this.Separator();

                break;
            case (byte)']':
                this.CloseArray();

                break;
            default:
                this.CloseObject();

                break;
        }
    }

    private void Open(JqParseFrame frame)
    {
        if (this._stack.Count >= MAXIMUM_DEPTH)
        {
            throw new JqException("Exceeds depth limit for parsing");
        }

        if (this._next is not null)
        {
            throw new JqException("Expected separator between values");
        }

        this._stack.Add(frame);
    }

    private void Key()
    {
        JqValue key = this._next ?? throw new JqException("Expected string key before ':'");

        if (this.Top?.Kind != JqParseFrameKind.OBJECT)
        {
            throw new JqException("':' not as part of an object");
        }

        if (key.Kind != JqKind.TEXT)
        {
            throw new JqException("Object keys must be strings");
        }

        this._stack.Add(JqParseFrame.Key(key.Text));
        this._next = null;
    }

    private void Separator()
    {
        JqValue value = this._next ?? throw new JqException("Expected value before ','");
        JqParseFrame top = this.Top ?? throw new JqException("',' not as part of an object or array");

        switch (top.Kind)
        {
            case JqParseFrameKind.ARRAY:
                top.Add(value);

                break;
            case JqParseFrameKind.KEY:
                this.SetProperty(key: top, value: value);

                break;
            default:
                throw new JqException("Objects must consist of key:value pairs");
        }

        this._next = null;
    }

    private void CloseArray()
    {
        JqParseFrame top = this.Top is { Kind: JqParseFrameKind.ARRAY } array
            ? array
            : throw new JqException("Unmatched ']'");

        if (this._next is not null)
        {
            top.Add(this._next);
        }
        else if (!top.IsEmpty)
        {
            throw new JqException("Expected another array element");
        }

        this._next = this.Pop().ToValue();
    }

    private void CloseObject()
    {
        JqParseFrame top = this.Top ?? throw new JqException("Unmatched '}'");

        if (this._next is not null)
        {
            if (top.Kind != JqParseFrameKind.KEY)
            {
                throw new JqException("Objects must consist of key:value pairs");
            }

            this.SetProperty(key: top, value: this._next);
        }
        else if (top.Kind != JqParseFrameKind.OBJECT)
        {
            throw new JqException("Unmatched '}'");
        }
        else if (!top.IsEmpty)
        {
            throw new JqException("Expected another key-value pair");
        }

        this._next = this.Pop().ToValue();
    }

    // The key on top of the stack takes the value in the object under it, and is popped
    private void SetProperty(JqParseFrame key, JqValue value)
    {
        this.Pop();
        JqParseFrame owner = this.Top ?? throw new JqException("Objects must consist of key:value pairs");
        owner.Set(name: key.Name, value: value);
    }

    private JqParseFrame Pop()
    {
        JqParseFrame top = this._stack[^1];
        this._stack.RemoveAt(this._stack.Count - 1);

        return top;
    }
}
