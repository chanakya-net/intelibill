﻿using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Intelibill.Licensing.Infrastructure.Migrations;

/// <summary>
/// Drops the suspension, release and reopening sequence triggers whose rules the provider handlers own, after
/// they take the billing-account lock. <c>SuspendAccessHandler</c> saves the next version of a scope only when
/// it previewed that version and the scope has no active suspension; <c>ReleaseSuspensionHandler</c> releases an
/// unreleased suspension of the account at its next version, no earlier than it was recorded;
/// <c>ReviewReopeningHandler</c> reopens an active closure target of the current affiliation at the next shop
/// closure version, with owner consent after the closure. The stores write each prior revision from the current
/// entitlement head and a reopening's <c>opens_shop</c> from the shop's other active closures in the insert.
/// </summary>
public partial class MoveSuspensionAndReopeningChecksToApplication : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP TRIGGER sequence_restriction ON public.operational_restrictions;
            DROP FUNCTION public.guard_suspension_apply();
            DROP TRIGGER sequence_release ON public.operational_restriction_releases;
            DROP FUNCTION public.guard_suspension_release();
            DROP TRIGGER guard_reopening ON public.operational_closure_reopenings;
            DROP FUNCTION public.guard_closure_reopening();
            """);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("This migration cannot be reverted. Drop and recreate the database instead.");
}
