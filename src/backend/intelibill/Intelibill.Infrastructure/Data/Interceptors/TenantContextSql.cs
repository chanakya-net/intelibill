using System.Data.Common;
using Intelibill.Application.Common.Interfaces;

namespace Intelibill.Infrastructure.Data.Interceptors;

/// <summary>
/// The statement that tells PostgreSQL which user and shop the row-level security policies answer for. The third
/// argument of <c>set_config</c> is <c>is_local</c>: the values end with the transaction, so nothing is left on the
/// server session for the next request that is handed it. An absent user or shop is written as an empty value,
/// which every policy treats as no access.
/// </summary>
internal static class TenantContextSql
{
    internal const string UserParameter = "__tenant_context_user_id";
    internal const string ShopParameter = "__tenant_context_active_shop_id";

    internal const string Apply =
        "select set_config('app.current_user_id', @" + UserParameter + ", true), " +
        "set_config('app.active_shop_id', @" + ShopParameter + ", true)";

    internal static void AddParameters(DbCommand command, ICurrentSessionContext session)
    {
        Add(command, UserParameter, session.UserId);
        Add(command, ShopParameter, session.ActiveShopId);
    }

    private static void Add(DbCommand command, string name, Guid? value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value?.ToString() ?? string.Empty;
        command.Parameters.Add(parameter);
    }
}
