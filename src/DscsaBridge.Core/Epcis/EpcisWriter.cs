using System.Globalization;
using System.Xml.Linq;
using DscsaBridge.Gs1;

namespace DscsaBridge.Epcis;

/// <summary>What to put in an outbound shipment, such as a transfer to another facility or a return.</summary>
/// <param name="Items">The packages being shipped. Each must have been received in <paramref name="ReceivedDocument"/>.</param>
/// <param name="Products">Product master data to include, keyed by GTIN.</param>
/// <param name="ReceivedDocument">
/// The EPCIS document the items arrived with. Its commissioning events for these items are passed through,
/// so the receiver gets the lot and expiration history the same way you did.
/// </param>
/// <param name="FromGln">GLN of the shipping facility.</param>
/// <param name="ToGln">GLN of the receiving facility.</param>
/// <param name="ShipmentNumber">Your reference for this shipment; sent as the desadv business transaction.</param>
/// <param name="ShippedAt">The time of the shipping event.</param>
/// <param name="CompanyPrefixLength">Length of the GS1 company prefix inside the GLNs, used to build SGLNs.</param>
public sealed record OutboundShipment(
    IReadOnlyList<EpcisItem> Items,
    IReadOnlyDictionary<string, EpcisProduct> Products,
    XDocument? ReceivedDocument,
    string FromGln,
    string ToGln,
    string ShipmentNumber,
    DateTimeOffset ShippedAt,
    int CompanyPrefixLength = 7);

/// <summary>Writes an EPCIS 1.2 document for a shipment you send.</summary>
public static class EpcisWriter
{
    private static readonly XNamespace EpcisNs = "urn:epcglobal:epcis:xsd:1";
    private static readonly XNamespace CbvMda = "urn:epcglobal:cbv:mda";
    private const string MasterDataAttributePrefix = "urn:epcglobal:cbv:mda#";

    public static XDocument CreateShipment(OutboundShipment shipment)
    {
        ArgumentNullException.ThrowIfNull(shipment);
        if (shipment.Items.Count == 0)
        {
            throw new ArgumentException("A shipment needs at least one item.", nameof(shipment));
        }

        var from = Gs1Codes.GlnToSgln(shipment.FromGln, shipment.CompanyPrefixLength);
        var to = Gs1Codes.GlnToSgln(shipment.ToGln, shipment.CompanyPrefixLength);
        var epcs = shipment.Items.Select(i => i.Epc).ToList();
        var wanted = epcs.ToHashSet(StringComparer.Ordinal);
        var time = shipment.ShippedAt.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        var offset = shipment.ShippedAt.ToString("zzz", CultureInfo.InvariantCulture);

        var events = new List<XElement>();
        if (shipment.ReceivedDocument is not null)
        {
            events.AddRange(PassThroughCommissioning(shipment.ReceivedDocument, wanted));
        }

        events.Add(new XElement("ObjectEvent",
            new XElement("eventTime", time),
            new XElement("eventTimeZoneOffset", offset),
            new XElement("epcList", epcs.Select(e => new XElement("epc", e))),
            new XElement("action", "OBSERVE"),
            new XElement("bizStep", "urn:epcglobal:cbv:bizstep:shipping"),
            new XElement("disposition", "urn:epcglobal:cbv:disp:in_transit"),
            new XElement("readPoint", new XElement("id", from)),
            new XElement("bizTransactionList",
                new XElement("bizTransaction",
                    new XAttribute("type", "urn:epcglobal:cbv:btt:desadv"),
                    $"urn:epcglobal:cbv:bt:{shipment.FromGln}:{shipment.ShipmentNumber}")),
            new XElement("extension",
                new XElement("sourceList",
                    new XElement("source", new XAttribute("type", "urn:epcglobal:cbv:sdt:owning_party"), from),
                    new XElement("source", new XAttribute("type", "urn:epcglobal:cbv:sdt:location"), from)),
                new XElement("destinationList",
                    new XElement("destination", new XAttribute("type", "urn:epcglobal:cbv:sdt:owning_party"), to),
                    new XElement("destination", new XAttribute("type", "urn:epcglobal:cbv:sdt:location"), to)))));

        var root = new XElement(EpcisNs + "EPCISDocument",
            new XAttribute(XNamespace.Xmlns + "epcis", EpcisNs.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "cbvmda", CbvMda.NamespaceName),
            new XAttribute("schemaVersion", "1.2"),
            new XAttribute("creationDate", time),
            new XElement("EPCISHeader",
                new XElement("extension",
                    new XElement("EPCISMasterData",
                        new XElement("VocabularyList",
                            new XElement("Vocabulary",
                                new XAttribute("type", "urn:epcglobal:epcis:vtype:EPCClass"),
                                new XElement("VocabularyElementList", MasterData(shipment))))))),
            new XElement("EPCISBody", new XElement("EventList", events)));

        return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
    }

    private static IEnumerable<XElement> MasterData(OutboundShipment shipment)
    {
        foreach (var gtin in shipment.Items.Select(i => i.Gtin).Distinct(StringComparer.Ordinal))
        {
            var sample = Sgtin.Parse(shipment.Items.First(i => i.Gtin == gtin).Epc);
            if (!shipment.Products.TryGetValue(gtin, out var product))
            {
                continue;
            }

            var attributes = new List<XElement>();
            void Add(string name, string? value)
            {
                if (!string.IsNullOrEmpty(value))
                {
                    attributes.Add(new XElement("attribute", new XAttribute("id", MasterDataAttributePrefix + name), value));
                }
            }

            Add("additionalTradeItemIdentification", product.Ndc);
            Add("additionalTradeItemIdentificationTypeCode", product.Ndc?.Length == 11 ? "FDA_NDC_11" : null);
            Add("regulatedProductName", product.Name);
            Add("strengthDescription", product.Strength);
            Add("dosageFormType", product.DosageForm);
            Add("netContentDescription", product.NetContent);
            Add("manufacturerOfTradeItemPartyName", product.Manufacturer);

            yield return new XElement("VocabularyElement",
                new XAttribute("id", $"urn:epc:idpat:sgtin:{sample.CompanyPrefix}.{sample.IndicatorAndItemReference}.*"),
                attributes);
        }
    }

    /// <summary>Copies the received commissioning events, keeping only the EPCs being shipped.</summary>
    private static IEnumerable<XElement> PassThroughCommissioning(XDocument received, HashSet<string> wanted)
    {
        var commissioningEvents = received.Descendants()
            .Where(e => e.Name.LocalName == "ObjectEvent" && e.Descendants().Any(d => d.Name.LocalName == "ilmd"));

        foreach (var original in commissioningEvents)
        {
            var copy = new XElement(original);
            var epcList = copy.Elements().FirstOrDefault(e => e.Name.LocalName == "epcList");
            if (epcList is null)
            {
                continue;
            }

            foreach (var epc in epcList.Elements().Where(e => !wanted.Contains(e.Value.Trim())).ToList())
            {
                epc.Remove();
            }

            if (epcList.HasElements)
            {
                yield return copy;
            }
        }
    }
}
