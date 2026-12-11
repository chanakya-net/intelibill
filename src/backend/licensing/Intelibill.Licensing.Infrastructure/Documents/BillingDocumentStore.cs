using System.Linq.Expressions;
using Intelibill.Licensing.Infrastructure.Data.Records;
using Intelibill.Licensing.Application.Documents;
using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Licensing.Infrastructure.Documents;

internal sealed class BillingDocumentStore(LicensingDbContext db) : IBillingDocumentStore
{

    public async Task<BillingDocumentVersionView[]> ListAsync(
        Guid account,
        Guid order,
        int? beforeVersion,
        int limit,
        CancellationToken ct)
    {
        var query = Rows(account)
            .Where(row => row.OrderId == order);
        if (beforeVersion is { } cursor)
        {
            query = query
                .Where(row => row.VersionNumber < cursor);
        }

        var rows = await query
            .OrderByDescending(row => row.VersionNumber)
            .ThenBy(row => row.VersionId)
            .Take(limit)
            .Select(Projection)
            .ToListAsync(ct);
        return rows
            .Select(row => row.ToView()).ToArray();
    }

    public async Task<BillingDocumentVersionView?> FindVersionAsync(
        Guid account,
        Guid order,
        Guid version,
        CancellationToken ct) =>
        (await Rows(account)
        .Where(row => row.OrderId == order
            && row.VersionId == version)
        .Select(Projection)
        .SingleOrDefaultAsync(ct))?.ToView();

    public async Task<BillingDocumentVersionView?> FindLatestAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        (await Rows(account)
        .Where(row => row.OrderId == order)
        .OrderByDescending(row => row.VersionNumber)
        .ThenBy(row => row.VersionId)
        .Select(Projection)
        .FirstOrDefaultAsync(ct))?.ToView();

    public async Task<StoredBillingDocumentContent?> FindContentAsync(
        Guid account,
        Guid order,
        Guid version,
        CancellationToken ct)
    {
        var row = await db.Set<BillingDocumentVersionRecord>()
            .AsNoTracking()
            .Where(
                persistedRow => ((persistedRow.AccountId == account
                && persistedRow.OrderId == order)
                && persistedRow.VersionId == version))
            .Select(
                persistedRow => new DocumentContentRow(
                persistedRow.AccountId,
                persistedRow.OrderId,
                persistedRow.DocumentId,
                persistedRow.VersionId,
                (int)persistedRow.VersionNumber,
                (Guid?)persistedRow.SupersedesVersionId,
                persistedRow.Kind,
                persistedRow.FileName,
                persistedRow.MediaType,
                (int)persistedRow.ByteLength,
                persistedRow.ContentSha256,
                persistedRow.IssuerName,
                persistedRow.IssuerReference,
                persistedRow.IssuedOn,
                persistedRow.OperationKey,
                persistedRow.AdminId,
                persistedRow.MfaVerifiedAt,
                persistedRow.UploadedAt,
                persistedRow.SupersessionReason,
                persistedRow.Content))
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.ToView(), row.Content);
    }

    public async Task<StoredBillingDocument?> FindOperationAsync(Guid account, Guid key, CancellationToken ct)
    {
        var row = await Rows(account)
            .Where(item => item.OperationKey == key)
            .Select(Projection)
            .SingleOrDefaultAsync(ct);
        return row is null ? null : new(row.ToView(), row.PayloadHash);
    }

    public Task<int> CountConfirmationsAsync(
        Guid account,
        Guid order,
        CancellationToken ct) =>
        db.Set<PaymentConfirmationRecord>()
        .AsNoTracking()
        .Where(
            persistedRow => (persistedRow.AccountId == account
            && persistedRow.OrderId == order))
        .CountAsync(ct);

    public async Task<bool> InsertAsync(StoredBillingDocument document, Guid session, byte[] content, CancellationToken ct)
    {
        var view = document.View;
        // Raw SQL reason: PostgreSQL ON CONFLICT keeps the claim atomic without a unique violation aborting the caller transaction.
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO public.billing_document_versions
                (account_id, order_id, document_id, version_id, version_number, supersedes_version_id, kind, file_name,
                 media_type, byte_length, content_sha256, content, issuer_name, issuer_reference, issued_on,
                 operation_key, payload_hash, admin_id, session_id, mfa_verified_at, uploaded_at, supersession_reason)
            VALUES ({view.AccountId}, {view.OrderId}, {view.DocumentId}, {view.VersionId}, {view.Version},
                {view.SupersedesVersionId}, {view.Kind}, {view.FileName}, {view.MediaType}, {view.ByteLength},
                {view.Sha256}, {content}, {view.IssuerName}, {view.IssuerReference}, {view.IssuedOn},
                {view.OperationKey}, {document.PayloadHash}, {view.UploadedBy}, {session}, {view.MfaVerifiedAt},
                {view.UploadedAt}, {view.SupersessionReason})
            ON CONFLICT DO NOTHING
            """, ct) == 1;
        if (inserted)
        {
            await BillingChangeVersions.OrderAsync(db, view.AccountId, view.OrderId, ct);
        }

        return inserted;
    }

    private IQueryable<BillingDocumentVersionRecord> Rows(
        Guid account) =>
        db.Set<BillingDocumentVersionRecord>()
        .AsNoTracking()
        .Where(persistedRow => persistedRow.AccountId == account);

    private static readonly Expression<Func<BillingDocumentVersionRecord, DocumentRow>> Projection =
        persistedRow => new DocumentRow(
                persistedRow.AccountId,
                persistedRow.OrderId,
                persistedRow.DocumentId,
                persistedRow.VersionId,
                (int)persistedRow.VersionNumber,
                (Guid?)persistedRow.SupersedesVersionId,
                persistedRow.Kind,
                persistedRow.FileName,
                persistedRow.MediaType,
                (int)persistedRow.ByteLength,
                persistedRow.ContentSha256,
                persistedRow.IssuerName,
                persistedRow.IssuerReference,
                persistedRow.IssuedOn,
                persistedRow.OperationKey,
                persistedRow.AdminId,
                persistedRow.MfaVerifiedAt,
                persistedRow.UploadedAt,
                persistedRow.SupersessionReason,
                persistedRow.PayloadHash);

    private sealed record DocumentRow(Guid AccountId, Guid OrderId, Guid DocumentId, Guid VersionId, int Version,
        Guid? SupersedesVersionId, string Kind, string FileName, string MediaType, int ByteLength, string Sha256, string IssuerName,
        string IssuerReference, DateOnly IssuedOn, Guid OperationKey, Guid UploadedBy, DateTimeOffset MfaVerifiedAt,
        DateTimeOffset UploadedAt, string? SupersessionReason, string PayloadHash)
    {
        public BillingDocumentVersionView ToView() => new(AccountId, OrderId, DocumentId, VersionId, Version, SupersedesVersionId,
            Kind, FileName, MediaType, ByteLength, Sha256, IssuerName, IssuerReference, IssuedOn, OperationKey, UploadedBy,
            MfaVerifiedAt, UploadedAt, SupersessionReason);
    }

    private sealed record DocumentContentRow(Guid AccountId, Guid OrderId, Guid DocumentId, Guid VersionId, int Version,
        Guid? SupersedesVersionId, string Kind, string FileName, string MediaType, int ByteLength, string Sha256, string IssuerName,
        string IssuerReference, DateOnly IssuedOn, Guid OperationKey, Guid UploadedBy, DateTimeOffset MfaVerifiedAt,
        DateTimeOffset UploadedAt, string? SupersessionReason, byte[] Content)
    {
        public BillingDocumentVersionView ToView() => new(AccountId, OrderId, DocumentId, VersionId, Version, SupersedesVersionId,
            Kind, FileName, MediaType, ByteLength, Sha256, IssuerName, IssuerReference, IssuedOn, OperationKey, UploadedBy,
            MfaVerifiedAt, UploadedAt, SupersessionReason);
    }
}
