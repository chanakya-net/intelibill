using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;

namespace Intelibill.Domain.Policies;

public sealed record GstFilingDeclaration(
    DateOnly EffectiveFrom,
    GstFilingFrequency FilingFrequency,
    AggregateTurnoverBand TurnoverBand,
    string Reason);

/// <summary>
/// Pure effective-dated resolver and validator for a shop's GST filing profile revisions.
/// Earlier revisions are never modified; a later revision with the same start month corrects it.
/// </summary>
public sealed class GstFilingProfileHistory
{
    private const int MaxMonthsAhead = 12;

    private readonly ShopGstFilingProfileRevision[] _revisions;

    public GstFilingProfileHistory(IEnumerable<ShopGstFilingProfileRevision> revisions)
    {
        ArgumentNullException.ThrowIfNull(revisions);
        _revisions = revisions
            .OrderBy(revision => revision.Revision)
            .ToArray();
    }

    public IReadOnlyList<ShopGstFilingProfileRevision> Revisions => _revisions;

    public int LatestRevision => _revisions.Length == 0 ? 0 : _revisions[^1].Revision;

    public ShopGstFilingProfileRevision? InForceOn(DateOnly date) => LatestStartedBy(date) ?? QuarterlyOpening(date);

    /// <summary>
    /// A new registrant may open on quarterly filing in a mid-quarter registration month. Quarterly returns
    /// cover whole quarters, so that first revision also governs the earlier months of its quarter.
    /// </summary>
    private ShopGstFilingProfileRevision? QuarterlyOpening(DateOnly date)
    {
        if (_revisions.Length == 0)
        {
            return null;
        }

        var firstStart = _revisions.Min(revision => revision.EffectiveFrom);
        var opening = LatestStartedBy(firstStart);
        return opening is { FilingFrequency: GstFilingFrequency.Quarterly }
            && date >= GstReturnPeriodRules.QuarterStartOf(firstStart)
            ? opening
            : null;
    }

    private ShopGstFilingProfileRevision? LatestStartedBy(DateOnly date)
    {
        ShopGstFilingProfileRevision? chosen = null;
        foreach (var revision in _revisions)
        {
            if (revision.EffectiveFrom > date)
            {
                continue;
            }

            if (chosen is null
                || revision.EffectiveFrom > chosen.EffectiveFrom
                || (revision.EffectiveFrom == chosen.EffectiveFrom && revision.Revision > chosen.Revision))
            {
                chosen = revision;
            }
        }

        return chosen;
    }

#pragma warning disable IB1004 // Preserve the existing call contract and argument order.
    public ErrorOr<ShopGstFilingProfileRevision> Declare(
        Guid shopId,
        GstFilingDeclaration input,
        TaxRegime regime,
        DateOnly? registrationDate,
        DateOnly today,
        Guid actor,
        DateTimeOffset now)
#pragma warning restore IB1004
    {
        ArgumentNullException.ThrowIfNull(input);

        if (ValidateInput(input, regime, registrationDate, today) is { } validationError)
        {
            return validationError;
        }

        var trimmedReason = input.Reason.Trim();
        var nextRevision = checked(LatestRevision + 1);
        return ShopGstFilingProfileRevision.Record(
            shopId,
            nextRevision,
            input.EffectiveFrom,
            input.FilingFrequency,
            input.TurnoverBand,
            actor,
            now,
            trimmedReason);
    }

    private Error? ValidateInput(
        GstFilingDeclaration input,
        TaxRegime regime,
        DateOnly? registrationDate,
        DateOnly today)
    {
        if (regime != TaxRegime.Regular)
        {
            return Errors.GstFilingProfile.RegularRegimeRequired;
        }

        if (!Enum.IsDefined(input.FilingFrequency))
        {
            return Errors.GstFilingProfile.FrequencyRequired;
        }

        if (!Enum.IsDefined(input.TurnoverBand))
        {
            return Errors.GstFilingProfile.TurnoverBandRequired;
        }

        if (input.EffectiveFrom.Day != 1)
        {
            return Errors.GstFilingProfile.EffectiveFromNotMonthStart;
        }

        if (input.FilingFrequency == GstFilingFrequency.Quarterly
            && input.TurnoverBand != AggregateTurnoverBand.UpToFiveCrore)
        {
            return Errors.GstFilingProfile.QuarterlyRequiresSmallTurnover;
        }

        return ValidateDatesAndReason(input, registrationDate, today);
    }

    private Error? ValidateDatesAndReason(
        GstFilingDeclaration input,
        DateOnly? registrationDate,
        DateOnly today)
    {
        if (input.EffectiveFrom < Shop.EarliestGstRegistrationDate)
        {
            return Errors.GstFilingProfile.EffectiveFromBeforeGst;
        }

        // Validation compares declared revisions only, not the quarterly opening's backward cover.
        var previous = LatestStartedBy(input.EffectiveFrom.AddDays(-1));
        var isFirstAtRegistrationMonth = _revisions.Length == 0
            && registrationDate is { } registered
            && input.EffectiveFrom == FirstOfMonth(registered);

        var frequencyChanged = previous is not null && previous.FilingFrequency != input.FilingFrequency;
        if ((frequencyChanged || input.FilingFrequency == GstFilingFrequency.Quarterly)
            && !isFirstAtRegistrationMonth
            && !IsQuarterStart(input.EffectiveFrom))
        {
            return Errors.GstFilingProfile.FrequencyChangeNotAtQuarterStart;
        }

        if (previous is not null
            && previous.TurnoverBand != input.TurnoverBand
            && input.EffectiveFrom.Month != 4)
        {
            return Errors.GstFilingProfile.TurnoverBandChangeNotAtYearStart;
        }

        if (registrationDate is { } regDate && input.EffectiveFrom < FirstOfMonth(regDate))
        {
            return Errors.GstFilingProfile.EffectiveFromBeforeRegistration;
        }

        if (input.EffectiveFrom > FirstOfMonth(today).AddMonths(MaxMonthsAhead))
        {
            return Errors.GstFilingProfile.EffectiveFromTooFarAhead;
        }

        return ValidateReasonAndChange(input);
    }

    private Error? ValidateReasonAndChange(GstFilingDeclaration input)
    {
        var trimmedReason = input.Reason?.Trim() ?? string.Empty;
        if (trimmedReason.Length == 0
            || trimmedReason.Length > ShopGstFilingProfileRevision.MaxReasonLength
            || !IsStorableText(trimmedReason))
        {
            return Errors.GstFilingProfile.ReasonRequired;
        }

        var inForce = InForceOn(input.EffectiveFrom);
        if (inForce is not null
            && inForce.FilingFrequency == input.FilingFrequency
            && inForce.TurnoverBand == input.TurnoverBand)
        {
            return Errors.GstFilingProfile.Unchanged;
        }

        return null;
    }

    private static DateOnly FirstOfMonth(DateOnly date) => new(date.Year, date.Month, 1);

    private static bool IsQuarterStart(DateOnly date) => date.Month is 1 or 4 or 7 or 10;

    private static bool IsStorableText(string value)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\0' || char.IsLowSurrogate(c))
            {
                return false;
            }

            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= value.Length || !char.IsLowSurrogate(value[i + 1]))
                {
                    return false;
                }

                i++;
            }
        }

        return true;
    }
}
