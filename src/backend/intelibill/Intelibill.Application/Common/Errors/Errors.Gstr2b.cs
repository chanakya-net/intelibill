using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static partial class Gstr2b
    {
        public static Error UploadInvalid =>
            Error.Validation("Gstr2b.UploadInvalid", "The uploaded file is not a GSTR-2B statement.");

        public static Error UnsupportedFormat =>
            Error.Validation("Gstr2b.UnsupportedFormat", "Upload a GSTR-2B JSON file downloaded from the GST portal.");

        public static Error ShopNotRegistered =>
            Error.Validation("Gstr2b.ShopNotRegistered", "GSTR-2B reconciliation needs a regular shop with a valid GSTIN.");

        public static Error NotImported =>
            Error.NotFound("Gstr2b.NotImported", "No GSTR-2B statement has been imported for this period.");

        public static Error CaseNotFound =>
            Error.NotFound("Gstr2b.CaseNotFound", "The GSTR-2B case was not found.");

        public static Error CaseVersionConflict =>
            Error.Conflict("Gstr2b.CaseVersionConflict", "The case changed since it was read. Reload it and try again.");

        public static Error UnknownAction =>
            Error.Validation("Gstr2b.UnknownAction", "The GSTR-2B case action is not recognised.");

        public static Error BillNotFound =>
            Error.NotFound("Gstr2b.BillNotFound", "The supplier bill was not found.");

        public static Error BillSupplierMismatch =>
            Error.Validation("Gstr2b.BillSupplierMismatch", "The supplier bill and GSTR-2B entry have different supplier GSTINs.");

        public static Error BillKindMismatch =>
            Error.Validation("Gstr2b.BillKindMismatch", "Choose a supplier bill of the same document type.");

        public static Error BillAlreadyPaired =>
            Error.Conflict("Gstr2b.BillAlreadyPaired", "The supplier bill or GSTR-2B document is already paired.");

        public static Error SubjectAlreadyReviewed =>
            Error.Conflict("Gstr2b.SubjectAlreadyReviewed",
                "This bill or portal document is already deferred or marked ineligible for this month.");

        public static Error BillNotNew =>
            Error.Validation("Gstr2b.BillNotNew", "Choose a bill recorded after the case was opened.");

        public static Error LineNotInCurrentImport =>
            Error.Validation("Gstr2b.LineNotInCurrentImport", "Choose a GSTR-2B document from the current import.");

        public static Error ReadFilterInvalid =>
            Error.Validation("Gstr2b.ReadFilterInvalid", "Choose a valid GSTR-2B filter and page size.");

        public static Error ExportInvalid =>
            Error.Validation("Gstr2b.ExportInvalid", "Choose a reconciliation or IMS advice Excel export.");

        public static Error ReportingMonthOpen =>
            Error.Validation("Gstr2b.ReportingMonthOpen", "Choose a GSTR-2B month that has ended.");

        public static Error BooksLimitExceeded =>
            Error.Validation("Gstr2b.BooksLimitExceeded", "Too many supplier documents match this period for one reconciliation.");
    }
}
