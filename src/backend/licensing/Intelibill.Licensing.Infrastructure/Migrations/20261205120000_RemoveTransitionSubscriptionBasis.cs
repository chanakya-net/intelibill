using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261205120000_RemoveTransitionSubscriptionBasis")]
public sealed class RemoveTransitionSubscriptionBasisMigration : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE public.subscription_term_facts
            DROP CONSTRAINT subscription_term_facts_basis_check,
            ADD CONSTRAINT subscription_term_facts_basis_check
                CHECK (basis = ANY (ARRAY['Paid'::text, 'Trial'::text, 'Complimentary'::text, 'Temporary'::text]));
        ALTER TABLE public.operational_closure_reopenings
            DROP CONSTRAINT operational_closure_reopenings_basis_check,
            ADD CONSTRAINT operational_closure_reopenings_basis_check
                CHECK (basis = ANY (ARRAY['Paid'::text, 'Complimentary'::text, 'Temporary'::text]));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE public.subscription_term_facts
            DROP CONSTRAINT subscription_term_facts_basis_check,
            ADD CONSTRAINT subscription_term_facts_basis_check
                CHECK (basis = ANY (ARRAY['Paid'::text, 'Trial'::text, 'Complimentary'::text, 'Temporary'::text, 'Transition'::text]));
        ALTER TABLE public.operational_closure_reopenings
            DROP CONSTRAINT operational_closure_reopenings_basis_check,
            ADD CONSTRAINT operational_closure_reopenings_basis_check
                CHECK (basis = ANY (ARRAY['Paid'::text, 'Complimentary'::text, 'Temporary'::text, 'Transition'::text]));
        """);
}
