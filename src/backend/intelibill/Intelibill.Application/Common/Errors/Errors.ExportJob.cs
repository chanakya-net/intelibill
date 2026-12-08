using ErrorOr;

namespace Intelibill.Application.Common.Errors;

public static partial class Errors
{
    public static class ExportJob
    {
        public static Error NotFound =>
            Error.NotFound("ExportJob.NotFound", "The requested export job was not found.");

        public static Error NotReady =>
            Error.Conflict("ExportJob.NotReady", "The export file is not ready for download yet.");

        public static Error Expired =>
            Error.NotFound("ExportJob.Expired", "The export file has expired and is no longer available.");

        public static Error FileMissing =>
            Error.NotFound("ExportJob.FileMissing", "The export file could not be found in storage.");

        public static Error UnsupportedKind =>
            Error.Validation("ExportJob.UnsupportedKind", "The requested export job kind is not supported.");

        public static Error InvalidParameters =>
            Error.Validation("ExportJob.InvalidParameters", "The export job parameters are invalid.");

        public static Error OperationKeyRequired =>
            Error.Validation("ExportJob.OperationKeyRequired", "An operation key between 1 and 128 characters is required.");

        public static Error OperationKeyConflict =>
            Error.Conflict(
                "ExportJob.OperationKeyConflict",
                "This operation key was already used for a different export request.");

        public static Error ActiveJobLimitReached(int maxActive) =>
            Error.Conflict(
                "ExportJob.ActiveJobLimitReached",
                $"This shop already has {maxActive} active export jobs. Wait for one to finish before requesting another.",
                new Dictionary<string, object> { ["maxActive"] = maxActive });

        public static Error ExecutionFailed =>
            Error.Failure("ExportJob.ExecutionFailed", "The export job failed while generating the file.");

        public static Error RequesterNoLongerAuthorised =>
            Error.Forbidden(
                "ExportJob.RequesterNoLongerAuthorised",
                "The user who requested this export is no longer authorised for this shop.");
    }
}
