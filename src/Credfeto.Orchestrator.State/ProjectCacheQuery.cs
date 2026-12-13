using System.Diagnostics;

namespace Credfeto.Orchestrator.State;

// What load_project_cache checks the cache against: REPO_FULL, PROJECT_CACHE_VERSION, and PROJECT_CACHE_TTL and the
// clock as bash's arithmetic evaluated them
[DebuggerDisplay("Repository={Repository}, Ttl={Ttl}, Now={Now}")]
internal sealed record ProjectCacheQuery(string Repository, string CacheVersion, long Ttl, long Now);
