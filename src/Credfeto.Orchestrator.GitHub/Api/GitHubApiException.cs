using System;
using System.ComponentModel;

namespace Credfeto.Orchestrator.GitHub.Api;

[Description("The GitHub API call failed")]
public sealed partial class GitHubApiException : Exception;
