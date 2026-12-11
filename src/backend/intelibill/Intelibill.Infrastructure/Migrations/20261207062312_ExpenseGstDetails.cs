using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261207062312_ExpenseGstDetails")]
public partial class ExpenseGstDetails : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "expense_gst_details",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                expense_id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                supplier_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                supplier_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                supplier_registration_type = table.Column<int>(type: "integer", nullable: false),
                bill_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                bill_number_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                bill_date = table.Column<DateOnly>(type: "date", nullable: false),
                fiscal_year_start = table.Column<DateOnly>(type: "date", nullable: false),
                booking_date = table.Column<DateOnly>(type: "date", nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                hsn_sac = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                recipient_tax_regime = table.Column<int>(type: "integer", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                recipient_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                is_interstate = table.Column<bool>(type: "boolean", nullable: false),
                is_utgst = table.Column<bool>(type: "boolean", nullable: false),
                reverse_charge = table.Column<bool>(type: "boolean", nullable: false),
                external_self_invoice_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                external_self_invoice_date = table.Column<DateOnly>(type: "date", nullable: true),
                supply_class = table.Column<int>(type: "integer", nullable: false),
                taxable_value = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                cess_rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                igst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                cgst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                sgst_utgst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                cess = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                itc_eligibility = table.Column<int>(type: "integer", nullable: false),
                itc_nature = table.Column<int>(type: "integer", nullable: false),
                document_value = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_expense_gst_details", x => x.id);
                table.CheckConstraint(
                    "ck_expense_gst_details_amounts",
                    "taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0 AND rate_percent >= 0 AND cess_rate_percent >= 0 AND document_value > 0 AND document_value = taxable_value + CASE WHEN reverse_charge THEN 0 ELSE igst + cgst + sgst_utgst + cess END");
                table.CheckConstraint(
                    "ck_expense_gst_details_enums",
                    "recipient_tax_regime BETWEEN 0 AND 3 AND supplier_registration_type BETWEEN 1 AND 3 AND supply_class BETWEEN 1 AND 4 AND itc_eligibility BETWEEN 1 AND 4 AND itc_nature BETWEEN 1 AND 3");
                table.CheckConstraint(
                    "ck_expense_gst_details_external_self_invoice",
                    "(reverse_charge OR num_nonnulls(external_self_invoice_number, external_self_invoice_date) = 0) AND (external_self_invoice_date IS NULL OR external_self_invoice_date <= booking_date)");
                table.CheckConstraint(
                    "ck_expense_gst_details_period",
                    "bill_date <= booking_date AND return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
                table.ForeignKey(
                    name: "fk_expense_gst_details_expenses_expense_id_shop_id",
                    columns: x => new { x.expense_id, x.shop_id },
                    principalTable: "expenses",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_expense_gst_details_suppliers_supplier_id_shop_id",
                    columns: x => new { x.supplier_id, x.shop_id },
                    principalTable: "suppliers",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_expense_gst_details_expense_id",
            table: "expense_gst_details",
            column: "expense_id",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_expense_gst_details_expense_id_shop_id",
            table: "expense_gst_details",
            columns: new[] { "expense_id", "shop_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_expense_gst_details_supplier_document",
            table: "expense_gst_details",
            columns: new[] { "shop_id", "supplier_gstin", "fiscal_year_start", "bill_number_key" });

        migrationBuilder.CreateIndex(
            name: "ix_expense_gst_details_supplier_id_shop_id",
            table: "expense_gst_details",
            columns: new[] { "supplier_id", "shop_id" });

        migrationBuilder.Sql("""
            ALTER TABLE public.expense_gst_details ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.expense_gst_details FORCE ROW LEVEL SECURITY;
            CREATE POLICY expense_gst_details_shop_isolation ON public.expense_gst_details
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid AND expense_id IN (SELECT id FROM public.expenses WHERE shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid))
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid AND expense_id IN (SELECT id FROM public.expenses WHERE shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid));
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "expense_gst_details");
    }
}
