using Intelibill.Domain.Common;
using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Intelibill.Application.Unit.Tests.Infrastructure;

public sealed class UnitOfWorkUniqueViolationTests
{
    [Theory]
    [InlineData(PostgresErrorCodes.UniqueViolation, SupplierConstraints.GstinUnique, true)]
    [InlineData(PostgresErrorCodes.UniqueViolation, "ux_other_index", false)]
    [InlineData(PostgresErrorCodes.CheckViolation, SupplierConstraints.GstinUnique, false)]
    public void ClassifiesOnlyUniqueViolationsForTheNamedIndex(string sqlState, string index, bool expected)
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().Options);
        var unitOfWork = new UnitOfWork(db);
        var postgres = new PostgresException("Test error", "ERROR", "ERROR", sqlState, constraintName: index);

        Assert.Equal(expected, unitOfWork.IsUniqueViolation(postgres, SupplierConstraints.GstinUnique));
        Assert.Equal(
            expected,
            unitOfWork.IsUniqueViolation(new DbUpdateException("Test error", postgres), SupplierConstraints.GstinUnique));
    }
}
