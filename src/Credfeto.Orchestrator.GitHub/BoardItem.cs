using System.Diagnostics;

namespace Credfeto.Orchestrator.GitHub;

// A card on a repository's Workflow board that has a Status: an issue or pull request of Repository (owner/name)
[DebuggerDisplay("PullRequest={PullRequest}, Repository={Repository}, Number={Number}, State={State}")]
public sealed record BoardItem(bool PullRequest, string Repository, int Number, string State);
