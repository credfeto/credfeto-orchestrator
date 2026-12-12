namespace Credfeto.Orchestrator.Jq;

// How jq holds a number: a decimal literal (tonumber's), an infinite literal, or a double (arithmetic, length, nan)
public enum JqDecimalForm
{
    LITERAL,
    INFINITY,
    NATIVE,
}
