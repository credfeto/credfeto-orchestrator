namespace Credfeto.Orchestrator.Jq;

// Where jq's parser is: between tokens or in a literal, in a string, or just after a backslash in a string
internal enum JqParserState
{
    NORMAL,
    STRING,
    STRING_ESCAPE,
}
