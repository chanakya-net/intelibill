using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class TallyExport
    {
        public static Error ProfileMissing =>
            Error.Validation("TallyExport.ProfileMissing", "Set the Tally company name in Tally settings before exporting.");

        public static Error ProfileInvalid =>
            Error.Validation("TallyExport.ProfileInvalid", "Enter supported export settings and names of 1 to 100 characters.");

        public static Error SelectionInvalid =>
            Error.Validation("TallyExport.SelectionInvalid", "Select a supported Tally export scope, mode and date range.");

        public static Error LedgerNameInvalid(string name) =>
            Error.Validation("TallyExport.LedgerNameInvalid", $"The Tally ledger or group name '{name}' is invalid.");

        public static Error LedgerNameDuplicate(string name) =>
            Error.Conflict("TallyExport.LedgerNameDuplicate", $"Ledger name '{name}' is assigned to more than one Tally ledger.");

        public static Error MappingRoleInvalid(string role, string qualifier) =>
            Error.Validation("TallyExport.MappingRoleInvalid", $"Role '{role}' does not accept the qualifier '{qualifier}'.");

        public static Error TenderLedgerUnknown(string record, string number) =>
            Error.Conflict("TallyExport.TenderLedgerUnknown", $"{record} {number} has an unrecorded tender. Map it before exporting.");

        public static Error AllocationSplitImpossible(string number) =>
            Error.Conflict("TallyExport.AllocationSplitImpossible", $"Reversal {number} cannot be split across the bills it settled.");

        public static Error ConcurrentExport =>
            Error.Conflict("TallyExport.ConcurrentExport", "Another Tally export finished first. Request the export again.");

        public static Error ProfileVersionConflict =>
            Error.Conflict("TallyExport.ProfileVersionConflict", "Tally settings changed. Reload them and try again.");

        public static Error BatchNotFound =>
            Error.NotFound("TallyExport.BatchNotFound", "The Tally export was not found.");

        public static Error BatchContentExpired =>
            Error.NotFound("TallyExport.BatchContentExpired", "This export file has expired. Export the period again.");

        public static Error ItemModeUnbilledStock(int count) =>
            Error.Conflict("TallyExport.ItemModeUnbilledStock", $"Item mode needs supplier bills for {count} received lots.");
    }
}
