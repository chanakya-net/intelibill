using Intelibill.Api.Internal;
using System.Text;
using Intelibill.Api.Controllers;
using Intelibill.Api.Extensions;
using Intelibill.Api.Filters.Audit;
using Intelibill.Api.Hubs;
using Intelibill.Api.Middleware;
using Intelibill.Api.Middleware.RateLimiting;
using Intelibill.Api.Options;
using Intelibill.Api.Services;
using Intelibill.Api.Services.Audit;
using Intelibill.Api.Services.Realtime;
using Intelibill.Api.Startup;
using Intelibill.Application;
using Intelibill.Application.Common.Audit;
using Intelibill.Application.Common.Behaviours;
using Intelibill.Application.Common.Interfaces;
using Intelibill.Application.Common.Licensing;
using Intelibill.Application.Common.Security;
using Intelibill.Infrastructure;
using Intelibill.Infrastructure.Extensions;
using Scalar.AspNetCore;
using Intelibill.Infrastructure.Options;
using Intelibill.Infrastructure.Services.Auth;
using Intelibill.Shared.Web;
using Intelibill.Shared.Web.Messaging;
using Intelibill.Shared.Web.Middleware;
using JasperFx;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Serilog;
using Wolverine;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

// ── Observability — must precede AddInteliBillSerilog so IOptions<ObservabilityOptions>
//    is resolvable when Serilog's UseSerilog callback fires at host build time.
builder.Services.AddObservabilityOptions(configuration);
builder.AddInteliBillSerilog();
builder.Services.AddInteliBillOpenTelemetry(configuration);

MerchantStartup.AddCoreServices(builder);
builder.Services.AddEdge(configuration, builder.Environment);

builder.Services.AddApplication();
builder.Services.AddInfrastructure(configuration);
builder.Services.AddApplicationModelWarmup();
builder.Services.AddSignalR();
builder.Services.AddSingleton<BillingStreamSeats>();
builder.Services.AddRealtimeAuthorization();
builder.Services.AddSingleton<LicenceAuthorityNotifications>();
builder.Services.AddHostedService(services => services.GetRequiredService<LicenceAuthorityNotifications>());

MerchantStartup.AddOptions(builder);
MerchantAccess.AddAuthentication(builder);
MerchantAccess.AddAuthorization(builder);

// ── Wolverine ─────────────────────────────────────────────────────────────────
builder.Services.AddInteliBillWolverine(typeof(Program).Assembly, opts =>
{
    opts.Discovery.IncludeAssembly(typeof(Intelibill.Application.DependencyInjection).Assembly);
    // ErrorOrResultMiddleware: IErrorOr-typed After() params are not resolvable in
    // WolverineFx 5.24.0 without a custom variable source — omitted until redesigned.
    opts.Policies.AddMiddleware<W3CInboundEnvelopeMiddleware>();
    opts.Policies.AllSenders(s => s.CustomizeOutgoing(new W3COutboundEnvelopeModifier().Modify));
});

var app = builder.Build();

MerchantStartup.ConfigurePipeline(app);

return await app.RunJasperFxCommands(args);

file static class MerchantStartup
{
    internal static void AddCoreServices(WebApplicationBuilder builder)
    {
        builder.Services.AddControllers(options =>
            {
                options.Filters.AddService<RateLimitFilter>(RateLimitFilter.FilterOrder);
                options.Filters.Add<SuspensionAccessFilter>();
                options.Filters.AddService<AuditedReadFilter>();
            })
            .AddJsonOptions(opts =>
                opts.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
        builder.Services.AddOpenApi();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddScoped<HttpCurrentSessionContext>();
        builder.Services.AddScoped<ICurrentSessionContext, CompositeCurrentSessionContext>();
        builder.Services.AddScoped<IAuditContext, HttpAuditContext>();
        builder.Services.AddScoped<AuditedReadFilter>();
        builder.Services.AddScoped<IDeviceMetadataProvider, HttpDeviceMetadataProvider>();
        builder.Services.AddScoped<RateLimitFilter>();
        builder.Services.AddSingleton<IRateLimitPolicyResolver, RateLimitPolicyResolver>();
        builder.Services.AddSingleton<RateLimitKeyHasher>();
        builder.Services.AddSingleton<RateBudgetFactory>();
        builder.Services.AddSingleton<LocalFallbackRateLimiter>();
        builder.Services.AddSingleton<RateLimitMetrics>();
        builder.Services.AddSafeErrorHandling();
    }

    internal static void AddOptions(WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        builder.Services.AddOptions<AppOptions>()
            .Bind(configuration.GetSection(AppOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddOptions<RateLimitingOptions>()
            .Bind(configuration.GetSection(RateLimitingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<RateLimitingOptions>, RateLimitingOptionsValidator>();
    }

    internal static void ConfigurePipeline(WebApplication app)
    {
        // Schema is owned by the migration job, not by application startup. Migrating
        // here would need DDL rights at runtime, would race between replicas, and would
        // apply the new schema while the previous revision is still serving traffic.
        // Local setup: dotnet ef database update (see CLAUDE.md).

        // Before anything that reads the scheme, the client address, or the host: behind
        // ingress every request otherwise looks like plain HTTP arriving from the proxy.
        app.UseForwardedHeaders();

        // Ahead of the error handler, so a refusal or failure is as uncacheable as a success.
        app.UseMiddleware<ProtectedResponseCacheMiddleware>();
        app.UseMiddleware<RequestDatabaseTelemetryMiddleware>();
        app.UseMiddleware<ExceptionHandlingMiddleware>();

        if (app.Environment.IsDevelopment())
        {
            app.MapOpenApi().WithMetadata(new LicenceActionAttribute(LicenceAction.InternalService));
            app.MapGroup(string.Empty).WithMetadata(new LicenceActionAttribute(LicenceAction.InternalService))
                .MapScalarApiReference();
        }

        // Platform probes arrive over plain HTTP inside the environment. Redirecting
        // them to HTTPS answers 307, which reads as a failed probe, and the revision
        // never becomes healthy.
        app.UseWhen(
            context => !context.Request.Path.StartsWithSegments("/health"),
            branch => branch.UseHttpsRedirection());

        app.UseCors(EdgeExtensions.CorsPolicyName);
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseMiddleware<JwtContextEnrichmentMiddleware>();
        app.UseSerilogRequestLogging(SerilogExtensions.RequestLoggingOptions);
        app.MapControllers();
        // CloseOnAuthenticationExpiration: without it a transport outlives the token that opened it,
        // because the handshake is the only time SignalR looks at authentication. The client reconnects
        // with whatever token it holds then, and that reconnect is admitted through the gate again.
        app.MapHub<BillingUpdatesHub>("/hubs/billing-updates", options => options.CloseOnAuthenticationExpiration = true)
            .WithMetadata(new LicenceActionAttribute(LicenceAction.Billing));
        app.MapHub<ProductHub>("/hubs/products", options => options.CloseOnAuthenticationExpiration = true)
            .WithMetadata(new LicenceActionAttribute(LicenceAction.History));
        app.MapHub<ShopUpdatesHub>("/hubs/shop-updates", options => options.CloseOnAuthenticationExpiration = true)
            .WithMetadata(new LicenceActionAttribute(LicenceAction.History));
        app.MapHealthEndpoints();
    }
}

file static class MerchantAccess
{
    internal static void AddAuthentication(WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer();

        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>, IServiceProvider>((bearerOptions, jwtOptions, services) =>
            {
                var jwt = jwtOptions.Value;
                bearerOptions.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                };

                if (jwt.SigningMode == JwtSigningMode.KeyVault)
                {
                    // The resolver tracks enabled vault versions so tokens can span signing-key rotations.
                    bearerOptions.TokenValidationParameters.IssuerSigningKeyResolver =
                        services.GetRequiredService<KeyVaultJwtValidationKeyProvider>().Resolve;
                }
                else
                {
                    bearerOptions.TokenValidationParameters.IssuerSigningKey =
                        new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Secret!));
                }

                bearerOptions.Events = new JwtBearerEvents
                {
                    OnChallenge = BillingController.WriteChallengeAsync,
                    OnTokenValidated = async context =>
                    {
                        // A token that names no session is refused here rather than adopted: the account's
                        // security version alone cannot tell one device from another, so there would be
                        // nothing to revoke. The session, the account and the shop scope the token claims
                        // are all re-read live, so a revoked device, a changed password or a suspended
                        // membership stops authorizing this request without waiting for expiry.
                        var claims = SessionClaims.TryRead(context.Principal);
                        if (claims is null ||
                            !await context.HttpContext.RequestServices.GetRequiredService<ILiveSessionAuthority>()
                                .IsValidAsync(claims, context.HttpContext.RequestAborted))
                        {
                            context.Fail("The session is no longer valid. Sign in again.");
                        }
                    },
                    OnMessageReceived = context =>
                    {
                        // SignalR's WebSocket and SSE transports cannot set an Authorization
                        // header, so the client passes the token in the query string. Accept
                        // it on hub paths only — anywhere else a token in the URL would end
                        // up in access logs and referrers.
                        var accessToken = context.Request.Query["access_token"].ToString();
                        if (!string.IsNullOrEmpty(accessToken)
                            && context.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                        {
                            context.Token = accessToken;
                        }

                        return Task.CompletedTask;
                    },
                };
            });
    }

    internal static void AddAuthorization(WebApplicationBuilder builder)
    {
        builder.Services.AddAuthorizationBuilder()
            .AddPolicy("OwnerOnly", policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireClaim("active_shop_role", "Owner");
            })
            .AddPolicy("OwnerOrManager", policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireClaim("active_shop_role", "Owner", "Manager");
            })
            .AddPolicy("OwnerManagerOrStaff", policy =>
            {
                policy.RequireAuthenticatedUser();
                policy.RequireClaim("active_shop_role", "Owner", "Manager", "Staff");
            });
    }
}
