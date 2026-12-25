using Memory.Domain;
using Memory.Tenancy;

namespace Memory.Mcp.Stdio;

internal sealed class FixedTenantContext(TenantScope scope) : ITenantContext
{
    public TenantScope? Current => scope;
    public TenantScope Require() => scope;
    public IDisposable BeginScope(TenantScope newScope) =>
        newScope == scope ? SameScope.Instance :
            throw new InvalidOperationException("The stdio server cannot switch projects.");

    // Background services re-enter the project that queued the work.
    private sealed class SameScope : IDisposable
    {
        public static SameScope Instance { get; } = new();
        public void Dispose() { }
    }
}
