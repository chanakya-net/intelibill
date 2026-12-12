using ErrorOr;
using Intelibill.Application.Common.Errors;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Features.Hsn.Queries.LookupHsn;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Interfaces;
using Intelibill.Domain.Interfaces.Repositories;
using NSubstitute;

namespace Intelibill.Application.Unit.Tests.Features.Hsn;

public sealed class LookupHsnHandlerTests
{
    private readonly IHsnCacheRepository _hsnCacheRepository = Substitute.For<IHsnCacheRepository>();
    private readonly IExternalHsnLookupService _externalHsnLookupService = Substitute.For<IExternalHsnLookupService>();
    private readonly IUnitOfWork _unitOfWork = Substitute.For<IUnitOfWork>();

    [Fact]
    public async Task Handle_EmptyProductName_ReturnsValidationError()
    {
        var sut = CreateSut();

        var result = await sut.HandleAsync(
            new LookupHsnQuery("   ", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Hsn.EmptyProductName.Code, result.FirstError.Code);

        await _hsnCacheRepository.DidNotReceive().GetByProductNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _externalHsnLookupService.DidNotReceive().LookupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_OverlongName_RejectsBeforeCacheAndProvider()
    {
        var sut = CreateSut();

        var result = await sut.HandleAsync(
            new LookupHsnQuery(new string('a', 501), Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.Equal(Errors.Hsn.ProductNameTooLong, result.FirstError);
        await _hsnCacheRepository.DidNotReceive().GetByProductNameAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _externalHsnLookupService.DidNotReceive().LookupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CacheHit_ReturnsCachedPairsInOrderWithoutCallingApi()
    {
        var cached = HsnCache.Create(
            "Basmati rice",
            [new HsnSuggestion("10063020", 5m), new HsnSuggestion("10063020", 0m)]);

        _hsnCacheRepository.GetByProductNameAsync("Basmati rice", Arg.Any<CancellationToken>())
            .Returns(cached);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("  Basmati rice  ", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(
            [new HsnSuggestionResult("10063020", 5m), new HsnSuggestionResult("10063020", 0m)],
            result.Value.Suggestions);

        await _externalHsnLookupService.DidNotReceive().LookupAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CacheMiss_PassesEveryPairThroughInTheFinderOrder()
    {
        FinderReturns(
            "mobile phone",
            new ExternalHsnSuggestion("85171300", "18%"),
            new ExternalHsnSuggestion("85171400", "18%"),
            new ExternalHsnSuggestion("85177990", "5%"));

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("mobile phone", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Equal(
            [
                new HsnSuggestionResult("85171300", 18m),
                new HsnSuggestionResult("85171400", 18m),
                new HsnSuggestionResult("85177990", 5m)
            ],
            result.Value.Suggestions);

        await _externalHsnLookupService.Received(1).LookupAsync("mobile phone", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CacheMiss_SavesThePairsToCache()
    {
        HsnCache? saved = null;
        FinderReturns(
            "Basmati rice",
            new ExternalHsnSuggestion("10063020", "5%"),
            new ExternalHsnSuggestion("10063020", "0%"));

        _hsnCacheRepository.SaveAsync(
                Arg.Do<HsnCache>(c => saved = c),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("  Basmati rice  ", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.NotNull(saved);
        Assert.Equal("Basmati rice", saved!.ProductName);
        Assert.Equal([new HsnSuggestion("10063020", 5m), new HsnSuggestion("10063020", 0m)], saved.Suggestions);

        await _hsnCacheRepository.Received(1).SaveAsync(Arg.Any<HsnCache>(), Arg.Any<CancellationToken>());
        await _unitOfWork.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FinderReturnsNoPairs_ReturnsAnEmptyListWithoutCaching()
    {
        FinderReturns("haircut");

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("haircut", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Empty(result.Value.Suggestions);

        await _hsnCacheRepository.DidNotReceive().SaveAsync(Arg.Any<HsnCache>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_FinderReturnsOnlyInvalidPairs_ReturnsAnEmptyListWithoutCaching()
    {
        FinderReturns("rice", new ExternalHsnSuggestion("rice", "5%"), new ExternalHsnSuggestion("10063020", "five"));

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("rice", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.False(result.IsError);
        Assert.Empty(result.Value.Suggestions);

        await _hsnCacheRepository.DidNotReceive().SaveAsync(Arg.Any<HsnCache>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ApiError_ReturnsError()
    {
        _hsnCacheRepository.GetByProductNameAsync("Paracetamol", Arg.Any<CancellationToken>())
            .Returns((HsnCache?)null);

        _externalHsnLookupService.LookupAsync("Paracetamol", Arg.Any<CancellationToken>())
            .Returns(Error.Failure("hsn.http_error", "Downstream failed"));

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("Paracetamol", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal("hsn.http_error", result.FirstError.Code);

        await _hsnCacheRepository.DidNotReceive().SaveAsync(Arg.Any<HsnCache>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_ApiReturnsSuccessFalse_ReturnsError()
    {
        _hsnCacheRepository.GetByProductNameAsync("Paracetamol", Arg.Any<CancellationToken>())
            .Returns((HsnCache?)null);

        _externalHsnLookupService.LookupAsync("Paracetamol", Arg.Any<CancellationToken>())
            .Returns(new ApiResponse<IReadOnlyList<ExternalHsnSuggestion>>(
                Success: false,
                Data: null,
                Error: "No match"));

        var sut = CreateSut();
        var result = await sut.HandleAsync(
            new LookupHsnQuery("Paracetamol", Guid.NewGuid(), Guid.NewGuid()),
            CancellationToken.None);

        Assert.True(result.IsError);
        Assert.Equal(Errors.Hsn.LookupFailed.Code, result.FirstError.Code);

        await _hsnCacheRepository.DidNotReceive().SaveAsync(Arg.Any<HsnCache>(), Arg.Any<CancellationToken>());
        await _unitOfWork.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    private void FinderReturns(string productName, params ExternalHsnSuggestion[] suggestions)
    {
        _hsnCacheRepository.GetByProductNameAsync(productName, Arg.Any<CancellationToken>())
            .Returns((HsnCache?)null);

        _externalHsnLookupService.LookupAsync(productName, Arg.Any<CancellationToken>())
            .Returns(new ApiResponse<IReadOnlyList<ExternalHsnSuggestion>>(
                Success: true,
                Data: suggestions,
                Error: null));
    }

    private LookupHsnHandler CreateSut() => new(_hsnCacheRepository, _externalHsnLookupService, _unitOfWork);
}
