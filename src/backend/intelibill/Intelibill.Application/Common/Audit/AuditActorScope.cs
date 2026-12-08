namespace Intelibill.Application.Common.Audit;

/// <summary>
/// Scoped stack of explicit audit actor overrides. Supports nested scopes and restores the
/// previous actor on dispose so background workers, offline sync flows, and internal callbacks
/// always record the right <see cref="AuditActorKind"/>.
/// </summary>
public sealed class AuditActorScope : IAuditActorScope
{
    private readonly Stack<AuditActor> _actors = new();

    public AuditActor? CurrentActor => _actors.Count > 0 ? _actors.Peek() : null;

    public IDisposable UseActor(AuditActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);
        _actors.Push(actor);
        return new PopOnDispose(_actors, actor);
    }

    public IDisposable UseWorker(string workerName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workerName);
        return UseActor(new AuditActor(AuditActorKind.System, null, workerName.Trim(), null));
    }

    public IDisposable UseDevice(Guid? userId, string? role, string deviceId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceId);
        return UseActor(new AuditActor(AuditActorKind.Device, userId, role, deviceId.Trim()));
    }

    public IDisposable UseService(string serviceName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceName);
        return UseActor(new AuditActor(AuditActorKind.Service, null, serviceName.Trim(), null));
    }

    private sealed class PopOnDispose(Stack<AuditActor> stack, AuditActor expected) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (stack.Count > 0 && ReferenceEquals(stack.Peek(), expected))
            {
                stack.Pop();
            }
        }
    }
}
