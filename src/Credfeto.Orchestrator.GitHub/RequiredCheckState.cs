using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// The required checks of a pull request on its head commit: how many have not reported (no check run and no status),
// how many have, and how many check runs on the head commit are still running
[DebuggerDisplay("NotReported={NotReported}, Reported={Reported}, Running={Running}")]
public sealed record RequiredCheckState(int NotReported, int Reported, int Running);
