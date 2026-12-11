using Intelibill.Licensing.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Intelibill.Licensing.Infrastructure.Migrations;

[DbContext(typeof(LicensingDbContext))]
[Migration("20261130131000_OwnershipTransferLabels")]
public sealed class OwnershipTransferLabels : Migration
{
#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        CREATE TABLE public.billing_ownership_proposal_labels (
            transfer_id uuid PRIMARY KEY REFERENCES public.billing_ownership_proposals(id),
            owner_reference varchar(13) NOT NULL,
            owner_display_name varchar(80)
        );
        ALTER TABLE public.billing_ownership_proposal_labels ENABLE ROW LEVEL SECURITY;
        ALTER TABLE public.billing_ownership_proposal_labels FORCE ROW LEVEL SECURITY;
        CREATE POLICY billing_ownership_proposal_label_read ON public.billing_ownership_proposal_labels FOR SELECT USING (
            EXISTS (SELECT FROM public.billing_ownership_proposals p
                WHERE p.id = billing_ownership_proposal_labels.transfer_id
                    AND (p.owner_actor_id = nullif(current_setting('app.billing_actor_id',true),'')::uuid
                        OR EXISTS (SELECT FROM public.billing_account_members m WHERE m.account_id = p.account_id
                            AND m.status = 1 AND m.merchant_user_id = p.recipient_actor_id
                            AND m.merchant_user_id = nullif(current_setting('app.billing_actor_id',true),'')::uuid)))
        );
        CREATE POLICY billing_ownership_proposal_label_insert ON public.billing_ownership_proposal_labels
        FOR INSERT WITH CHECK (
            EXISTS (SELECT FROM public.billing_ownership_proposals p
                WHERE p.id = billing_ownership_proposal_labels.transfer_id
                    AND p.account_id = nullif(current_setting('app.billing_account_id',true),'')::uuid
                    AND p.owner_actor_id = nullif(current_setting('app.billing_actor_id',true),'')::uuid)
        );
        CREATE TRIGGER billing_ownership_proposal_label_retained BEFORE UPDATE OR DELETE OR TRUNCATE
            ON public.billing_ownership_proposal_labels FOR EACH STATEMENT
            EXECUTE FUNCTION public.refuse_billing_account_evidence_loss();
        """);
#pragma warning restore CA1062

#pragma warning disable CA1062 // An explicit null guard on migrationBuilder would change exception behavior.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE public.billing_ownership_proposal_labels;");
#pragma warning restore CA1062
}
