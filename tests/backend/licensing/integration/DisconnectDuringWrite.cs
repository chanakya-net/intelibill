using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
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
    private RequestWrite? _request;
    private int _writeCalls;

    internal int WriteCalls => Volatile.Read(ref _writeCalls);

    /// <summary>How many requests were dropped at the write.</summary>
    internal int Disconnects => Volatile.Read(ref _disconnects);

    /// <summary>Wait for both the write and its request pipeline, including transaction commit/rollback.</summary>
    internal async Task WriteSettledAsync()
    {
        var request = Volatile.Read(ref _request) ?? throw new InvalidOperationException("No disconnect was armed.");
        await Task.WhenAll(request.WriteFinished.Task, request.PipelineFinished.Task).WaitAsync(TimeSpan.FromSeconds(30));
    }

    /// <summary>Publish the completion promises before a client can observe the disconnect.</summary>
    internal void Arm()
    {
        Volatile.Write(ref _request, new RequestWrite());
        Volatile.Write(ref _armed, 1);
    }

    /// <summary>Wraps the last registration of <typeparamref name="TStore"/>; <paramref name="write"/> names the durable write.</summary>
    internal void Install<TStore>(IServiceCollection services, string write) where TStore : class
    {
        var original = services.Last(descriptor => descriptor.ServiceType == typeof(TStore) && !descriptor.IsKeyedService);
        services.Remove(original);
        services.AddHttpContextAccessor();
        services.AddSingleton<IStartupFilter>(new RequestCompletionFilter(this));
        services.Add(ServiceDescriptor.Describe(
            typeof(TStore),
            provider => WriteInterceptor<TStore>.Wrap(

            Create<TStore>(provider, original),
            write,
            this,
            provider.GetRequiredService<IHttpContextAccessor>()),
            original.Lifetime));
    }

    private object? Disconnect(
        IHttpContextAccessor http,
        Func<object?> write)
    {
        Interlocked.Increment(ref _writeCalls);
        if (Interlocked.Exchange(ref _armed, 0) == 0)
        {
            return write();
        }

        var context = http.HttpContext ?? throw new InvalidOperationException("The write ran outside a request.");
        var request = Volatile.Read(ref _request)!;
        context.Items[this] = request;
        // Aborting can resume the client before this thread continues.
        Interlocked.Increment(ref _disconnects);
        context.Abort();
        try
        {
            var result = write();
            if (result is Task task)
            {
                _ = SettleAsync(task, request);
            }
            else
            {
                request.WriteFinished.SetResult();
            }

            return result;
        }
        catch
        {
            request.WriteFinished.TrySetResult();
            throw;
        }
    }

    private static async Task SettleAsync(
        Task write,
        RequestWrite request)
    {
        await write.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        request.WriteFinished.TrySetResult();
    }

    private sealed class RequestWrite
    {
        internal TaskCompletionSource WriteFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource PipelineFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class RequestCompletionFilter(DisconnectDuringWrite gate) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, pipeline) =>
            {
                try
                {
                    await pipeline(context);
                }
                finally
                {
                    if (context.Items.TryGetValue(gate, out var value) && value is RequestWrite request)
                    {
                        request.PipelineFinished.TrySetResult();
                    }
                }
            });
            next(app);
        };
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

        internal static TStore Wrap(
            TStore inner,
            string write,
            DisconnectDuringWrite gate,
            IHttpContextAccessor http)
        {
            var proxy = DispatchProxy.Create<TStore, WriteInterceptor<TStore>>();
            var interceptor = (WriteInterceptor<TStore>)(object)proxy;
            interceptor._inner = inner;
            interceptor._write = write;
            interceptor._gate = gate;
            interceptor._http = http;
            return proxy;
        }

        protected override object? Invoke(
            MethodInfo? targetMethod,
            object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            object? Forward() => targetMethod.Invoke(_inner, BindingFlags.DoNotWrapExceptions, null, args, null);
            return targetMethod.Name == _write ? _gate.Disconnect(_http, Forward) : Forward();
        }
    }
}
