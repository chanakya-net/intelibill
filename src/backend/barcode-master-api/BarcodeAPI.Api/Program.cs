using System.Text;
using BarcodeAPI.Api.Authentication;
using BarcodeAPI.Api.Authorization;
using BarcodeAPI.Application.Features.Products.Commands;
using BarcodeAPI.Domain.Interfaces.Clients;
using BarcodeAPI.Domain.Interfaces.Repositories;
using BarcodeAPI.Infrastructure.Data;
using BarcodeAPI.Infrastructure.OpenFoodFacts;
using BarcodeAPI.Infrastructure.Repositories;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Wolverine;

var builder = WebApplication.CreateBuilder(args);

BarcodeStartup.AddProductServices(builder);
BarcodeStartup.AddAccess(builder);

builder.Host.UseWolverine(options => options.Discovery.IncludeAssembly(typeof(CreateProductCommand).Assembly));

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

file static class BarcodeStartup
{
    internal static void AddProductServices(WebApplicationBuilder builder)
    {
        builder.Services.AddDbContext<ApplicationDbContext>(options =>
            options.UseNpgsql(builder.Configuration.GetConnectionString("DefaultConnection")));

        builder.Services.AddScoped<IProductRepository, ProductRepository>();
        builder.Services.Configure<OpenFoodFactsOptions>(
            builder.Configuration.GetSection("OpenFoodFacts"));

        builder.Services.AddHttpClient<IOpenFoodFactsClient, OpenFoodFactsClient>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptions<OpenFoodFactsOptions>>().Value;
            client.BaseAddress = new Uri(options.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
    }

    internal static void AddAccess(WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication()
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                var jwt = builder.Configuration.GetSection("Jwt");
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt["Secret"]!)),
                    ValidateIssuer = true,
                    ValidIssuer = jwt["Issuer"],
                    ValidateAudience = true,
                    ValidAudience = jwt["Audience"],
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                };
            })
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(
                "ApiKey", _ => { });

        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("DualAuth", policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.AddAuthenticationSchemes(
                    JwtBearerDefaults.AuthenticationScheme,
                    "ApiKey");
                policy.Requirements.Add(new DualAuthRequirement());
            });

        builder.Services.AddSingleton<IAuthorizationHandler, DualAuthHandler>();
    }
}
