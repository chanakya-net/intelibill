using Intelibill.Licensing.Application.Billing;
using Intelibill.Licensing.Application.BillingAccounts;
using Intelibill.Licensing.Application.Common.Errors;
using Intelibill.Shared.Contracts.V1;

namespace Intelibill.Licensing.Application.Unit.Tests;

public sealed class CreateBillingAccountHandlerTests
{
    private static readonly DateTimeOffset Now = new(2028, 5, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly FakeBillingAccountStore store = new();

    [Fact]
    public async Task ReplayingTheSameOperationKeyAndNameAnswersTheSameAccountWithoutAnotherInsert()
    {
        var sut = CreateSut();
        var delegation = Delegation();
        var request = new CreateBillingAccountRequestV1(Guid.NewGuid(), "Fixture Traders");

        var first = await sut.Handle(new CreateBillingAccountCommand(delegation, request), CancellationToken.None);
        var replay = await sut.Handle(new CreateBillingAccountCommand(delegation, request), CancellationToken.None);

        Assert.False(first.IsError);
        Assert.False(replay.IsError);
        Assert.True(first.Value.Created);
        Assert.False(replay.Value.Created);
        Assert.Equal(first.Value.Account, replay.Value.Account);
        Assert.Equal(1, store.Inserts);
    }

    [Fact]
    public async Task ReusingAnOperationKeyWithAnotherNameConflictsAndKeepsTheStoredAccount()
    {
        var sut = CreateSut();
        var delegation = Delegation();
        var key = Guid.NewGuid();
        await sut.Handle(
            new CreateBillingAccountCommand(delegation, new CreateBillingAccountRequestV1(key, "Fixture Traders")),
            CancellationToken.None);

        var conflict = await sut.Handle(
            new CreateBillingAccountCommand(delegation, new CreateBillingAccountRequestV1(key, "Another Name")),
            CancellationToken.None);

        Assert.True(conflict.IsError);
        Assert.Equal(Errors.Billing.OperationPayloadMismatch.Code, conflict.FirstError.Code);
        Assert.Equal(1, store.Inserts);
        Assert.Equal("Fixture Traders", Assert.Single(store.Accounts).Name);
    }

    [Fact]
    public async Task AnEmptyOperationKeyIsRefusedBeforeAnythingIsStored()
    {
        var sut = CreateSut();

        var result = await sut.Handle(
            new CreateBillingAccountCommand(Delegation(), new CreateBillingAccountRequestV1(Guid.Empty, "Fixture Traders")),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Billing.OperationKeyInvalid.Code, result.FirstError.Code);
        Assert.Empty(store.Accounts);
    }

    private CreateBillingAccountCommandHandler CreateSut() =>
        new(new PassThroughDelegation(), store, new ApplicationClock(new FixedClock()));

    private static VerifiedBillingDelegation Delegation() => new(
        Guid.NewGuid(), null, MerchantBillingDelegationV1.CreateAccount, Guid.NewGuid(), Guid.NewGuid(), "fixture",
        Now, Now.AddMinutes(5), "POST", "/fixture", MerchantBillingDelegationV1.EmptyBodySha256);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
