using Intelibill.Application.Common.Storage;

namespace Intelibill.Application.Unit.Tests.Common.Storage;

public sealed class TenantFileKeysTests
{
    private static readonly Guid ShopA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
    private static readonly Guid ShopB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
    private static readonly Guid ResourceId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");

    [Fact]
    public void Builders_ProduceCategoryFirstKeysThatPassValidation()
    {
        var exportKey = TenantFileKeys.ExportJob(ShopA, ResourceId);
        var tallyKey = TenantFileKeys.TallyBatch(ShopA, ResourceId);
        var gstr2bKey = TenantFileKeys.Gstr2bImport(ShopA, ResourceId);

        Assert.Equal($"exports/{ShopA:N}/{ResourceId:N}", exportKey);
        Assert.Equal($"tally-batches/{ShopA:N}/{ResourceId:N}", tallyKey);
        Assert.Equal($"gstr2b-imports/{ShopA:N}/{ResourceId:N}", gstr2bKey);

        TenantFileKeys.Validate(ShopA, exportKey);
        TenantFileKeys.Validate(ShopA, tallyKey);
        TenantFileKeys.Validate(ShopA, gstr2bKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("exports/../aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/cccccccccccccccccccccccccccccccc")]
    [InlineData("exports/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/../cccccccccccccccccccccccccccccccc")]
    [InlineData("unknown/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/cccccccccccccccccccccccccccccccc")]
    [InlineData("exports/AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA/cccccccccccccccccccccccccccccccc")]
    [InlineData("exports/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/not-a-guid")]
    [InlineData("/exports/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/cccccccccccccccccccccccccccccccc")]
    public void Validate_RejectsMalformedOrTraversalKeys(string key)
    {
        Assert.Throws<ArgumentException>(() => TenantFileKeys.Validate(ShopA, key));
    }

    [Fact]
    public void Validate_RejectsCrossShopKey()
    {
        var shopAKey = TenantFileKeys.ExportJob(ShopA, ResourceId);
        Assert.Throws<ArgumentException>(() => TenantFileKeys.Validate(ShopB, shopAKey));
    }

    [Fact]
    public void Builders_RejectEmptyGuids()
    {
        Assert.Throws<ArgumentException>(() => TenantFileKeys.ExportJob(Guid.Empty, ResourceId));
        Assert.Throws<ArgumentException>(() => TenantFileKeys.ExportJob(ShopA, Guid.Empty));
        Assert.Throws<ArgumentException>(() => TenantFileKeys.TallyBatch(Guid.Empty, ResourceId));
        Assert.Throws<ArgumentException>(() => TenantFileKeys.Gstr2bImport(ShopA, Guid.Empty));
    }
}
