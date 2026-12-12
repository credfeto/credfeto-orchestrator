using System.Collections.Generic;

namespace Credfeto.Orchestrator.Jq;

// One run of a jq program over one input text, adding what it prints to the output as it goes; a JqException is jq's
// error, which ends the run with what was printed before it kept
public delegate void JqProgram(JqValue input, ICollection<string> output);
