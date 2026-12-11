using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Entities;

public sealed class ExportJob : BaseEntity
{
    public const int MaxOperationKeyLength = 128;
    public const int MaxStorageKeyLength = 120;
    public const int MaxFileNameLength = 200;
    public const int MaxContentTypeLength = 120;
    public const int MaxErrorCodeLength = 120;
    public const int MaxErrorMessageLength = 500;

    private ExportJob()
    {
    }

    public Guid ShopId { get; private set; }
    public ExportJobKind Kind { get; private set; }
    public ExportJobState State { get; private set; }
    public string OperationKey { get; private set; } = string.Empty;
    public string ParametersJson { get; private set; } = "{}";
    public Guid RequestedBy { get; private set; }
    public int AttemptCount { get; private set; }
    public DateTimeOffset? LeaseExpiresAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? CompletedAt { get; private set; }
    public DateTimeOffset? ExpiresAt { get; private set; }
    public string? StorageKey { get; private set; }
    public string? FileName { get; private set; }
    public string? ContentType { get; private set; }
    public long? SizeBytes { get; private set; }
    public string? ContentSha256 { get; private set; }
    public string? ResultMetadataJson { get; private set; }
    public string? ErrorCode { get; private set; }
    public string? ErrorMessage { get; private set; }
    public uint Version { get; private set; }

    public static ExportJob Queue(
        Guid shopId,
        ExportJobKind kind,
        string operationKey,
        string parametersJson,
        Guid requestedBy,
        DateTimeOffset now)
    {
        if (shopId == Guid.Empty)
        {
            throw new ArgumentException("Shop identifier must not be empty.", nameof(shopId));
        }

        if (requestedBy == Guid.Empty)
        {
            throw new ArgumentException("Requester identifier must not be empty.", nameof(requestedBy));
        }

        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Unsupported export job kind.");
        }

        var trimmedKey = operationKey?.Trim() ?? string.Empty;
        if (trimmedKey.Length == 0 || trimmedKey.Length > MaxOperationKeyLength)
        {
            throw new ArgumentException(
                $"Operation key must be between 1 and {MaxOperationKeyLength} characters.",
                nameof(operationKey));
        }

        if (string.IsNullOrWhiteSpace(parametersJson))
        {
            throw new ArgumentException("Parameters JSON must not be empty.", nameof(parametersJson));
        }

        return new ExportJob
        {
            Id = Guid.NewGuid(),
            ShopId = shopId,
            Kind = kind,
            State = ExportJobState.Queued,
            OperationKey = trimmedKey,
            ParametersJson = parametersJson,
            RequestedBy = requestedBy,
            AttemptCount = 0,
            CreatedAt = now,
        };
    }

    public bool TryClaim(DateTimeOffset now, DateTimeOffset leaseExpiresAt, int maxAttempts)
    {
        if (leaseExpiresAt <= now)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseExpiresAt), "Lease expiry must be after claim time.");
        }

        if (maxAttempts < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxAttempts), "Maximum attempts must be at least 1.");
        }

        var isClaimable = State == ExportJobState.Queued
            || (State == ExportJobState.Running && LeaseExpiresAt.HasValue && LeaseExpiresAt.Value <= now);

        if (!isClaimable || AttemptCount >= maxAttempts)
        {
            return false;
        }

        State = ExportJobState.Running;
        AttemptCount++;
        StartedAt ??= now;
        LeaseExpiresAt = leaseExpiresAt;
        UpdatedAt = now;
        return true;
    }

    public bool HasExpiredLeaseWithExhaustedAttempts(DateTimeOffset now, int maxAttempts) =>
        State == ExportJobState.Running
        && LeaseExpiresAt.HasValue
        && LeaseExpiresAt.Value <= now
        && AttemptCount >= maxAttempts;

#pragma warning disable IB1004 // Preserve domain call sites, named arguments and default values.
    public void Complete(
        string storageKey,
        string fileName,
        string contentType,
        long sizeBytes,
        string contentSha256,
        string? resultMetadataJson,
        DateTimeOffset completedAt,
        DateTimeOffset expiresAt)
#pragma warning restore IB1004
    {
        if (State != ExportJobState.Running)
        {
            throw new InvalidOperationException($"Cannot complete export job from state '{State}'.");
        }

        if (string.IsNullOrWhiteSpace(storageKey) || storageKey.Length > MaxStorageKeyLength)
        {
            throw new ArgumentException("Storage key is invalid.", nameof(storageKey));
        }

        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > MaxFileNameLength)
        {
            throw new ArgumentException("File name is invalid.", nameof(fileName));
        }

        if (string.IsNullOrWhiteSpace(contentType) || contentType.Length > MaxContentTypeLength)
        {
            throw new ArgumentException("Content type is invalid.", nameof(contentType));
        }

        if (sizeBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sizeBytes), "File size cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(contentSha256) || contentSha256.Length != 64)
        {
            throw new ArgumentException("SHA-256 digest must be 64 hex characters.", nameof(contentSha256));
        }

        State = ExportJobState.Completed;
        StorageKey = storageKey;
        FileName = fileName;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        ContentSha256 = contentSha256.ToLowerInvariant();
        ResultMetadataJson = resultMetadataJson;
        CompletedAt = completedAt;
        ExpiresAt = expiresAt;
        LeaseExpiresAt = null;
        ErrorCode = null;
        ErrorMessage = null;
        UpdatedAt = completedAt;
    }

    public void Fail(string errorCode, string errorMessage, DateTimeOffset failedAt)
    {
        if (State is not (ExportJobState.Queued or ExportJobState.Running))
        {
            throw new InvalidOperationException($"Cannot fail export job from state '{State}'.");
        }

        if (string.IsNullOrWhiteSpace(errorCode))
        {
            throw new ArgumentException("Error code is required.", nameof(errorCode));
        }

        var trimmedCode = errorCode.Trim();
        var trimmedMessage = (errorMessage ?? string.Empty).Trim();
        State = ExportJobState.Failed;
        ErrorCode = trimmedCode.Length > MaxErrorCodeLength
            ? trimmedCode[..MaxErrorCodeLength]
            : trimmedCode;
        ErrorMessage = trimmedMessage.Length > MaxErrorMessageLength
            ? trimmedMessage[..MaxErrorMessageLength]
            : trimmedMessage;
        CompletedAt = failedAt;
        LeaseExpiresAt = null;
        UpdatedAt = failedAt;
    }

    public void RequeueForRetry(DateTimeOffset now)
    {
        if (State != ExportJobState.Running)
        {
            throw new InvalidOperationException($"Cannot requeue export job from state '{State}'.");
        }

        State = ExportJobState.Queued;
        LeaseExpiresAt = null;
        UpdatedAt = now;
    }

    /// <summary>
    /// Returns a running job to the queue when its worker stops for shutdown, giving back the attempt
    /// the claim took: the export itself did not fail, so a deployment must not count towards the limit.
    /// </summary>
    public void ReleaseClaim(DateTimeOffset now)
    {
        if (State != ExportJobState.Running)
        {
            throw new InvalidOperationException($"Cannot release export job from state '{State}'.");
        }

        State = ExportJobState.Queued;
        AttemptCount = Math.Max(0, AttemptCount - 1);
        LeaseExpiresAt = null;
        UpdatedAt = now;
    }

    public void MarkExpired(DateTimeOffset now)
    {
        if (State != ExportJobState.Completed)
        {
            throw new InvalidOperationException($"Cannot expire export job from state '{State}'.");
        }

        State = ExportJobState.Expired;
        StorageKey = null;
        UpdatedAt = now;
    }

    public bool CanDownloadAt(DateTimeOffset now) =>
        State == ExportJobState.Completed
        && !string.IsNullOrWhiteSpace(StorageKey)
        && (!ExpiresAt.HasValue || ExpiresAt.Value > now);
}
