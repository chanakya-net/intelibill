using System.Xml.Linq;

namespace Intelibill.Infrastructure.Services.Exports;

internal static class TallyLedgerBuilder
{
    internal static XElement BuildTallyMessage(XElement payload) =>
        new("TALLYMESSAGE", new XAttribute(XNamespace.Xmlns + "UDF", "TallyUDF"), payload);
}
