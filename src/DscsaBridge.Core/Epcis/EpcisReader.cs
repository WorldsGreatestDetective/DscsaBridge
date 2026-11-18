using System.Globalization;
using System.Xml.Linq;
using DscsaBridge.Gs1;

namespace DscsaBridge.Epcis;

/// <summary>
/// Reads the EPCIS document a supplier sends with a shipment (the DSCSA "transaction information"
/// and "transaction statement" in electronic form).
/// </summary>
/// <remarks>
/// Built around the EPCIS 1.2 XML shape used in the GS1 US DSCSA implementation guideline:
/// commissioning ObjectEvents carry lot and expiration in ILMD, AggregationEvents pack items into
/// cases (SSCCs), and a shipping ObjectEvent lists what left the building along with the PO and ASN
/// numbers. Elements are matched by local name, so EPCIS 2.0 XML with the same events also reads.
/// </remarks>
public static class EpcisReader
{
    private const string MasterDataAttributePrefix = "urn:epcglobal:cbv:mda#";
    private const string SgtinPatternPrefix = "urn:epc:idpat:sgtin:";

    public static EpcisShipment Read(string xml)
    {
        XDocument document;
        try
        {
            document = XDocument.Parse(xml);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new EpcisFormatException($"The EPCIS file is not well-formed XML: {ex.Message}");
        }

        return Read(document);
    }

    public static EpcisShipment Read(XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var warnings = new List<string>();
        var products = ReadProductMasterData(document);
        var lotsByEpc = new Dictionary<string, (string? Lot, DateOnly? Expiration)>(StringComparer.Ordinal);
        var childrenByParent = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        XElement? shippingEvent = null;

        foreach (var evt in document.Descendants().Where(e => e.Name.LocalName is "ObjectEvent" or "AggregationEvent"))
        {
            var action = ChildValue(evt, "action");
            if (evt.Name.LocalName == "AggregationEvent")
            {
                var parent = ChildValue(evt, "parentID");
                if (parent is not null && action is "ADD" or "OBSERVE")
                {
                    if (!childrenByParent.TryGetValue(parent, out var children))
                    {
                        children = [];
                        childrenByParent[parent] = children;
                    }

                    children.AddRange(EpcList(evt, "childEPCs"));
                }

                continue;
            }

            var ilmd = evt.Descendants().FirstOrDefault(e => e.Name.LocalName == "ilmd");
            if (ilmd is not null)
            {
                var lot = ChildValue(ilmd, "lotNumber");
                var expiration = ParseDate(ChildValue(ilmd, "itemExpirationDate"));
                foreach (var epc in EpcList(evt, "epcList"))
                {
                    lotsByEpc[epc] = (lot, expiration);
                }
            }

            if ((ChildValue(evt, "bizStep") ?? string.Empty).EndsWith("shipping", StringComparison.Ordinal))
            {
                if (shippingEvent is not null)
                {
                    warnings.Add("The document has more than one shipping event; the last one was used.");
                }

                shippingEvent = evt;
            }
        }

        if (shippingEvent is null)
        {
            throw new EpcisFormatException("No shipping event was found (an ObjectEvent whose bizStep ends in 'shipping').");
        }

        var items = new List<EpcisItem>();
        var visited = new HashSet<string>(StringComparer.Ordinal);

        void Expand(string epc)
        {
            if (!visited.Add(epc))
            {
                return;
            }

            if (childrenByParent.TryGetValue(epc, out var children))
            {
                foreach (var child in children)
                {
                    Expand(child);
                }

                return;
            }

            if (Sgtin.TryParse(epc, out var sgtin))
            {
                var found = lotsByEpc.TryGetValue(epc, out var lotInfo);
                if (!found)
                {
                    warnings.Add($"No lot or expiration was found for {epc}.");
                }

                items.Add(new EpcisItem(epc, sgtin.Gtin, sgtin.SerialNumber, lotInfo.Lot, lotInfo.Expiration));
            }
            else
            {
                warnings.Add($"Shipped EPC {epc} is not a package (SGTIN) and its contents are unknown, so it was skipped.");
            }
        }

        foreach (var epc in EpcList(shippingEvent, "epcList"))
        {
            Expand(epc);
        }

        var purchaseOrders = new List<string>();
        var shipmentNumbers = new List<string>();
        foreach (var transaction in shippingEvent.Descendants().Where(e => e.Name.LocalName == "bizTransaction"))
        {
            var type = (string?)transaction.Attribute("type") ?? string.Empty;
            var number = LastSegment(transaction.Value.Trim());
            if (type.EndsWith(":po", StringComparison.Ordinal))
            {
                purchaseOrders.Add(number);
            }
            else if (type.EndsWith(":desadv", StringComparison.Ordinal))
            {
                shipmentNumbers.Add(number);
            }
        }

        DateTimeOffset? shippedAt =
            DateTimeOffset.TryParse(ChildValue(shippingEvent, "eventTime"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                ? time
                : null;

        return new EpcisShipment(
            shippedAt,
            purchaseOrders,
            shipmentNumbers,
            Gs1Codes.SglnToGln(PartyOfType(shippingEvent, "source", "owning_party")),
            Gs1Codes.SglnToGln(PartyOfType(shippingEvent, "destination", "owning_party")),
            items,
            products,
            warnings);
    }

    private static Dictionary<string, EpcisProduct> ReadProductMasterData(XDocument document)
    {
        var products = new Dictionary<string, EpcisProduct>(StringComparer.Ordinal);
        foreach (var element in document.Descendants().Where(e => e.Name.LocalName == "VocabularyElement"))
        {
            var id = (string?)element.Attribute("id");
            if (id is null || !id.StartsWith(SgtinPatternPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            // urn:epc:idpat:sgtin:0399999.010101.* -> reuse the SGTIN parser with a placeholder serial
            var parts = id[SgtinPatternPrefix.Length..].Split('.');
            if (parts.Length < 2 || !Sgtin.TryParse($"{Sgtin.UriPrefix}{parts[0]}.{parts[1]}.0", out var pattern))
            {
                continue;
            }

            var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var attribute in element.Elements().Where(e => e.Name.LocalName == "attribute"))
            {
                var name = (string?)attribute.Attribute("id");
                if (name is not null)
                {
                    attributes.TryAdd(name.StartsWith(MasterDataAttributePrefix, StringComparison.Ordinal)
                        ? name[MasterDataAttributePrefix.Length..]
                        : name, attribute.Value.Trim());
                }
            }

            var ndc = attributes.GetValueOrDefault("additionalTradeItemIdentification");
            products[pattern.Gtin] = new EpcisProduct(
                pattern.Gtin,
                ndc is null ? null : Ndc.DigitsOnly(ndc),
                attributes.GetValueOrDefault("regulatedProductName"),
                attributes.GetValueOrDefault("strengthDescription"),
                attributes.GetValueOrDefault("dosageFormType"),
                attributes.GetValueOrDefault("netContentDescription"),
                attributes.GetValueOrDefault("manufacturerOfTradeItemPartyName"));
        }

        return products;
    }

    private static string? ChildValue(XElement parent, string localName) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName == localName)?.Value.Trim();

    private static IEnumerable<string> EpcList(XElement evt, string listName) =>
        evt.Elements()
            .Where(e => e.Name.LocalName == listName)
            .Elements()
            .Where(e => e.Name.LocalName == "epc")
            .Select(e => e.Value.Trim())
            .Where(v => v.Length > 0)
            .ToList();

    private static string? PartyOfType(XElement evt, string elementName, string typeSuffix) =>
        evt.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == elementName
                && ((string?)e.Attribute("type") ?? string.Empty).EndsWith(typeSuffix, StringComparison.Ordinal))
            ?.Value.Trim();

    private static DateOnly? ParseDate(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return null;
        }

        // Expiration dates are usually yyyy-MM-dd but some senders include a time.
        var datePart = value.Length >= 10 ? value[..10] : value;
        return DateOnly.TryParseExact(datePart, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;
    }

    private static string LastSegment(string value)
    {
        var index = value.LastIndexOf(':');
        return index >= 0 ? value[(index + 1)..] : value;
    }
}
