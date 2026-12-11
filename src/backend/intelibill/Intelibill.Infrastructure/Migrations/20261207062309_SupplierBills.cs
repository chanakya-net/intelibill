using Intelibill.Infrastructure.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

// EF scaffolds composite keys and indexes as arrays local to each migration operation.
#pragma warning disable CA1861

namespace Intelibill.Infrastructure.Migrations;

[DbContext(typeof(ApplicationDbContext))]
[Migration("20261207062309_SupplierBills")]
public partial class SupplierBills : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "supplier_bill_id",
            table: "purchase_receipt_values",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddUniqueConstraint(
            name: "ak_services_id_shop_id",
            table: "services",
            columns: new[] { "id", "shop_id" });

        migrationBuilder.AddUniqueConstraint(
            name: "ak_expenses_id_shop_id",
            table: "expenses",
            columns: new[] { "id", "shop_id" });

        migrationBuilder.CreateTable(
            name: "supplier_bills",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                supplier_id = table.Column<Guid>(type: "uuid", nullable: false),
                document_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                source = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                supplier_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                supplier_document_number_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                supplier_document_date = table.Column<DateOnly>(type: "date", nullable: false),
                fiscal_year_start = table.Column<DateOnly>(type: "date", nullable: false),
                booking_date = table.Column<DateOnly>(type: "date", nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                original_bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                original_document_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                original_document_date = table.Column<DateOnly>(type: "date", nullable: true),
                supplier_return_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                supplier_legal_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                supplier_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                supplier_registration_type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                recipient_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                recipient_tax_regime = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                place_of_supply_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                is_interstate = table.Column<bool>(type: "boolean", nullable: false),
                reverse_charge = table.Column<bool>(type: "boolean", nullable: false),
                external_self_invoice_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                external_self_invoice_date = table.Column<DateOnly>(type: "date", nullable: true),
                taxable_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                igst_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                cgst_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                sgst_utgst_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                cess_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                round_off = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: false),
                document_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                payable_amount = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                payable_effect = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                status = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                voided_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                voided_by = table.Column<Guid>(type: "uuid", nullable: true),
                void_reason = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_supplier_bills", x => x.id);
                table.UniqueConstraint("ak_supplier_bills_id_shop_id", x => new { x.id, x.shop_id });
                table.CheckConstraint(
                    "ck_supplier_bills_amounts",
                    "taxable_total >= 0 AND igst_total >= 0 AND cgst_total >= 0 AND sgst_utgst_total >= 0 AND cess_total >= 0 AND round_off BETWEEN -1 AND 1 AND document_total >= 0 AND document_total = taxable_total + round_off + CASE WHEN reverse_charge THEN 0 ELSE igst_total + cgst_total + sgst_utgst_total + cess_total END AND payable_amount = CASE WHEN document_type = 'CREDIT_NOTE' THEN -document_total ELSE document_total END");
                table.CheckConstraint(
                    "ck_supplier_bills_document_period",
                    "supplier_document_date <= booking_date AND return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
                table.CheckConstraint(
                    "ck_supplier_bills_external_self_invoice",
                    "(reverse_charge OR num_nonnulls(external_self_invoice_number, external_self_invoice_date) = 0) AND (external_self_invoice_date IS NULL OR external_self_invoice_date <= booking_date)");
                table.CheckConstraint(
                    "ck_supplier_bills_original",
                    "(original_bill_id IS NULL AND num_nonnulls(original_document_number, original_document_date) = 0) OR (original_bill_id IS NOT NULL AND document_type <> 'INVOICE' AND num_nonnulls(original_document_number, original_document_date) = 2)");
                table.CheckConstraint(
                    "ck_supplier_bills_source",
                    "(source <> 'RECEIPT_LOTS' OR document_type = 'INVOICE') AND (source = 'SUPPLIER_RETURN_CREDIT') = (supplier_return_id IS NOT NULL) AND (source <> 'SUPPLIER_RETURN_CREDIT' OR (document_type = 'CREDIT_NOTE' AND original_bill_id IS NOT NULL AND payable_effect IN ('POSTED', 'CARRIED_BY_RETURN_CREDIT'))) AND (payable_effect <> 'CARRIED_BY_RETURN_CREDIT' OR source = 'SUPPLIER_RETURN_CREDIT')");
                table.CheckConstraint(
                    "ck_supplier_bills_types",
                    "document_type IN ('INVOICE', 'DEBIT_NOTE', 'CREDIT_NOTE') AND source IN ('STANDALONE', 'RECEIPT_LOTS', 'SUPPLIER_RETURN_CREDIT') AND payable_effect IN ('NOT_POSTED', 'POSTED', 'CARRIED_BY_RETURN_CREDIT') AND supplier_registration_type IN ('REGULAR', 'COMPOSITION', 'UNREGISTERED') AND recipient_tax_regime IN ('NOT_DECLARED', 'REGULAR', 'COMPOSITION', 'UNREGISTERED')");
                table.CheckConstraint(
                    "ck_supplier_bills_void",
                    "(status = 'RECORDED' AND num_nonnulls(voided_at, voided_by, void_reason) = 0) OR (status = 'VOIDED' AND num_nonnulls(voided_at, voided_by, void_reason) = 3 AND length(void_reason) >= 3)");
                table.ForeignKey(
                    name: "fk_supplier_bills_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_supplier_bills_supplier_bills_original_bill_id_shop_id",
                    columns: x => new { x.original_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_supplier_bills_supplier_returns_supplier_return_id_shop_id",
                    columns: x => new { x.supplier_return_id, x.shop_id },
                    principalTable: "supplier_returns",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_supplier_bills_suppliers_supplier_id_shop_id",
                    columns: x => new { x.supplier_id, x.shop_id },
                    principalTable: "suppliers",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "supplier_bill_lines",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                supplier_bill_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_number = table.Column<int>(type: "integer", nullable: false),
                item_id = table.Column<Guid>(type: "uuid", nullable: true),
                service_id = table.Column<Guid>(type: "uuid", nullable: true),
                description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                hsn_sac = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                uqc = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                quantity = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                supply_class = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                taxable_value = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                cess_rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                igst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                cgst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                sgst_utgst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                is_utgst = table.Column<bool>(type: "boolean", nullable: false),
                cess = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                line_total = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                itc_eligibility = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                itc_nature = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                itc_igst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                itc_cgst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                itc_sgst_utgst = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                itc_cess = table.Column<decimal>(type: "numeric(14,2)", precision: 14, scale: 2, nullable: false),
                receipt_value_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_supplier_bill_lines", x => x.id);
                table.UniqueConstraint(
                    "ak_supplier_bill_lines_id_supplier_bill_id_shop_id",
                    x => new { x.id, x.supplier_bill_id, x.shop_id });
                table.CheckConstraint(
                    "ck_supplier_bill_lines_amounts",
                    "line_number BETWEEN 1 AND 200 AND quantity > 0 AND rate_percent >= 0 AND cess_rate_percent >= 0 AND taxable_value >= 0 AND line_total >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0");
                table.CheckConstraint(
                    "ck_supplier_bill_lines_enums",
                    "supply_class IN ('TAXABLE', 'NIL_RATED', 'EXEMPT', 'NON_GST') AND itc_eligibility IN ('ELIGIBLE', 'INELIGIBLE_17_5', 'REVERSAL_RULE_42_43', 'INELIGIBLE_OTHER') AND itc_nature IN ('INPUTS', 'INPUT_SERVICES', 'CAPITAL_GOODS')");
                table.CheckConstraint(
                    "ck_supplier_bill_lines_itc",
                    "(itc_eligibility = 'ELIGIBLE' AND itc_igst = igst AND itc_cgst = cgst AND itc_sgst_utgst = sgst_utgst AND itc_cess = cess) OR (itc_eligibility <> 'ELIGIBLE' AND itc_igst = 0 AND itc_cgst = 0 AND itc_sgst_utgst = 0 AND itc_cess = 0)");
                table.CheckConstraint(
                    "ck_supplier_bill_lines_item_or_service",
                    "num_nonnulls(item_id, service_id) <= 1 AND (receipt_value_id IS NULL OR service_id IS NULL)");
                table.ForeignKey(
                    name: "fk_supplier_bill_lines_items_item_id_shop_id",
                    columns: x => new { x.item_id, x.shop_id },
                    principalTable: "items",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_supplier_bill_lines_purchase_receipt_values_receipt_value_i",
                    columns: x => new { x.receipt_value_id, x.shop_id },
                    principalTable: "purchase_receipt_values",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_supplier_bill_lines_services_service_id_shop_id",
                    columns: x => new { x.service_id, x.shop_id },
                    principalTable: "services",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_supplier_bill_lines_supplier_bills_supplier_bill_id_shop_id",
                    columns: x => new { x.supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "gst_inward_lines",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_id = table.Column<Guid>(type: "uuid", nullable: false),
                recipient_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                recipient_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                recipient_tax_regime = table.Column<int>(type: "integer", nullable: false),
                doc_source = table.Column<int>(type: "integer", nullable: false),
                doc_kind = table.Column<int>(type: "integer", nullable: false),
                entry_kind = table.Column<int>(type: "integer", nullable: false),
                supplier_bill_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_bill_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                expense_id = table.Column<Guid>(type: "uuid", nullable: true),
                reverses_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_id = table.Column<Guid>(type: "uuid", nullable: true),
                supplier_gstin = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                supplier_legal_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                supplier_state_code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: true),
                supplier_reg_type = table.Column<int>(type: "integer", nullable: false),
                doc_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                doc_number_key = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                doc_date = table.Column<DateOnly>(type: "date", nullable: false),
                original_doc_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                original_doc_date = table.Column<DateOnly>(type: "date", nullable: true),
                booking_date = table.Column<DateOnly>(type: "date", nullable: false),
                return_period = table.Column<int>(type: "integer", nullable: false),
                fiscal_year_start = table.Column<DateOnly>(type: "date", nullable: false),
                place_of_supply = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                is_interstate = table.Column<bool>(type: "boolean", nullable: false),
                is_utgst = table.Column<bool>(type: "boolean", nullable: false),
                reverse_charge = table.Column<bool>(type: "boolean", nullable: false),
                external_self_invoice_number = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                external_self_invoice_date = table.Column<DateOnly>(type: "date", nullable: true),
                import_type = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "NONE"),
                supply_class = table.Column<int>(type: "integer", nullable: false),
                hsn_sac = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                uqc = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                quantity = table.Column<decimal>(type: "numeric(18,3)", precision: 18, scale: 3, nullable: true),
                rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                cess_rate_percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                taxable_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                sgst_utgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                cess = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                document_value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                itc_eligibility = table.Column<int>(type: "integer", nullable: false),
                itc_nature = table.Column<int>(type: "integer", nullable: false),
                itc_igst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                itc_cgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                itc_sgst_utgst = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                itc_cess = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_gst_inward_lines", x => x.id);
                table.UniqueConstraint("ak_gst_inward_lines_id_shop_id", x => new { x.id, x.shop_id });
                table.CheckConstraint(
                    "ck_gst_inward_lines_enums",
                    "doc_kind BETWEEN 1 AND 3 AND entry_kind IN (1, 2) AND supply_class BETWEEN 1 AND 4 AND supplier_reg_type BETWEEN 1 AND 3 AND recipient_tax_regime BETWEEN 0 AND 3 AND import_type = 'NONE' AND itc_eligibility BETWEEN 1 AND 4 AND itc_nature BETWEEN 1 AND 3");
                table.CheckConstraint(
                    "ck_gst_inward_lines_external_self_invoice",
                    "reverse_charge OR num_nonnulls(external_self_invoice_number, external_self_invoice_date) = 0");
                table.CheckConstraint(
                    "ck_gst_inward_lines_itc",
                    "(itc_eligibility = 1 AND itc_igst = igst AND itc_cgst = cgst AND itc_sgst_utgst = sgst_utgst AND itc_cess = cess) OR (itc_eligibility <> 1 AND itc_igst = 0 AND itc_cgst = 0 AND itc_sgst_utgst = 0 AND itc_cess = 0)");
                table.CheckConstraint(
                    "ck_gst_inward_lines_month",
                    "return_period BETWEEN 201707 AND 999912 AND return_period % 100 BETWEEN 1 AND 12");
                table.CheckConstraint("ck_gst_inward_lines_reversal", "(entry_kind = 2) = (reverses_line_id IS NOT NULL)");
                table.CheckConstraint(
                    "ck_gst_inward_lines_sign",
                    "(((doc_kind = 3) <> (entry_kind = 2)) AND COALESCE(quantity, 0) <= 0 AND taxable_value <= 0 AND igst <= 0 AND cgst <= 0 AND sgst_utgst <= 0 AND cess <= 0 AND document_value <= 0) OR (((doc_kind = 3) = (entry_kind = 2)) AND COALESCE(quantity, 0) >= 0 AND taxable_value >= 0 AND igst >= 0 AND cgst >= 0 AND sgst_utgst >= 0 AND cess >= 0 AND document_value >= 0)");
                table.CheckConstraint(
                    "ck_gst_inward_lines_source",
                    "(doc_source = 1 AND supplier_bill_id IS NOT NULL AND supplier_bill_line_id IS NOT NULL AND expense_id IS NULL AND supplier_id IS NOT NULL AND quantity IS NOT NULL AND uqc IS NOT NULL) OR (doc_source = 2 AND supplier_bill_id IS NULL AND supplier_bill_line_id IS NULL AND expense_id IS NOT NULL AND doc_kind = 1 AND quantity IS NULL AND uqc IS NULL)");
                table.CheckConstraint(
                    "ck_gst_inward_lines_tax",
                    "(is_interstate AND cgst = 0 AND sgst_utgst = 0 AND NOT is_utgst OR NOT is_interstate AND igst = 0) AND (supply_class = 1 OR (rate_percent = 0 AND cess_rate_percent = 0 AND igst = 0 AND cgst = 0 AND sgst_utgst = 0 AND cess = 0)) AND rate_percent >= 0 AND cess_rate_percent >= 0");
                table.ForeignKey(
                    name: "fk_gst_inward_lines_expenses_expense_id_shop_id",
                    columns: x => new { x.expense_id, x.shop_id },
                    principalTable: "expenses",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_inward_lines_gst_inward_lines_reverses_line_id_shop_id",
                    columns: x => new { x.reverses_line_id, x.shop_id },
                    principalTable: "gst_inward_lines",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_inward_lines_shops_shop_id",
                    column: x => x.shop_id,
                    principalTable: "shops",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_inward_lines_supplier_bill_lines_supplier_bill_line_id_",
                    columns: x => new { x.supplier_bill_line_id, x.supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bill_lines",
                    principalColumns: new[] { "id", "supplier_bill_id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_gst_inward_lines_supplier_bills_supplier_bill_id_shop_id",
                    columns: x => new { x.supplier_bill_id, x.shop_id },
                    principalTable: "supplier_bills",
                    principalColumns: new[] { "id", "shop_id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_purchase_receipt_values_supplier_bill_id_shop_id",
            table: "purchase_receipt_values",
            columns: new[] { "supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gst_inward_lines_expense_id_shop_id",
            table: "gst_inward_lines",
            columns: new[] { "expense_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gst_inward_lines_reverses_line_id_shop_id",
            table: "gst_inward_lines",
            columns: new[] { "reverses_line_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gst_inward_lines_shop_id_return_period",
            table: "gst_inward_lines",
            columns: new[] { "shop_id", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_gst_inward_lines_supplier_bill_id_shop_id",
            table: "gst_inward_lines",
            columns: new[] { "supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gst_inward_lines_supplier_bill_line_id_supplier_bill_id_sho",
            table: "gst_inward_lines",
            columns: new[] { "supplier_bill_line_id", "supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_gst_inward_lines_supplier_document",
            table: "gst_inward_lines",
            columns: new[] { "shop_id", "supplier_gstin", "fiscal_year_start", "doc_number_key" });

        migrationBuilder.CreateIndex(
            name: "ux_gst_inward_lines_bill_line_entry",
            table: "gst_inward_lines",
            columns: new[] { "supplier_bill_line_id", "entry_kind" },
            unique: true,
            filter: "supplier_bill_line_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_gst_inward_lines_expense_entry",
            table: "gst_inward_lines",
            columns: new[] { "expense_id", "entry_kind" },
            unique: true,
            filter: "expense_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ux_gst_inward_lines_reverses_line_id",
            table: "gst_inward_lines",
            column: "reverses_line_id",
            unique: true,
            filter: "reverses_line_id IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bill_lines_item_id_shop_id",
            table: "supplier_bill_lines",
            columns: new[] { "item_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bill_lines_receipt_value_id_shop_id",
            table: "supplier_bill_lines",
            columns: new[] { "receipt_value_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bill_lines_service_id_shop_id",
            table: "supplier_bill_lines",
            columns: new[] { "service_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bill_lines_supplier_bill_id_line_number",
            table: "supplier_bill_lines",
            columns: new[] { "supplier_bill_id", "line_number" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bill_lines_supplier_bill_id_shop_id",
            table: "supplier_bill_lines",
            columns: new[] { "supplier_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bills_original_bill_id_shop_id",
            table: "supplier_bills",
            columns: new[] { "original_bill_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bills_shop_id_return_period",
            table: "supplier_bills",
            columns: new[] { "shop_id", "return_period" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bills_shop_id_supplier_id_booking_date",
            table: "supplier_bills",
            columns: new[] { "shop_id", "supplier_id", "booking_date" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bills_supplier_id_shop_id",
            table: "supplier_bills",
            columns: new[] { "supplier_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ix_supplier_bills_supplier_return_id_shop_id",
            table: "supplier_bills",
            columns: new[] { "supplier_return_id", "shop_id" });

        migrationBuilder.CreateIndex(
            name: "ux_supplier_bills_document",
            table: "supplier_bills",
            columns: new[] { "shop_id", "supplier_id", "fiscal_year_start", "document_type", "supplier_document_number_key" },
            unique: true,
            filter: "status = 'RECORDED'");

        migrationBuilder.CreateIndex(
            name: "ux_supplier_bills_return_original",
            table: "supplier_bills",
            columns: new[] { "supplier_return_id", "original_bill_id" },
            unique: true,
            filter: "supplier_return_id IS NOT NULL AND status = 'RECORDED'");

        migrationBuilder.AddForeignKey(
            name: "fk_purchase_receipt_values_supplier_bills_supplier_bill_id_sho",
            table: "purchase_receipt_values",
            columns: new[] { "supplier_bill_id", "shop_id" },
            principalTable: "supplier_bills",
            principalColumns: new[] { "id", "shop_id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql("""
            ALTER TABLE public.supplier_bills ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.supplier_bills FORCE ROW LEVEL SECURITY;
            CREATE POLICY supplier_bills_shop_isolation ON public.supplier_bills
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            ALTER TABLE public.supplier_bill_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.supplier_bill_lines FORCE ROW LEVEL SECURITY;
            CREATE POLICY supplier_bill_lines_shop_isolation ON public.supplier_bill_lines
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid AND supplier_bill_id IN (SELECT id FROM public.supplier_bills WHERE shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid))
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid AND supplier_bill_id IN (SELECT id FROM public.supplier_bills WHERE shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid));
            ALTER TABLE public.gst_inward_lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE public.gst_inward_lines FORCE ROW LEVEL SECURITY;
            CREATE POLICY gst_inward_lines_shop_isolation ON public.gst_inward_lines
                USING (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid)
                WITH CHECK (shop_id = nullif(current_setting('app.active_shop_id', true), '')::uuid);
            CREATE TRIGGER gst_inward_lines_immutable BEFORE UPDATE OR DELETE ON public.gst_inward_lines
                FOR EACH ROW EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            CREATE TRIGGER gst_inward_lines_no_truncate BEFORE TRUNCATE ON public.gst_inward_lines
                FOR EACH STATEMENT EXECUTE FUNCTION public.gst_ledger_reject_mutation();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_purchase_receipt_values_supplier_bills_supplier_bill_id_sho",
            table: "purchase_receipt_values");

        migrationBuilder.DropTable(
            name: "gst_inward_lines");

        migrationBuilder.DropTable(
            name: "supplier_bill_lines");

        migrationBuilder.DropTable(
            name: "supplier_bills");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_services_id_shop_id",
            table: "services");

        migrationBuilder.DropIndex(
            name: "ix_purchase_receipt_values_supplier_bill_id_shop_id",
            table: "purchase_receipt_values");

        migrationBuilder.DropUniqueConstraint(
            name: "ak_expenses_id_shop_id",
            table: "expenses");

        migrationBuilder.DropColumn(
            name: "supplier_bill_id",
            table: "purchase_receipt_values");
    }
}
