using System.Diagnostics;

namespace Credfeto.Orchestrator.Run;

// The owner whose digest DigestSender sends, the run's values and .env settings, and today as date +%Y-%m-%d printed it
[DebuggerDisplay("Owner={Owner}, Today={Today}")]
internal sealed record DigestDay(string Owner, StartUpValues Values, EnvSettings Settings, string Today)
{
    // The owner's directory in the state directory, which holds the digest marker and the session-denials files
    public string Directory => this.Values.StateDirectory + "/" + this.Owner;
}
