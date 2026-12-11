using System.Text;
using Intelibill.Application.Common.Storage;
using Intelibill.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace Intelibill.Infrastructure.Services.Storage;

internal sealed class LocalFilesystemTenantFileStore : ITenantFileStore
{
    private const string DefaultContentType = "application/octet-stream";
    private const string ContentTypeSuffix = ".content-type";
    private const int BufferSize = 65536;

    private readonly string _rootFullPath;
    private readonly string _rootPrefix;

    public LocalFilesystemTenantFileStore(IOptions<FileStorageOptions> options)
        : this(options.Value.ResolveLocalRootPath())
    {
    }

    internal LocalFilesystemTenantFileStore(string rootPath)
    {
        _rootFullPath = Path.GetFullPath(rootPath);
        _rootPrefix = _rootFullPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootFullPath
            : _rootFullPath + Path.DirectorySeparatorChar;
    }

    public Task<Stream> OpenWriteAsync(
        Guid shopId,
        string key,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetPath = ResolveValidatedPath(shopId, key);
        var normalizedType = NormalizeContentType(contentType);
        var tempPath = CreateTempSiblingPath(targetPath);

        Stream stream = new AtomicLocalFileWriteStream(tempPath, targetPath, normalizedType);
        return Task.FromResult(stream);
    }

    public async Task WriteAsync(
        Guid shopId,
        string key,
        Stream content,
        string contentType,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        var targetPath = ResolveValidatedPath(shopId, key);
        var normalizedType = NormalizeContentType(contentType);
        var tempPath = CreateTempSiblingPath(targetPath);

        try
        {
            await using (var destination = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous))
            {
                await content.CopyToAsync(destination, BufferSize, cancellationToken);
                await destination.FlushAsync(cancellationToken);
            }

            CommitAtomicFile(tempPath, targetPath, normalizedType);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public async Task<TenantFileReadResult?> OpenReadAsync(
        Guid shopId,
        string key,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetPath = ResolveValidatedPath(shopId, key);
        if (!File.Exists(targetPath))
        {
            return null;
        }

        FileStream stream;
        try
        {
#pragma warning disable CA2000 // The read result owns the stream on success. The failure path disposes it.
            stream = new FileStream(
                targetPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                BufferSize,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
#pragma warning restore CA2000
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }

        try
        {
            var contentType = await ReadContentTypeAsync(targetPath, cancellationToken);
            return new TenantFileReadResult(stream, contentType, stream.Length);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }
    }

    public Task DeleteAsync(
        Guid shopId,
        string key,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var targetPath = ResolveValidatedPath(shopId, key);
        TryDeleteFile(targetPath);
        TryDeleteFile(targetPath + ContentTypeSuffix);
        return Task.CompletedTask;
    }

    private string ResolveValidatedPath(Guid shopId, string key)
    {
        TenantFileKeys.Validate(shopId, key);
        var relative = key.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.GetFullPath(Path.Combine(_rootFullPath, relative));
        if (!fullPath.StartsWith(_rootPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Resolved storage path escapes configured root directory.");
        }

        return fullPath;
    }

    private static string CreateTempSiblingPath(string targetPath)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        return $"{targetPath}.{Guid.NewGuid():N}.tmp";
    }

    private static void CommitAtomicFile(string tempPath, string targetPath, string contentType)
    {
        var sidecarTempPath = $"{targetPath}.{Guid.NewGuid():N}.ct.tmp";
        var sidecarTargetPath = targetPath + ContentTypeSuffix;
        try
        {
            File.WriteAllText(sidecarTempPath, contentType, Encoding.UTF8);
            File.Move(sidecarTempPath, sidecarTargetPath, overwrite: true);
            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(sidecarTempPath);
            throw;
        }
    }

    private static async Task<string> ReadContentTypeAsync(string targetPath, CancellationToken cancellationToken)
    {
        var sidecarPath = targetPath + ContentTypeSuffix;
        if (!File.Exists(sidecarPath))
        {
            return DefaultContentType;
        }

        try
        {
            var text = await File.ReadAllTextAsync(sidecarPath, Encoding.UTF8, cancellationToken);
            return NormalizeContentType(text);
        }
        catch (FileNotFoundException)
        {
            return DefaultContentType;
        }
    }

    private static string NormalizeContentType(string? contentType) =>
        string.IsNullOrWhiteSpace(contentType) ? DefaultContentType : contentType.Trim();

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class AtomicLocalFileWriteStream : Stream
    {
        private readonly FileStream _inner;
        private readonly string _tempPath;
        private readonly string _targetPath;
        private readonly string _contentType;
        private bool _faulted;
        private bool _disposed;

        public AtomicLocalFileWriteStream(string tempPath, string targetPath, string contentType)
        {
            _tempPath = tempPath;
            _targetPath = targetPath;
            _contentType = contentType;
            _inner = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                BufferSize,
                FileOptions.Asynchronous);
        }

        public override bool CanRead => false;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => true;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush()
        {
            try
            {
                _inner.Flush();
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            try
            {
                await _inner.FlushAsync(cancellationToken);
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            _inner.Seek(offset, origin);

        public override void SetLength(long value) =>
            _inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            try
            {
                _inner.Write(buffer, offset, count);
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            try
            {
                _inner.Write(buffer);
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }

        public override async Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            try
            {
                await _inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            try
            {
                await _inner.WriteAsync(buffer, cancellationToken);
            }
            catch
            {
                _faulted = true;
                throw;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (disposing)
            {
                _inner.Dispose();
                FinalizeCommitOrCleanup();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await _inner.DisposeAsync();
            FinalizeCommitOrCleanup();
            await base.DisposeAsync();
        }

        private void FinalizeCommitOrCleanup()
        {
            if (_faulted)
            {
                TryDeleteFile(_tempPath);
                return;
            }

            try
            {
                CommitAtomicFile(_tempPath, _targetPath, _contentType);
            }
            catch
            {
                TryDeleteFile(_tempPath);
                throw;
            }
        }
    }
}
