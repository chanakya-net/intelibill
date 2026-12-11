using Microsoft.EntityFrameworkCore;
using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("lock_pending_payment", "public")]
    internal static bool? LockPendingPaymentValue(
        Guid? argument0,
        DateTimeOffset? argument1) => throw new InvalidOperationException("Use only in database queries.");

    internal IQueryable<LockPendingPaymentResult> LockPendingPayment(
        Guid? argument0,
        DateTimeOffset? argument1) =>
        FromExpression(
            SingleValueQuery
        .Select(
            () => new LockPendingPaymentResult
            {
                Value = LockPendingPaymentValue(argument0, argument1)
            }));
}
