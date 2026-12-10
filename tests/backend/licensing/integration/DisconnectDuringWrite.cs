using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Integration.Tests;

/// <summary>
/// Drops the caller's connection at the moment a store's durable write starts, as a client that disconnects mid-request
/// does: the request is aborted, so its <c>RequestAborted</c> token is cancelled, and the write then runs with whatever
/// token the route gave it. Installed over one store registration; fires once per <see cref="Arm"/>.
/// </summary>
internal sealed class DisconnectDuringWrite
{
    private int _armed;
    private int _disconnects;
    private Task _write = Task.CompletedTask;

    /// <summary>How many requests were dropped at the write.</summary>
    internal int Disconnects => Volatile.Read(ref _disconnects);

    /// <summary>
    /// Waits for the dropped request's write call to finish, whether it failed or succeeded. A transaction around it
    /// can still be committing afterwards.
    /// </summary>
    internal async Task WriteSettledAsync() => await Volatile.Read(ref _write).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);

    /// <summary>The next call of the write drops its request.</summary>
    internal void Arm() => Volatile.Write(ref _armed, 1);

    /// <summary>Wraps the last registration of <typeparamref name="TStore"/>; <paramref name="write"/> names the durable write.</summary>
    internal void Install<TStore>(IServiceCollection services, string write) where TStore : class
    {
        var original = services.Last(descriptor => descriptor.ServiceType == typeof(TStore) && !descriptor.IsKeyedService);
        services.Remove(original);
        services.AddHttpContextAccessor();
        services.Add(ServiceDescriptor.Describe(typeof(TStore), provider => WriteInterceptor<TStore>.Wrap(
            Create<TStore>(provider, original), write, this, provider.GetRequiredService<IHttpContextAccessor>()),
            original.Lifetime));
    }

    private object? Disconnect(IHttpContextAccessor http, Func<object?> write)
    {
        if (Interlocked.Exchange(ref _armed, 0) == 0)
            return write();
        var context = http.HttpContext ?? throw new InvalidOperationException("The write ran outside a request.");
        context.Abort();
        Interlocked.Increment(ref _disconnects);
        var result = write();
        if (result is Task task)
            Volatile.Write(ref _write, task);
        return result;
    }

    private static TStore Create<TStore>(IServiceProvider provider, ServiceDescriptor original) where TStore : class =>
        (TStore)(original.ImplementationFactory?.Invoke(provider)
            ?? ActivatorUtilities.CreateInstance(provider, original.ImplementationType!));

    /// <summary>Forwards every call to the real store, dropping the request first when the armed write starts.</summary>
    [SuppressMessage("Performance", "CA1852", Justification = "DispatchProxy derives the proxy type from this class.")]
    internal class WriteInterceptor<TStore> : DispatchProxy where TStore : class
    {
        private TStore _inner = null!;
        private string _write = "";
        private DisconnectDuringWrite _gate = null!;
        private IHttpContextAccessor _http = null!;

        internal static TStore Wrap(TStore inner, string write, DisconnectDuringWrite gate, IHttpContextAccessor http)
        {
            var proxy = DispatchProxy.Create<TStore, WriteInterceptor<TStore>>();
            var interceptor = (WriteInterceptor<TStore>)(object)proxy;
            interceptor._inner = inner;
            interceptor._write = write;
            interceptor._gate = gate;
            interceptor._http = http;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            object? Forward() => targetMethod.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);
            return targetMethod.Name == _write ? _gate.Disconnect(_http, Forward) : Forward();
        }
    }
}
