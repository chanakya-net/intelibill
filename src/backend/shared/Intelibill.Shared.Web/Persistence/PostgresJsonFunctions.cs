using System.Data;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query.SqlExpressions;
using Microsoft.EntityFrameworkCore.Storage;
using System.Reflection;
using Microsoft.EntityFrameworkCore;

namespace Intelibill.Shared.Web.Persistence;

/// <summary>Native JSONB extraction for existing string-backed JSON columns, including SQL-null propagation.</summary>
public static class PostgresJsonFunctions
{

    [DbFunction("jsonb_extract_path_text", IsBuiltIn = true)]
    public static string? Text(string? json) => throw QueryOnly();

    [DbFunction("jsonb_extract_path_text", IsBuiltIn = true)]
    public static string? Text(string? json, string path) => throw QueryOnly();

    [DbFunction("jsonb_extract_path_text", IsBuiltIn = true)]
    public static string? Text(string? json, string path, string child) => throw QueryOnly();

    [DbFunction("jsonb_extract_path_text", IsBuiltIn = true)]
    public static string? Text(string? json, string path, string child, string leaf) => throw QueryOnly();

    [DbFunction("jsonb_extract_path", IsBuiltIn = true)]
    public static string? Json(string? json, string path) => throw QueryOnly();

    [DbFunction("jsonb_extract_path", IsBuiltIn = true)]
    public static string? Json(string? json, string path, string child) => throw QueryOnly();

    [DbFunction("bool", IsBuiltIn = true)]
    public static bool? Boolean(string? value) => throw QueryOnly();

    [DbFunction("int4", IsBuiltIn = true)]
    public static int? Number(string? value) => throw QueryOnly();

    [DbFunction("int8", IsBuiltIn = true)]
    public static long? LargeNumber(string? value) => throw QueryOnly();

    [DbFunction("uuid", IsBuiltIn = true)]
    public static Guid? Uuid(string? value) => throw QueryOnly();

    public static void ConfigurePostgresJsonFunctions(this ModelBuilder modelBuilder)
    {
        foreach (var method in typeof(PostgresJsonFunctions).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (method.GetCustomAttribute<DbFunctionAttribute>() is null)
            {
                continue;
            }

            var function = modelBuilder.HasDbFunction(method);
            if (method.GetParameters()[0].Name == "json")
            {
                function.HasParameter("json").HasStoreType("jsonb");
                function.HasTranslation(arguments => TranslateJson(method, arguments));
            }

            if (method.Name == nameof(Json))
            {
                function.HasStoreType("jsonb");
            }
        }
    }

    private static SqlExpression TranslateJson(MethodInfo method, IReadOnlyList<SqlExpression> arguments)
    {
        var jsonType = new StringTypeMapping("jsonb", DbType.String);
        var json = new SqlUnaryExpression(ExpressionType.Convert, arguments[0], typeof(string), jsonType);
        if (arguments.Count == 1)
        {
            return new SqlUnaryExpression(
                    ExpressionType.Convert,
                    json,
                    typeof(string),
                    new StringTypeMapping("text", DbType.String));
        }

        var functionArguments = new[]
        {
            json
        }.Cast<SqlExpression>().Concat(arguments.Skip(1)).ToArray();
        return new SqlFunctionExpression(
                method.Name == nameof(Json) ? "jsonb_extract_path" : "jsonb_extract_path_text",
                functionArguments,
                nullable: true,
                argumentsPropagateNullability: functionArguments
            .Select(_ => true),
                typeof(string),
                method.Name == nameof(Json) ? jsonType : new StringTypeMapping("text", DbType.String));
    }

    private static InvalidOperationException QueryOnly() => new("Use only in database queries.");
}
