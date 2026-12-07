namespace Intelibill.Domain.Enums;

public enum Gstr2bMatchOutcome
{
    Matched = 1,
    MatchedWithDifference = 2,
    OnlyIn2B = 3,
    OnlyInBooks = 4,
    DuplicateIn2B = 5,
    GstinMismatch = 6,
}
