using Intelibill.Shared.Web.Persistence;
using Intelibill.Licensing.Infrastructure.Data.Records;
using System.Text.Json;
using Intelibill.Licensing.Application.Status;
using Intelibill.Licensing.Infrastructure.Data;
using Intelibill.Licensing.Domain.Entities;
using Intelibill.Licensing.Domain.ValueObjects;
using Intelibill.Shared.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Intelibill.Licensing.Infrastructure.Status;

internal sealed partial class SubscriptionAccessFactsReader
{

    private sealed record Carry(
        Guid TransferId,
        DateTimeOffset CutoverAt,
        DateTimeOffset PaidThroughAt,
        int MemberAllowance);

    private sealed record ShopBindingRow(
        Guid AffiliationAccountId,
        Guid RequestId,
        Guid? AffiliationTermId,
        Guid? TrialAccountId,
        Guid? TrialTermId,
        DateTimeOffset? ExtendedEndsAt,
        DateTimeOffset? ConvertedPaidStartsAt,
        string? Trial);

    private sealed record PaidLinkRow(
        Guid TermId,
        DateTimeOffset? CoverageFrom,
        DateTimeOffset? CoverageEndsAt,
        Guid? SlotAssignmentId,
        bool IsReleased);

    private sealed record ShopTermRow(
        Guid TermId,
        Guid AccountId,
        string Mode,
        int Capacity,
        DateTimeOffset StartsAt,
        DateTimeOffset EndsAt,
        string? Basis,
        string? BillingPeriod,
        DateTime? AnchorLocal,
        string? TimeZone,
        int? PeriodOrdinal,
        int? MemberAllowance,
        long? PricePaise,
        string? Currency,
        Guid? PlanVersionId,
        string? SourceReference,
        bool? DevelopmentFixture,
        string? CalendarVersion,
        string? AccessPolicyVersion,
        string? Cancellation,
        bool RenewedAtEnd,
        DateTimeOffset? RefundPaidThrough,
        DateTimeOffset? RefundAccessEndsAt,
        DateTimeOffset? PlanSwitchAt)
    {
        internal TermFactsRow ToTerm(
        string? trial,
        DateTimeOffset? extendedEndsAt) =>
        new(
                TermId,
                AccountId,
                Mode,
                Capacity,
                StartsAt,
                EndsAt,
                Basis,
                BillingPeriod,
                AnchorLocal,
                TimeZone,
                PeriodOrdinal,
                MemberAllowance,
                PricePaise,
                Currency,
                PlanVersionId,
                SourceReference,
                DevelopmentFixture,
                CalendarVersion,
                AccessPolicyVersion,
                ParseTrial(trial, extendedEndsAt),
                Cancellation: ParseCancellation(Cancellation),
                RenewedAtEnd: RenewedAtEnd,
                RefundBoundary: Boundary(RefundPaidThrough, RefundAccessEndsAt),
                PlanSwitchAt: PlanSwitchAt);
    }

    private sealed record PredecessorLink(Guid TermId, Guid PredecessorTermId);

    private sealed record TermRow(
        Guid TermId,
        Guid AccountId,
        string Mode,
        int Capacity,
        DateTimeOffset StartsAt,
        DateTimeOffset EndsAt,
        string? Basis,
        string? BillingPeriod,
        DateTime? AnchorLocal,
        string? TimeZone,
        int? PeriodOrdinal,
        int? MemberAllowance,
        long? PricePaise,
        string? Currency,
        Guid? PlanVersionId,
        string? SourceReference,
        bool? DevelopmentFixture,
        string? CalendarVersion,
        string? AccessPolicyVersion,
        string? Trial,
        string? Complimentary,
        DateTimeOffset? ExtendedEndsAt,
        string? Cancellation,
        bool RenewedAtEnd,
        DateTimeOffset? RefundPaidThrough,
        DateTimeOffset? RefundAccessEndsAt,
        DateTimeOffset? PlanSwitchAt)
    {
        internal TermFactsRow ToTerm() =>
        new(
                TermId,
                AccountId,
                Mode,
                Capacity,
                StartsAt,
                EndsAt,
                Basis,
                BillingPeriod,
                AnchorLocal,
                TimeZone,
                PeriodOrdinal,
                MemberAllowance,
                PricePaise,
                Currency,
                PlanVersionId,
                SourceReference,
                DevelopmentFixture,
                CalendarVersion,
                AccessPolicyVersion,
                ParseTrial(Trial, ExtendedEndsAt),
                ParseGrant(Complimentary),
                ParseCancellation(Cancellation),
                RenewedAtEnd: RenewedAtEnd,
                RefundBoundary: Boundary(RefundPaidThrough, RefundAccessEndsAt),
                PlanSwitchAt: PlanSwitchAt);
    }

    private sealed record GrantRow(
        Guid TermId,
        Guid AccountId,
        string Mode,
        int Capacity,
        DateTimeOffset StartsAt,
        DateTimeOffset EndsAt,
        string Complimentary)
    {
        internal TermFactsRow ToTerm() =>
        new(
                TermId,
                AccountId,
                Mode,
                Capacity,
                StartsAt,
                EndsAt,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                Complimentary: ParseGrant(Complimentary));
    }

    private sealed record CoveredRow(Guid TermId, Guid ShopId, string ShopName, long Total);

}
