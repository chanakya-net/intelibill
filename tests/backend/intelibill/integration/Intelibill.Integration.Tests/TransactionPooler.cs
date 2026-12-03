using System.Text;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Intelibill.Integration.Tests;

/// <summary>
/// PgBouncer in transaction mode in front of the suite's PostgreSQL server. In that mode a server session is lent
/// to a client for one transaction only, so two requests share sessions statement by statement; with one server
/// connection every statement of every request runs on the same session. The pooler is installed from the Alpine
/// package repository into the PostgreSQL image the suite already uses, because there is no official PgBouncer image.
/// </summary>
internal sealed class TransactionPooler : IAsyncDisposable
{
    private const int Port = 6432;
    private const string Directory = "/tmp/pooler";

    private const string Start =
        "for attempt in 1 2 3; do apk add --no-cache pgbouncer >/dev/null 2>&1 && break; sleep 2; done; " +
        "exec pgbouncer -u postgres " + Directory + "/pgbouncer.ini";

    private readonly IContainer _container;

    private TransactionPooler(IContainer container) => _container = container;

    public string Host => _container.Hostname;

    public int MappedPort => _container.GetMappedPublicPort(Port);

    public static async Task<TransactionPooler> StartAsync(string serverAddress, string user, string password, int serverConnections)
    {
        var settings = $"""
            [databases]
            * = host={serverAddress} port=5432
            [pgbouncer]
            listen_addr = 0.0.0.0
            listen_port = {Port}
            auth_type = plain
            auth_file = {Directory}/userlist.txt
            pool_mode = transaction
            default_pool_size = {serverConnections}
            max_client_conn = 500
            ignore_startup_parameters = extra_float_digits,options
            """;
        var container = new ContainerBuilder("postgres:17-alpine")
            .WithEntrypoint("/bin/sh", "-c")
            .WithCommand(Start)
            .WithResourceMapping(Encoding.UTF8.GetBytes(settings), FilePath.Of(Directory + "/pgbouncer.ini"))
            .WithResourceMapping(
                Encoding.UTF8.GetBytes($"\"{user}\" \"{password}\"\n"),
                FilePath.Of(Directory + "/userlist.txt"))
            .WithPortBinding(Port, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(Port))
            .Build();
        await container.StartAsync();
        return new TransactionPooler(container);
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
