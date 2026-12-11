using Microsoft.EntityFrameworkCore;
using Intelibill.Licensing.Infrastructure.Data.Functions;

namespace Intelibill.Licensing.Infrastructure.Data;

public sealed partial class LicensingDbContext
{

    [DbFunction("term_effective_roster", "public")]
    internal IQueryable<TermEffectiveRosterResult> TermEffectiveRoster(
        Guid? argument0,
        Guid? argument1,
        DateTimeOffset? argument2) => FromExpression(() => TermEffectiveRoster(argument0, argument1, argument2));
}
