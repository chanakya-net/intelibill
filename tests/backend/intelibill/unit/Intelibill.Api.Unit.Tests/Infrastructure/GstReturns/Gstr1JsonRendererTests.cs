using System.Globalization;
using System.Text.Json;
using Intelibill.Application.Features.GstReturns.Gstr1.Model;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Entities;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.Exports;
using Intelibill.Infrastructure.Services.GstReturns;
using Json.Schema;

namespace Intelibill.Api.Unit.Tests.Infrastructure.GstReturns;

public sealed class Gstr1JsonRendererTests
{
    private const string SellerGstin = "29ZZZZZ1001Q1Z1";
    private const string BuyerGstin = "29ZZZZZ2002Q1ZY";

    internal static readonly JsonSchema OfflineSchema = JsonSchema.FromText(
        File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "Infrastructure",
            "GstReturns",
            "Schemas",
            "gstr1-offline.schema.json")));

    [Fact]
    public void Render_FullReport_ValidatesAgainstVendoredGstnOfflineSchema()
    {
        var report = BuildSampleReport();
        var renderer = new Gstr1JsonRenderer();

        var rendered = renderer.Render(report);

        using var doc = JsonDocument.Parse(rendered.CanonicalJson);
        var eval = OfflineSchema.Evaluate(doc.RootElement, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
        });
        Assert.True(eval.IsValid, FormatErrors(eval));
        Assert.Equal(64, rendered.FiguresHash.Length);
        Assert.Equal(rendered.FiguresHash, rendered.FiguresHash.ToLowerInvariant());

        // Verify 2-decimal number formatting and dd-MM-yyyy date in raw JSON text.
        Assert.Contains("\"idt\":\"03-11-2026\"", rendered.CanonicalJson, StringComparison.Ordinal);
        Assert.Contains("\"val\":1180.00", rendered.CanonicalJson, StringComparison.Ordinal);
        Assert.Contains("\"samt\":90.00", rendered.CanonicalJson, StringComparison.Ordinal);
    }

    [Fact]
    public void Render_EmptyReport_OmitsEmptySections_AndValidatesAgainstSchema()
    {
        var report = new Gstr1Report(
            GstReturnType.Gstr1,
            GstPeriodKind.Month,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30),
            "112026",
            SellerGstin,
            GstFilingFrequency.Monthly,
            0,
            0,
            new Gstr1Totals(0m, 0m, 0m, 0m, 0m, 0),
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            [],
            []);

        var rendered = new Gstr1JsonRenderer().Render(report);

        Assert.Equal("{\"gstin\":\"29ZZZZZ1001Q1Z1\",\"fp\":\"112026\"}", rendered.CanonicalJson);
        using var doc = JsonDocument.Parse(rendered.CanonicalJson);
        Assert.True(OfflineSchema.Evaluate(doc.RootElement).IsValid);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("hi-IN")]
    [InlineData("bn-IN")]
    [InlineData("de-DE")]
    public void Render_IsByteAndHashIdenticalAcrossThreadCultures(string cultureName)
    {
        var report = BuildSampleReport();
        var renderer = new Gstr1JsonRenderer();
        var baseline = renderer.Render(report);

        var previous = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            var underCulture = renderer.Render(report);

            Assert.Equal(baseline.CanonicalJson, underCulture.CanonicalJson);
            Assert.Equal(baseline.FiguresHash, underCulture.FiguresHash);
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Fact]
    public void FiledSnapshotParser_RoundTripsRenderedJsonWithoutDrift()
    {
        var report = BuildSampleReport();
        var renderer = new Gstr1JsonRenderer();
        var rendered = renderer.Render(report);

        var period = GstReturnPeriod.Open(
            Guid.NewGuid(),
            SellerGstin,
            GstReturnType.Gstr1,
            GstPeriodKind.Month,
            new DateOnly(2026, 11, 1));
        var figures = new GstReturnFigures(rendered.CanonicalJson, rendered.FiguresHash);
        var prepared = period.Prepare(figures, Guid.NewGuid(), DateTimeOffset.UtcNow, new DateOnly(2026, 12, 2));
        Assert.False(prepared.IsError);
        var filed = period.File(
            figures,
            rendered.FiguresHash,
            "AA291126123456A",
            new DateOnly(2026, 12, 2),
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            new DateOnly(2026, 12, 5));
        Assert.False(filed.IsError);

        var parsed = Gstr1FiledSnapshotParser.Parse(period, GstFilingFrequency.Monthly);
        var reRendered = renderer.Render(parsed);

        Assert.Equal(rendered.CanonicalJson, reRendered.CanonicalJson);
        Assert.Equal(rendered.FiguresHash, reRendered.FiguresHash);
    }

    [Fact]
    public void ExportFileNameBuilder_FormatsGstr1AndIffNamesAndContentTypes()
    {
        var builder = new ExportFileNameBuilder();

        Assert.Equal(
            "GSTR1_29ZZZZZ1001Q1Z1_122026.json",
            builder.BuildGstr1FileName(GstReturnType.Gstr1, SellerGstin, "122026", "json"));
        Assert.Equal(
            "IFF_29ZZZZZ1001Q1Z1_102026.xlsx",
            builder.BuildGstr1FileName(GstReturnType.Iff, SellerGstin, "102026", "xlsx"));
        Assert.Equal("application/json", builder.GetContentType("json"));
    }

    internal static Gstr1Report BuildSampleReport() =>
        new(
            GstReturnType.Gstr1,
            GstPeriodKind.Month,
            new DateOnly(2026, 11, 1),
            new DateOnly(2026, 11, 30),
            "112026",
            SellerGstin,
            GstFilingFrequency.Monthly,
            0,
            0,
            new Gstr1Totals(121_500m, 21_600m, 135m, 135m, 0m, 4),
            [
                new Gstr1B2bInvoice(
                    BuyerGstin,
                    "Acme Corp",
                    "A/2627/000001",
                    new DateOnly(2026, 11, 3),
                    1180m,
                    "29",
                    false,
                    "R",
                    null,
                    [new Gstr1RateItem(18m, 1000m, 0m, 90m, 90m, 0m)]),
            ],
            [
                new Gstr1B2clInvoice(
                    "A/2627/000002",
                    new DateOnly(2026, 11, 4),
                    141_600m,
                    "33",
                    null,
                    [new Gstr1RateItem(18m, 120_000m, 21_600m, 0m, 0m, 0m)]),
            ],
            [
                new Gstr1B2csRow("INTRA", "OE", "29", 18m, 500m, 0m, 45m, 45m, 0m),
            ],
            [
                new Gstr1CreditNote(
                    BuyerGstin,
                    "Acme Corp",
                    "R",
                    "CN/2627/000001",
                    new DateOnly(2026, 11, 10),
                    118m,
                    "29",
                    false,
                    "R",
                    null,
                    [new Gstr1RateItem(18m, 100m, 0m, 9m, 9m, 0m)]),
            ],
            [
                new Gstr1CreditNote(
                    null,
                    null,
                    "B2CL",
                    "CN/2627/000002",
                    new DateOnly(2026, 11, 12),
                    141_600m,
                    "33",
                    false,
                    "B2CL",
                    null,
                    [new Gstr1RateItem(18m, 120_000m, 21_600m, 0m, 0m, 0m)]),
            ],
            [
                new Gstr1NilRow("INTRAB2C", 10m, 50m, 5m),
            ],
            [
                new Gstr1HsnRow("8471", "Computers", "NOS", 1m, 18m, 900m, 0m, 81m, 81m, 0m),
            ],
            [
                new Gstr1HsnRow("998719", "Maintenance", "NA", 0m, 18m, 500m, 0m, 45m, 45m, 0m),
            ],
            [
                new Gstr1DocumentSeries(1, "Invoices for outward supply", "A", "A/2627/000001", "A/2627/000002", 2, 0, 2),
                new Gstr1DocumentSeries(5, "Credit Note", "CN", "CN/2627/000001", "CN/2627/000002", 2, 0, 2),
            ],
            []);

    private static string FormatErrors(EvaluationResults results)
    {
        var details = results.Details?
            .Where(d => !d.IsValid && d.Errors is not null)
            .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Key} - {e.Value}"))
            .ToArray() ?? [];
        return string.Join(Environment.NewLine, details);
    }
}
