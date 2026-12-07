using Intelibill.Application.Common.Security;

namespace Intelibill.Application.Features.SupplierBills.Commands;

public sealed record RecordSupplierBillCommand(Guid Actor, Guid Shop, SupplierBillRequest Request, SessionClaims? Session = null);
