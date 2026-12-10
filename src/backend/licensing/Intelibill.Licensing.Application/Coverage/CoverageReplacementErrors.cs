using ErrorOr;

namespace Intelibill.Licensing.Application.Coverage;

public static class CoverageReplacementErrors
{
    public static Error Invalid => Error.Validation("Coverage.ReplacementInvalid");
}
