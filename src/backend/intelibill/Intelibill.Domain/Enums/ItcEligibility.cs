using System.Diagnostics.CodeAnalysis;

namespace Intelibill.Domain.Enums;

public enum ItcEligibility
{
    Eligible = 1,
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores",
        Justification = "The contract preserves the GST section reference.")]
    Ineligible17_5 = 2,
    [SuppressMessage("Naming", "CA1707:Identifiers should not contain underscores",
        Justification = "The contract preserves the GST rule references.")]
    ReversalRule42_43 = 3,
    IneligibleOther = 4,
}
