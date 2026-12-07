using Intelibill.Application.Common.Security;

namespace Intelibill.Application.Features.SupplierBills.Commands;

public sealed record VoidSupplierBillCommand(
    Guid Actor, Guid Shop, Guid Id, SupplierBillVoidRequest Request, SessionClaims? Session = null);
