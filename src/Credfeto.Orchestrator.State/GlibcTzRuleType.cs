namespace Credfeto.Orchestrator.State;

// tz_rule's type: J0 counts the day of the year from 0 with the leap day, J1 from 1 without it, M is Mm.n.d
public enum GlibcTzRuleType
{
    J0,
    J1,
    M,
}
