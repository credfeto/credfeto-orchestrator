using System;
using System.ComponentModel;

namespace Credfeto.Orchestrator.Prompts;

// The prompt could not be built (a template is missing or broken, or a record breaks its contract), so lib/prompts
// skips the item for this tick
[Description("The prompt could not be built")]
public sealed partial class PromptException : Exception;
