using System.Text.Json;
using Intelibill.Domain.Enums;

namespace Intelibill.Infrastructure.Data.Configurations;

internal static class SupplierBillEnumText
{
    public static string ToColumn<T>(T value) where T : struct, Enum => Names<T>.ByValue[value];

    public static T FromColumn<T>(string value) where T : struct, Enum => Names<T>.ByColumn[value];

    private static class Names<T> where T : struct, Enum
    {
        internal static readonly Dictionary<T, string> ByValue = Enum.GetValues<T>().ToDictionary(value => value, ColumnName);
        internal static readonly Dictionary<string, T> ByColumn =
            ByValue.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

        private static string ColumnName(T value) => value switch
        {
            ItcEligibility.Ineligible17_5 => "INELIGIBLE_17_5",
            ItcEligibility.ReversalRule42_43 => "REVERSAL_RULE_42_43",
            _ => JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString()),
        };
    }
}
