using System.Text.Json;
using ErrorOr;
using Intelibill.Domain.Common;
using Intelibill.Domain.Enums;
using Intelibill.Domain.ValueObjects;
using static Intelibill.Application.Features.GstReturns.Gstr2b.Parsing.Gstr2bJsonFields;
using Errors = Intelibill.Application.Common.Errors.Errors;

namespace Intelibill.Application.Features.GstReturns.Gstr2b.Parsing;

public static class Gstr2bJsonParser
{
    private static readonly SectionReader[] Sections =
    [
        new("b2b", Gstr2bSection.B2b, "inv", ReadTrade),
        new("b2ba", Gstr2bSection.B2ba, "inv", ReadTrade),
        new("cdnr", Gstr2bSection.Cdnr, "nt", ReadTrade),
        new("cdnra", Gstr2bSection.Cdnra, "nt", ReadTrade),
        new("isd", Gstr2bSection.Isd, "doclist", ReadIsd),
        new("isda", Gstr2bSection.Isda, "doclist", ReadIsd),
        new("impg", Gstr2bSection.Impg, null, ReadBillOfEntry),
        new("impgsez", Gstr2bSection.ImpgSez, "boe", ReadBillOfEntry),
    ];

    private static readonly HashSet<string> SupportedSections = Sections.Select(section => section.Name)
        .Append("itcrev").ToHashSet(StringComparer.Ordinal);

    public static ErrorOr<Gstr2bStatement> Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var body = FindStatement(document.RootElement);
            var gstin = RequiredText(body, "gstin");
            var period = ParseMonth(RequiredText(body, "rtnprd"));
            var schema = Text(body, "version");
            var generatedOn = Date(body, "gendt");
            var rows = new List<Gstr2bDocumentData>();
            var docData = RequireObject(Field(body, "docdata"), "docdata");
            ReadSections(docData, rows, null);
            ReadOptionalSections(docData, "itcrev", rows, Gstr2bItcAvailability.Reversal);
            ReadOptionalSections(body, "docRejdata", rows, Gstr2bItcAvailability.Rejected);
            return new Gstr2bStatement(Gstin.Normalize(gstin) ?? gstin, period, schema, generatedOn, rows);
        }
        catch (Gstr2bJsonFieldException exception)
        {
            return Errors.Gstr2b.StatementSchemaInvalid(exception.Position);
        }
        catch (Gstr2bDocumentLimitException)
        {
            return Errors.Gstr2b.DocumentLimitExceeded;
        }
        catch (JsonException)
        {
            return Errors.Gstr2b.StatementSchemaInvalid("JSON");
        }
    }

    internal static JsonElement FindStatement(JsonElement root)
    {
        var body = RequireObject(root, "JSON");
        // The GSTN file and GSP wrappers can add success/checksum envelopes around the same statement.
        for (var level = 0; level <= 4; level++)
        {
            if (Field(body, "docdata").ValueKind != JsonValueKind.Undefined)
            {
                return body;
            }

            body = RequireObject(Field(body, "data"), "docdata");
        }

        throw new Gstr2bJsonFieldException("docdata");
    }

    private static void ReadOptionalSections(
        JsonElement body,
        string field,
        List<Gstr2bDocumentData> rows,
        Gstr2bItcAvailability availability)
    {
        var sectionData = Field(body, field);
        switch (sectionData.ValueKind)
        {
            case JsonValueKind.Undefined:
                return;
            case JsonValueKind.Array:
                foreach (var set in ReadArray(sectionData, field))
                {
                    ReadSections(RequireObject(set, field), rows, availability);
                }

                return;
            default:
                ReadSections(RequireObject(sectionData, field), rows, availability);
                return;
        }
    }

    private static void ReadSections(
        JsonElement sectionData,
        List<Gstr2bDocumentData> rows,
        Gstr2bItcAvailability? availability)
    {
        if (sectionData.EnumerateObject().Any(property => !SupportedSections.Contains(property.Name)
            && HasDocumentRows(property.Value)))
        {
            throw new Gstr2bJsonFieldException("docdata.unsupportedSection");
        }

        foreach (var reader in Sections)
        {
            var section = Field(sectionData, reader.Name);
            if (section.ValueKind == JsonValueKind.Undefined)
            {
                continue;
            }

            var groupIndex = 0;
            foreach (var group in ReadArray(section, reader.Name))
            {
                ReadGroup(group, reader, rows, availability, $"{reader.Name}[{++groupIndex}]");
            }
        }
    }

    private static bool HasDocumentRows(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Array => value.GetArrayLength() != 0,
        JsonValueKind.Object => value.EnumerateObject().Any(property => HasDocumentRows(property.Value)),
        _ => false,
    };

    private static void ReadGroup(
        JsonElement group,
        SectionReader reader,
        List<Gstr2bDocumentData> rows,
        Gstr2bItcAvailability? availability,
        string position)
    {
        RequireObject(group, position);
        try
        {
            var groupDocuments = reader.GroupField is { } field ? Field(group, field) : default;
            if (reader.GroupField is null
                || reader.Section == Gstr2bSection.ImpgSez && groupDocuments.ValueKind == JsonValueKind.Undefined)
            {
                AddDocument(rows, reader.Read(reader.Section, group, group), availability);
                return;
            }

            var itemIndex = 0;
            foreach (var document in ReadArray(groupDocuments, reader.GroupField))
            {
                itemIndex++;
                try
                {
                    AddDocument(rows, reader.Read(reader.Section, group, RequireObject(document, "document")), availability);
                }
                catch (Gstr2bJsonFieldException exception)
                {
                    throw new Gstr2bJsonFieldException($"{reader.GroupField}[{itemIndex}].{exception.Position}");
                }
            }
        }
        catch (Gstr2bJsonFieldException exception)
        {
            throw new Gstr2bJsonFieldException($"{position}.{exception.Position}");
        }
    }

    private static void AddDocument(
        List<Gstr2bDocumentData> rows,
        Gstr2bDocumentData document,
        Gstr2bItcAvailability? availability)
    {
        if (rows.Count >= Gstr2bStatementValidator.MaxDocuments)
        {
            throw new Gstr2bDocumentLimitException();
        }

        rows.Add(availability is { } value ? document with { ItcAvailability = value } : document);
    }

    private static Gstr2bDocumentData ReadTrade(Gstr2bSection section, JsonElement group, JsonElement document)
    {
        var note = section is Gstr2bSection.Cdnr or Gstr2bSection.Cdnra;
        var amendment = section is Gstr2bSection.B2ba or Gstr2bSection.Cdnra;
        var kind = note ? ReadNoteKind(RequiredText(document, "typ", "ntty")) : Gstr2bDocumentKind.Invoice;
        var originalKind = Text(document, "onttyp");
        if (section == Gstr2bSection.Cdnra && originalKind is not null && ReadNoteKind(originalKind) != kind)
        {
            // This statement cannot prove that a revised note kind replaces a document of the same kind.
            throw new Gstr2bJsonFieldException("onttyp");
        }

        var details = ReadGroupDetails(group, Gstin.Normalize(RequiredText(group, "ctin")));
        return new Gstr2bDocumentData(
            section,
            kind,
            details.Gstin,
            details.Name,
            details.FilingPeriod,
            details.FiledOn,
            note ? RequiredText(document, "ntnum", "nt_num") : RequiredText(document, "inum"),
            RequiredDate(document, "dt", note ? "nt_dt" : "idt"),
            amendment ? RequiredText(document, note ? "ontnum" : "oinum") : null,
            amendment ? RequiredDate(document, note ? "ontdt" : "oidt") : null,
            RequiredMoney(document, "val"),
            StateCode(document),
            ReadReverseCharge(document),
            ReadAvailability(Text(document, "itcavl")),
            Text(document, "rsn"),
            Gstr2bJsonAmounts.Read(document, section),
            Text(document, "srctyp"),
            Text(document, "irn"));
    }

    private static Gstr2bDocumentData ReadIsd(Gstr2bSection section, JsonElement group, JsonElement document)
    {
        var sourceType = RequiredText(document, "doctyp");
        var kind = sourceType switch
        {
            "ISDI" => Gstr2bDocumentKind.IsdDocument,
            "ISDC" => Gstr2bDocumentKind.CreditNote,
            "ISDD" => Gstr2bDocumentKind.DebitNote,
            _ => throw new Gstr2bJsonFieldException("doctyp"),
        };
        var amendment = section == Gstr2bSection.Isda;
        var details = ReadGroupDetails(group, Gstin.Normalize(RequiredText(group, "ctin")));
        return new Gstr2bDocumentData(
            section,
            kind,
            details.Gstin,
            details.Name,
            details.FilingPeriod,
            details.FiledOn,
            RequiredText(document, "docnum"),
            RequiredDate(document, "docdt"),
            amendment ? RequiredText(document, "odocnum") : null,
            amendment ? RequiredDate(document, "odocdt") : null,
            Money(document, "val") ?? 0m,
            null,
            false,
            ReadAvailability(Text(document, "itcelg", "itcavl")),
            Text(document, "rsn"),
            Gstr2bJsonAmounts.Read(document, section),
            sourceType,
            null);
    }

    private static Gstr2bDocumentData ReadBillOfEntry(Gstr2bSection section, JsonElement group, JsonElement document)
    {
        var gstin = section == Gstr2bSection.ImpgSez ? RequiredText(group, "ctin") : Text(group, "ctin");
        var details = ReadGroupDetails(group, Gstin.Normalize(gstin));
        return new Gstr2bDocumentData(
            section,
            Gstr2bDocumentKind.BillOfEntry,
            details.Gstin,
            details.Name,
            details.FilingPeriod,
            details.FiledOn,
            ReferenceNumber(document, "boenum"),
            RequiredDate(document, "boedt"),
            null,
            null,
            Money(document, "val") ?? 0m,
            null,
            false,
            ReadImportAvailability(document),
            Text(document, "rsn"),
            Gstr2bJsonAmounts.Read(document, section),
            Text(document, "srctyp"),
            null);
    }

    private static Gstr2bItcAvailability ReadImportAvailability(JsonElement document)
    {
        // GSTN's IMPG/IMPGSEZ tables represent available ITC and generally omit a document availability code.
        var availability = Field(document, "itcavl");
        return availability.ValueKind == JsonValueKind.Undefined
            ? Gstr2bItcAvailability.Available
            : ReadAvailability(Text(document, "itcavl"));
    }

    private static Gstr2bItcAvailability ReadAvailability(string? value) => value?.ToUpperInvariant() switch
    {
        "Y" => Gstr2bItcAvailability.Available,
        "N" => Gstr2bItcAvailability.NotAvailable,
        "T" => Gstr2bItcAvailability.Temporary,
        _ => Gstr2bItcAvailability.Unknown,
    };

    private static Gstr2bDocumentKind ReadNoteKind(string value) => value.ToUpperInvariant() switch
    {
        "C" => Gstr2bDocumentKind.CreditNote,
        "D" => Gstr2bDocumentKind.DebitNote,
        _ => throw new Gstr2bJsonFieldException("typ"),
    };

    private static bool ReadReverseCharge(JsonElement document) => RequiredText(document, "rev", "rchrg").ToUpperInvariant() switch
    {
        "Y" => true,
        "N" => false,
        _ => throw new Gstr2bJsonFieldException("rev"),
    };

    private static GroupDetails ReadGroupDetails(JsonElement group, string? gstin)
    {
        var filingPeriod = Text(group, "supprd");
        if (filingPeriod is not null)
        {
            ParseMonth(filingPeriod);
        }

        return new(gstin, Text(group, "trdnm"), filingPeriod, Date(group, "supfildt"));
    }

    private sealed record SectionReader(
        string Name,
        Gstr2bSection Section,
        string? GroupField,
        Func<Gstr2bSection, JsonElement, JsonElement, Gstr2bDocumentData> Read);

    private readonly record struct GroupDetails(string? Gstin, string? Name, string? FilingPeriod, DateOnly? FiledOn);
}
