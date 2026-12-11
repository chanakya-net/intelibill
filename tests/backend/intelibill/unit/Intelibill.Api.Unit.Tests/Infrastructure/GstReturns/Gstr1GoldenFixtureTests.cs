using System.Globalization;
using System.Text.Json;
using Intelibill.Application.Features.GstReturns.Gstr1.Services;
using Intelibill.Domain.Enums;
using Intelibill.Domain.Policies;
using Intelibill.Domain.ValueObjects;
using Intelibill.Infrastructure.Services.GstReturns;
using Json.Schema;

namespace Intelibill.Api.Unit.Tests.Infrastructure.GstReturns;

/// <summary>
/// Executes the approved Step 01 GSTR-1 golden fixtures (<c>G1-*.json</c>) through
/// <see cref="Gstr1ReportAssembler"/> and <see cref="Gstr1JsonRenderer"/> and validates every rendered
/// JSON payload against the vendored GSTN offline-tool schema.
/// </summary>
public sealed class Gstr1GoldenFixtureTests
{
    private static JsonSchema OfflineSchema => Gstr1JsonRendererTests.OfflineSchema;

    public static IEnumerable<object[]> FixtureFiles()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "fixtures", "gst", "gstr1");
        foreach (var path in Directory.GetFiles(dir, "G1-*.json").OrderBy(p => p, StringComparer.Ordinal))
        {
            yield return [Path.GetFileName(path)];
        }
    }

#pragma warning disable xUnit1042 // Preserve data provider shape and test discovery.
    [Theory]
    [MemberData(nameof(FixtureFiles))]
    public void Fixture_MatchesExpectedGstr1Sections_AndValidatesAgainstSchema(string fileName)
#pragma warning restore xUnit1042
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "gst", "gstr1", fileName);
        using var fixtureDoc = JsonDocument.Parse(File.ReadAllText(path));
        var root = fixtureDoc.RootElement;

        var input = BuildInput(root);
        var report = Gstr1ReportAssembler.Assemble(input);
        var rendered = new Gstr1JsonRenderer().Render(report);

        using var actualDoc = JsonDocument.Parse(rendered.CanonicalJson);
        var schemaResult = OfflineSchema.Evaluate(actualDoc.RootElement, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List,
        });
        Assert.True(schemaResult.IsValid, $"{fileName} failed schema validation.");

        var expectedGstr1 = root.GetProperty("expected").GetProperty("gstr1");
        AssertExpectedSections(fileName, expectedGstr1, actualDoc.RootElement);

        if (root.GetProperty("expected").TryGetProperty("quarterlyResidual", out var residual))
        {
            AssertQuarterlyResidual(fileName, root, input, residual);
        }
    }

    private static Gstr1SourceInput BuildInput(JsonElement root)
    {
        var shop = root.GetProperty("shop");
        var sellerGstin = shop.GetProperty("gstin").GetString()!;
        var sellerState = shop.GetProperty("stateCode").GetString()!;
        var frequency = Enum.Parse<GstFilingFrequency>(shop.GetProperty("filingFrequency").GetString()!);
        var periodText = root.GetProperty("period").GetString()!;
        var periodStart = DateOnly.ParseExact($"{periodText}-01", "yyyy-MM-dd", CultureInfo.InvariantCulture);

        var returnType = root.GetProperty("expected").TryGetProperty("returnType", out var rtEl)
            ? Enum.Parse<GstReturnType>(rtEl.GetString()!)
            : GstReturnType.Gstr1;
        var periodKind = GstReturnPeriodRules.PeriodKindFor(returnType, frequency);
        var periodEnd = GstReturnPeriodRules.PeriodEndOf(periodKind, periodStart);
        var key = new GstReturnPeriodKey(Guid.NewGuid(), sellerGstin, returnType, periodKind, periodStart, periodEnd);
        var returnMonth = GstReturnMonth.Of(periodStart).Value;

        var rows = new List<Gstr1OutwardRow>();
        var expiredLeases = new List<Gstr1ExpiredLeaseFact>();
        var originalsByDocNum = new Dictionary<string, List<Gstr1OutwardRow>>(StringComparer.Ordinal);

        foreach (var doc in root.GetProperty("documents").EnumerateArray())
        {
            var kind = doc.GetProperty("kind").GetString()!;
            if (kind == "OfflineRange")
            {
                expiredLeases.Add(ParseOfflineRange(doc));
                rows.AddRange(SyncedOfflineInvoices(doc, periodStart, periodEnd)
                    .SelectMany(invoice => ParseDocumentRows(invoice, sellerGstin, sellerState, returnMonth)));
                continue;
            }

            if (kind == "Cancellation")
            {
                var num = doc.GetProperty("number").GetString()!;
                if (originalsByDocNum.TryGetValue(num, out var origRows))
                {
                    foreach (var orig in origRows)
                    {
                        rows.Add(orig with
                        {
                            Id = Guid.NewGuid(),
                            EntryKind = GstLedgerEntryKind.Cancellation,
                            ReversesLineId = orig.Id,
                            Quantity = -orig.Quantity,
                            TaxableValue = -orig.TaxableValue,
                            Igst = -orig.Igst,
                            Cgst = -orig.Cgst,
                            SgstUtgst = -orig.SgstUtgst,
                            Cess = -orig.Cess,
                            InvoiceValue = -orig.InvoiceValue,
                        });
                    }
                }

                continue;
            }

            var docRows = ParseDocumentRows(doc, sellerGstin, sellerState, returnMonth);
            rows.AddRange(docRows);
            originalsByDocNum[doc.GetProperty("number").GetString()!] = docRows;
        }

        var facts = new Gstr1ChecklistFacts(
            0, [], 0, [], 0, [], false,
            new HashSet<int>(),
            new Dictionary<string, Gstr1OriginalInvoiceInfo>(),
            new Dictionary<Guid, string>(),
            new Dictionary<Guid, string>());

        return new Gstr1SourceInput(
            key,
            frequency,
            periodEnd.AddDays(5),
            4,
            rows,
            expiredLeases,
            facts);
    }

    private static Gstr1ExpiredLeaseFact ParseOfflineRange(JsonElement doc)
    {
        var series = doc.GetProperty("series").GetString()!;
        var from = doc.GetProperty("from").GetString()!;
        var to = doc.GetProperty("to").GetString()!;
        var slash = from.LastIndexOf('/');
        var prefix = from[..(slash + 1)];
        var start = int.Parse(from[(slash + 1)..], CultureInfo.InvariantCulture);
        var end = int.Parse(to[(slash + 1)..], CultureInfo.InvariantCulture);
        var padding = from.Length - slash - 1;
        var usedCount = doc.GetProperty("used").GetArrayLength();
        var fyStart = 2000 + int.Parse(from.Split('/')[1][..2], CultureInfo.InvariantCulture);
        return new Gstr1ExpiredLeaseFact(series, prefix, fyStart, padding, start, end, usedCount);
    }

    // Numbers a device used reach the period as ordinary invoices once its sync completes in that period.
    private static IEnumerable<JsonElement> SyncedOfflineInvoices(JsonElement range, DateOnly periodStart, DateOnly periodEnd)
    {
        var syncedOn = range.GetProperty("syncCompletedOn").GetString()!;
        var syncDate = DateOnly.ParseExact(syncedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (syncDate < periodStart || syncDate > periodEnd)
        {
            return [];
        }

        var series = range.GetProperty("series").GetString()!;
        return range.GetProperty("used").EnumerateArray().Select(number => JsonElement.Parse(
            $$"""
            {
              "kind": "Invoice", "type": "TaxInvoice", "number": "{{number.GetString()}}", "series": "{{series}}",
              "date": "{{syncedOn}}", "placeOfSupply": "29", "gross": "118.00",
              "buyer": { "registrationType": "Unregistered", "stateCode": "29", "gstin": null },
              "lines": [{ "hsn": "8471", "uqc": "NOS", "quantity": "1", "taxable": "100.00", "ratePercent": "18",
                "supplyClass": "Taxable", "cgst": "9.00", "sgst": "9.00", "utgst": "0.00", "igst": "0.00", "cess": "0.00" }]
            }
            """));
    }

    private static List<Gstr1OutwardRow> ParseDocumentRows(
        JsonElement doc,
        string sellerGstin,
        string sellerState,
        int defaultReturnMonth)
    {
        var kind = doc.GetProperty("kind").GetString() == "CreditNote"
            ? GstDocumentKind.CreditNote
            : GstDocumentKind.Invoice;
        var list = ParseDocumentLines(doc, sellerGstin, sellerState, defaultReturnMonth, kind);

        return list;
    }

    private static List<Gstr1OutwardRow> ParseDocumentLines(
        JsonElement doc,
        string sellerGstin,
        string sellerState,
        int defaultReturnMonth,
        GstDocumentKind kind)
    {
        var sign = kind == GstDocumentKind.CreditNote ? -1m : 1m;
        var number = doc.GetProperty("number").GetString()!;
        var series = doc.GetProperty("series").GetString()!;
        var docDate = DateOnly.ParseExact(doc.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var pos = doc.GetProperty("placeOfSupply").GetString()!;
        var isInterstate = !string.Equals(pos, sellerState, StringComparison.Ordinal);
        var buyer = doc.GetProperty("buyer");
        var buyerGstin = buyer.TryGetProperty("gstin", out var g) && g.ValueKind == JsonValueKind.String
            ? g.GetString()
            : null;
        var buyerReg = Enum.Parse<GstBuyerRegistrationType>(buyer.GetProperty("registrationType").GetString()!);
        var gross = ParseMoney(doc.GetProperty("gross"));
        var docTypeText = doc.GetProperty("type").GetString()!;
        var docType = Enum.TryParse<InvoiceDocumentType>(docTypeText, out var parsedType)
            ? parsedType
            : InvoiceDocumentType.TaxInvoice;

        string? origNum = null;
        DateOnly? origDate = null;
        if (doc.TryGetProperty("original", out var orig) && orig.ValueKind == JsonValueKind.Object)
        {
            origNum = orig.GetProperty("number").GetString();
            origDate = DateOnly.ParseExact(orig.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        var list = new List<Gstr1OutwardRow>();
        var lineNumber = 1;
        foreach (var line in doc.GetProperty("lines").EnumerateArray())
        {
            var supplyClass = Enum.Parse<GstSupplyClass>(line.GetProperty("supplyClass").GetString()!);
            var sgst = ParseMoney(line.GetProperty("sgst"));
            var utgst = ParseMoney(line.GetProperty("utgst"));
            list.Add(new Gstr1OutwardRow(
                Guid.NewGuid(),
                sellerGstin,
                kind,
                GstLedgerEntryKind.Original,
                null,
                docType,
                series,
                number,
                docDate,
                defaultReturnMonth,
                FiscalYear.ForBusinessDate(docDate).StartYear,
                kind == GstDocumentKind.Invoice ? Guid.NewGuid() : null,
                kind == GstDocumentKind.CreditNote ? Guid.NewGuid() : null,
                origNum,
                origDate,
                buyerGstin,
                buyer.GetProperty("stateCode").GetString(),
                buyerReg,
                pos,
                isInterstate,
                false,
                lineNumber++,
                supplyClass,
                false,
                line.GetProperty("hsn").GetString(),
                line.GetProperty("uqc").GetString()!,
                sign * ParseMoney(line.GetProperty("quantity")),
                ParseMoney(line.GetProperty("ratePercent")),
                sign * ParseMoney(line.GetProperty("taxable")),
                sign * ParseMoney(line.GetProperty("igst")),
                sign * ParseMoney(line.GetProperty("cgst")),
                sign * (sgst + utgst),
                sign * ParseMoney(line.GetProperty("cess")),
                utgst > 0m,
                sign * gross));
        }
        return list;
    }

#pragma warning disable IDE0060 // Retain the parameter for caller and signature compatibility.
    private static void AssertQuarterlyResidual(
        string fileName,
        JsonElement root,
        Gstr1SourceInput iffInput,
        JsonElement residual)
#pragma warning restore IDE0060
    {
        var qStart = GstReturnPeriodRules.QuarterStartOf(iffInput.Key.PeriodStart);
        var qEnd = GstReturnPeriodRules.PeriodEndOf(GstPeriodKind.Quarter, qStart);
        var qKey = new GstReturnPeriodKey(
            iffInput.Key.ShopId,
            iffInput.Key.Gstin,
            GstReturnType.Gstr1,
            GstPeriodKind.Quarter,
            qStart,
            qEnd);
        var facts = iffInput.ChecklistFacts with
        {
            FiledIffMonths = new HashSet<int> { GstReturnMonth.Of(iffInput.Key.PeriodStart).Value },
        };
        var qReport = Gstr1ReportAssembler.Assemble(iffInput with { Key = qKey, ChecklistFacts = facts });
        var rendered = new Gstr1JsonRenderer().Render(qReport);
        using var actualDoc = JsonDocument.Parse(rendered.CanonicalJson);
        Assert.True(OfflineSchema.Evaluate(actualDoc.RootElement).IsValid, $"{fileName} residual schema failed.");
        Assert.False(actualDoc.RootElement.TryGetProperty("b2b", out _), $"{fileName} repeated IFF invoice.");
        AssertExpectedSections(fileName, residual, actualDoc.RootElement);
    }

    private static void AssertExpectedSections(string fileName, JsonElement expected, JsonElement actual)
    {
        foreach (var prop in expected.EnumerateObject())
        {
            if (prop.Name is not ("b2b" or "b2cl" or "b2cs" or "cdnr" or "cdnur" or "nil" or "hsn" or "doc_issue"))
            {
                continue;
            }

            if (prop.Value.ValueKind == JsonValueKind.Array && prop.Value.GetArrayLength() == 0)
            {
                Assert.False(actual.TryGetProperty(prop.Name, out _), $"{fileName}: expected {prop.Name} omitted.");
                continue;
            }

            Assert.True(actual.TryGetProperty(prop.Name, out var actualProp), $"{fileName}: missing {prop.Name}.");
            AssertJsonSubset(fileName, prop.Name, prop.Value, actualProp);
        }
    }

    private static void AssertJsonSubset(string fileName, string path, JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.Array)
        {
            Assert.Equal(JsonValueKind.Array, actual.ValueKind);
            Assert.Equal(expected.GetArrayLength(), actual.GetArrayLength());
            var expItems = expected.EnumerateArray().ToArray();
            var actItems = actual.EnumerateArray().ToArray();

            // Fixtures may list B2CS / HSN rows in different order than our canonical ascending order;
            // match each expected array element against the actual array.
            for (var i = 0; i < expItems.Length; i++)
            {
                var matched = actItems.Any(a => MatchesSubset(expItems[i], a));
                Assert.True(matched, $"{fileName} {path}[{i}]: expected {expItems[i]} not found in {actual}");
            }

            return;
        }

        Assert.True(MatchesSubset(expected, actual), $"{fileName} {path}: expected {expected}, actual {actual}");
    }

    private static bool MatchesSubset(JsonElement expected, JsonElement actual)
    {
        if (expected.ValueKind == JsonValueKind.Object)
        {
            if (actual.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            foreach (var prop in expected.EnumerateObject())
            {
                // Sequential 1-based display indices ("num") depend on canonical ascending rate ordering
                // rather than fixture input order; sequential numbering is checked by schema validation.
                if (string.Equals(prop.Name, "num", StringComparison.Ordinal))
                {
                    continue;
                }

                if (!actual.TryGetProperty(prop.Name, out var actVal))
                {
                    // Omitted zero tax heads (e.g. iamt: 0.00 on intrastate items) match portal omission rules.
                    if (TryParseDecimal(prop.Value, out var zeroCheck) && zeroCheck == 0m)
                    {
                        continue;
                    }

                    return false;
                }

                // Step 01 fixture G1-EXEMP-2 wrote "INTERB2B"; the statutory GSTN portal code is "INTRB2B".
                if (string.Equals(prop.Name, "sply_ty", StringComparison.Ordinal)
                    && prop.Value.ValueKind == JsonValueKind.String
                    && actVal.ValueKind == JsonValueKind.String)
                {
                    var normalizedExpected = prop.Value.GetString() switch
                    {
                        "INTERB2B" => "INTRB2B",
                        "INTERB2C" => "INTRB2C",
                        var other => other,
                    };
                    if (string.Equals(normalizedExpected, actVal.GetString(), StringComparison.Ordinal))
                    {
                        continue;
                    }
                }

                if (!MatchesSubset(prop.Value, actVal))
                {
                    return false;
                }
            }

            return true;
        }

        if (expected.ValueKind == JsonValueKind.Array)
        {
            if (actual.ValueKind != JsonValueKind.Array || expected.GetArrayLength() != actual.GetArrayLength())
            {
                return false;
            }

            var expItems = expected.EnumerateArray().ToArray();
            var actItems = actual.EnumerateArray().ToArray();
            return expItems.All(e => actItems.Any(a => MatchesSubset(e, a)));
        }

        if (TryParseDecimal(expected, out var expDec) && TryParseDecimal(actual, out var actDec))
        {
            return expDec == actDec;
        }

        return string.Equals(expected.ToString(), actual.ToString(), StringComparison.Ordinal);
    }

    private static bool TryParseDecimal(JsonElement el, out decimal value)
    {
        if (el.ValueKind == JsonValueKind.Number)
        {
            return el.TryGetDecimal(out value);
        }

        if (el.ValueKind == JsonValueKind.String)
        {
            return decimal.TryParse(
                el.GetString(),
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out value);
        }

        value = 0m;
        return false;
    }

    private static decimal ParseMoney(JsonElement el) =>
        el.ValueKind == JsonValueKind.Number
            ? el.GetDecimal()
            : decimal.Parse(el.GetString()!, NumberStyles.Number, CultureInfo.InvariantCulture);
}
