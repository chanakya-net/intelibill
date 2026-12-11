using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class GstCataloguePreparation
    {
        public static Error ScanNotFound =>
            Error.NotFound("GstCataloguePreparation.ScanNotFound", "Catalogue GST preparation scan was not found.");

        public static Error DraftTargetRequired =>
            Error.Validation(
                "GstCataloguePreparation.DraftTargetRequired",
                "Provide a valid target GST regime, state and GSTIN to prepare a draft catalogue scan before activation.");

        public static Error ProfileNotActivated =>
            Error.Conflict(
                "GstCataloguePreparation.ProfileNotActivated",
                "Activate the matching GST tax profile on this shop before applying catalogue approvals.");

        public static Error TargetProfileMismatch =>
            Error.Conflict(
                "GstCataloguePreparation.TargetProfileMismatch",
                "This scan targets a different GST registration or profile than the shop's active tax profile. Start a fresh scan.");

        public static Error SelectionEmpty =>
            Error.Validation(
                "GstCataloguePreparation.SelectionEmpty",
                "Select at least one eligible product or service to preview or apply.");

        public static Error SelectionVersionConflict =>
            Error.Conflict(
                "GstCataloguePreparation.SelectionVersionConflict",
                "One or more selected scan rows changed since preview. Refresh the scan results and preview again.");

        public static Error GroupTreatmentMismatch =>
            Error.Validation(
                "GstCataloguePreparation.GroupTreatmentMismatch",
                "Selected rows do not share matching product and GST rate conditions for one group "
                + "confirmation. Review them individually.");

        public static Error BulkApplyOperationConflict =>
            Error.Conflict(
                "GstCataloguePreparation.BulkApplyOperationConflict",
                "This bulk apply operation key was already used with a different selection or price policy.");

        public static Error BulkApplyNotFound =>
            Error.NotFound("GstCataloguePreparation.BulkApplyNotFound", "Bulk GST apply operation was not found.");

        public static Error OperationKeyRequired =>
            Error.Validation("GstCataloguePreparation.OperationKeyRequired", "An operation key is required for bulk apply.");
    }
}
