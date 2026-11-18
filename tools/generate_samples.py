"""Regenerates the files in samples/ so every check digit, segment count and total stays consistent.

Usage (from the repo folder):  python tools/generate_samples.py
Edit the quantities, lots or scenarios near the bottom, run it, then update the tests if the expectations changed.
"""
import os
import sys

ROOT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")


def check_digit(digits: str) -> int:
    total = 0
    weight_three = True
    for ch in reversed(digits):
        d = int(ch)
        total += d * 3 if weight_three else d
        weight_three = not weight_three
    return (10 - total % 10) % 10


assert check_digit("03600029145") == 2  # well-known UPC example 036000291452


def gln(base12: str) -> str:
    return base12 + str(check_digit(base12))


WHOLESALER_GLN = gln("061414100000")   # GS1 example company prefix 0614141
PHARMACY_GLN = gln("061414100002")
MANUFACTURER_GLN = gln("061414100001")


def sgln(g: str, prefix_len: int = 7) -> str:
    return f"urn:epc:id:sgln:{g[:prefix_len]}.{g[prefix_len:12]}.0"


class Product:
    def __init__(self, key, ndc10, ndc11, labeler_len, name, strength, form, count, price, desc, master_data):
        self.key, self.ndc10, self.ndc11 = key, ndc10, ndc11
        self.name, self.strength, self.form, self.count = name, strength, form, count
        self.price, self.desc, self.master_data = price, desc, master_data
        labeler = ndc10[:labeler_len]
        self.prefix = "03" + labeler
        self.item_ref = "0" + ndc10[labeler_len:]
        body = self.item_ref[0] + self.prefix + self.item_ref[1:]
        assert len(body) == 13
        self.gtin = body + str(check_digit(body))
        assert self.gtin[1:3] == "03" and self.gtin[3:13] == ndc10

    def sgtin(self, serial):
        return f"urn:epc:id:sgtin:{self.prefix}.{self.item_ref}.{serial}"


A = Product("A", "9999910101", "99999010101", 5, "Amoxicillin", "500 mg", "CAPSULE", "100 count",
            "45.00", "AMOXICILLIN 500MG CAP 100CT", True)
B = Product("B", "9999902029", "99999020209", 5, "Lisinopril", "10 mg", "TABLET", "90 count",
            "12.50", "LISINOPRIL 10MG TAB 90CT", True)
C = Product("C", "9998030330", "09998030330", 4, "Ondansetron ODT", "4 mg", "TABLET, ORALLY DISINTEGRATING",
            "30 count", "38.75", "ONDANSETRON 4MG ODT 30CT", False)
PRODUCTS = [A, B, C]


def isa(control: str, date6: str, time4: str) -> str:
    fields = ["ISA", "00", " " * 10, "00", " " * 10, "ZZ", "EXAMPLEWHSL".ljust(15), "ZZ", "DEMOPHARM01".ljust(15),
              date6, time4, "U", "00401", control.zfill(9), "0", "T", ">"]
    seg = "*".join(fields) + "~"
    assert len(seg) == 106, len(seg)
    return seg


def interchange(gs_code, control, tx_segments):
    st_count = len(tx_segments) + 2
    lines = [
        isa(control, "261110", "0930"),
        f"GS*{gs_code}*EXAMPLEWHSL*DEMOPHARM01*20261110*0930*{int(control)}*X*004010~",
        f"ST*{'810' if gs_code == 'IN' else '856'}*0001~",
        *[s + "~" for s in tx_segments],
        f"SE*{st_count}*0001~",
        f"GE*1*{int(control)}~",
        f"IEA*1*{control.zfill(9)}~",
    ]
    return "\n".join(lines) + "\n"


def invoice(inv_no, po, control, qty, stated_total_cents=None):
    segs = [f"BIG*20261110*{inv_no}*20261108*{po}",
            f"N1*ST*DEMO COUNTY HEALTH PHARMACY*UL*{PHARMACY_GLN}",
            f"N1*RE*EXAMPLE WHOLESALE DRUG CO*UL*{WHOLESALER_GLN}"]
    total = 0
    for i, p in enumerate(PRODUCTS, start=1):
        q = qty[p.key]
        segs.append(f"IT1*{i}*{q}*EA*{p.price}**N4*{p.ndc11}")
        segs.append(f"PID*F****{p.desc}")
        total += round(q * float(p.price) * 100)
    segs.append(f"TDS*{stated_total_cents if stated_total_cents is not None else total}")
    segs.append(f"CTT*{len(PRODUCTS)}")
    return interchange("IN", control, segs), total


def ship_notice(asn_no, po, control, qty, lots):
    segs = [f"BSN*00*{asn_no}*20261110*0915",
            "HL*1**S",
            "DTM*011*20261110",
            f"N1*SF*EXAMPLE WHOLESALE DRUG CO*UL*{WHOLESALER_GLN}",
            f"N1*ST*DEMO COUNTY HEALTH PHARMACY*UL*{PHARMACY_GLN}",
            "HL*2*1*O",
            f"PRF*{po}"]
    hl = 3
    for p in PRODUCTS:
        lot, exp = lots[p.key]
        segs += [f"HL*{hl}*2*I",
                 f"LIN**N4*{p.ndc11}*LT*{lot}",
                 f"SN1**{qty[p.key]}*EA",
                 f"DTM*036*{exp.replace('-', '')}",
                 f"PID*F****{p.desc}"]
        hl += 1
    segs.append(f"CTT*{hl - 1}")
    return interchange("SH", control, segs)


MDA = "urn:epcglobal:cbv:mda#"


def epcis(po, asn_no, serials, lots, sscc):
    out = ['<?xml version="1.0" encoding="UTF-8"?>',
           '<!-- Made-up demo data. Product codes, serial numbers and GLNs are fictional. -->',
           '<epcis:EPCISDocument xmlns:epcis="urn:epcglobal:epcis:xsd:1" xmlns:cbvmda="urn:epcglobal:cbv:mda"',
           '                     schemaVersion="1.2" creationDate="2026-11-10T09:15:00.000-05:00">',
           '  <EPCISHeader>',
           '    <extension>',
           '      <EPCISMasterData>',
           '        <VocabularyList>',
           '          <Vocabulary type="urn:epcglobal:epcis:vtype:EPCClass">',
           '            <VocabularyElementList>']
    for p in PRODUCTS:
        if not p.master_data:
            continue  # product C deliberately has no master data, so readers must fall back to the GTIN
        out += [f'              <VocabularyElement id="urn:epc:idpat:sgtin:{p.prefix}.{p.item_ref}.*">',
                f'                <attribute id="{MDA}additionalTradeItemIdentification">{p.ndc11}</attribute>',
                f'                <attribute id="{MDA}additionalTradeItemIdentificationTypeCode">FDA_NDC_11</attribute>',
                f'                <attribute id="{MDA}regulatedProductName">{p.name}</attribute>',
                f'                <attribute id="{MDA}strengthDescription">{p.strength}</attribute>',
                f'                <attribute id="{MDA}dosageFormType">{p.form}</attribute>',
                f'                <attribute id="{MDA}netContentDescription">{p.count}</attribute>',
                f'                <attribute id="{MDA}manufacturerOfTradeItemPartyName">Example Pharma Labs</attribute>',
                '              </VocabularyElement>']
    out += ['            </VocabularyElementList>',
            '          </Vocabulary>',
            '        </VocabularyList>',
            '      </EPCISMasterData>',
            '    </extension>',
            '  </EPCISHeader>',
            '  <EPCISBody>',
            '    <EventList>']
    all_epcs = []
    for p in PRODUCTS:
        lot, exp = lots[p.key]
        epcs = [p.sgtin(s) for s in serials[p.key]]
        all_epcs += epcs
        out += ['      <ObjectEvent>',
                '        <eventTime>2026-10-01T08:00:00.000-04:00</eventTime>',
                '        <eventTimeZoneOffset>-04:00</eventTimeZoneOffset>',
                '        <epcList>',
                *[f'          <epc>{e}</epc>' for e in epcs],
                '        </epcList>',
                '        <action>ADD</action>',
                '        <bizStep>urn:epcglobal:cbv:bizstep:commissioning</bizStep>',
                '        <disposition>urn:epcglobal:cbv:disp:active</disposition>',
                f'        <readPoint><id>{sgln(MANUFACTURER_GLN)}</id></readPoint>',
                '        <extension>',
                '          <ilmd>',
                f'            <cbvmda:lotNumber>{lot}</cbvmda:lotNumber>',
                f'            <cbvmda:itemExpirationDate>{exp}</cbvmda:itemExpirationDate>',
                '          </ilmd>',
                '        </extension>',
                '      </ObjectEvent>']
    out += ['      <AggregationEvent>',
            '        <eventTime>2026-11-09T16:30:00.000-05:00</eventTime>',
            '        <eventTimeZoneOffset>-05:00</eventTimeZoneOffset>',
            f'        <parentID>{sscc}</parentID>',
            '        <childEPCs>',
            *[f'          <epc>{e}</epc>' for e in all_epcs],
            '        </childEPCs>',
            '        <action>ADD</action>',
            '        <bizStep>urn:epcglobal:cbv:bizstep:packing</bizStep>',
            '        <disposition>urn:epcglobal:cbv:disp:in_progress</disposition>',
            f'        <readPoint><id>{sgln(WHOLESALER_GLN)}</id></readPoint>',
            '      </AggregationEvent>',
            '      <ObjectEvent>',
            '        <eventTime>2026-11-10T09:15:00.000-05:00</eventTime>',
            '        <eventTimeZoneOffset>-05:00</eventTimeZoneOffset>',
            '        <epcList>',
            f'          <epc>{sscc}</epc>',
            '        </epcList>',
            '        <action>OBSERVE</action>',
            '        <bizStep>urn:epcglobal:cbv:bizstep:shipping</bizStep>',
            '        <disposition>urn:epcglobal:cbv:disp:in_transit</disposition>',
            f'        <readPoint><id>{sgln(WHOLESALER_GLN)}</id></readPoint>',
            '        <bizTransactionList>',
            f'          <bizTransaction type="urn:epcglobal:cbv:btt:po">urn:epcglobal:cbv:bt:{PHARMACY_GLN}:{po}</bizTransaction>',
            f'          <bizTransaction type="urn:epcglobal:cbv:btt:desadv">urn:epcglobal:cbv:bt:{WHOLESALER_GLN}:{asn_no}</bizTransaction>',
            '        </bizTransactionList>',
            '        <extension>',
            '          <sourceList>',
            f'            <source type="urn:epcglobal:cbv:sdt:owning_party">{sgln(WHOLESALER_GLN)}</source>',
            f'            <source type="urn:epcglobal:cbv:sdt:location">{sgln(WHOLESALER_GLN)}</source>',
            '          </sourceList>',
            '          <destinationList>',
            f'            <destination type="urn:epcglobal:cbv:sdt:owning_party">{sgln(PHARMACY_GLN)}</destination>',
            f'            <destination type="urn:epcglobal:cbv:sdt:location">{sgln(PHARMACY_GLN)}</destination>',
            '          </destinationList>',
            '        </extension>',
            '      </ObjectEvent>',
            '    </EventList>',
            '  </EPCISBody>',
            '</epcis:EPCISDocument>']
    return "\n".join(out) + "\n"


def sscc(serial_ref10):
    body = serial_ref10[0] + "0614141" + serial_ref10[1:]
    assert len(body) == 17
    return f"urn:epc:id:sscc:0614141.{serial_ref10}", body + str(check_digit(body))


def write(rel, text):
    path = os.path.join(ROOT, rel)
    with open(path, "w", newline="\n") as f:
        f.write(text)


# ---- clean set: everything agrees ----
qty = {"A": 3, "B": 4, "C": 2}
lots = {"A": ("LOTA1", "2028-03-31"), "B": ("LOTB7", "2027-11-30"), "C": ("LOTC2", "2029-01-15")}
serials = {k: [f"{k}1000{i}" for i in range(1, qty[k] + 1)] for k in qty}
inv, total = invoice("INV-50001", "PO-1001", "101", qty)
assert total == 26250, total
write("samples/clean/invoice-810.edi", inv)
write("samples/clean/ship-notice-856.edi", ship_notice("ASN-70001", "PO-1001", "102", qty, lots))
sscc_clean, _ = sscc("1000000001")
write("samples/clean/shipment-epcis.xml", epcis("PO-1001", "ASN-70001", serials, lots, sscc_clean))

# ---- discrepancy set ----
# A: EPCIS lot LOTA9 but ship notice says LOTA1        -> LotMismatch (quarantine)
# B: billed 5, shipped 4                                -> QuantityMismatch (billing)
# C: shipped 2, only 1 serialized unit in EPCIS         -> MissingSerializedData (quarantine)
# TDS total 279.00 but lines add up to 275.00           -> InvoiceTotalMismatch
inv_qty = {"A": 3, "B": 5, "C": 2}
asn_qty = {"A": 3, "B": 4, "C": 2}
inv2, total2 = invoice("INV-50002", "PO-1002", "201", inv_qty, stated_total_cents=27900)
assert total2 == 27500, total2
write("samples/discrepancies/invoice-810.edi", inv2)
write("samples/discrepancies/ship-notice-856.edi", ship_notice("ASN-70002", "PO-1002", "202", asn_qty, lots))
epcis_serials = {"A": ["A20001", "A20002", "A20003"], "B": ["B20001", "B20002", "B20003", "B20004"], "C": ["C20001"]}
epcis_lots = dict(lots, A=("LOTA9", "2028-06-30"))
sscc_disc, _ = sscc("1000000002")
write("samples/discrepancies/shipment-epcis.xml", epcis("PO-1002", "ASN-70002", epcis_serials, epcis_lots, sscc_disc))

# facts the C# tests rely on
for p in PRODUCTS:
    print(p.key, "gtin", p.gtin, "sgtin", p.sgtin("X"), "ndc11", p.ndc11)
print("GLN wholesaler", WHOLESALER_GLN, "pharmacy", PHARMACY_GLN, "manufacturer", MANUFACTURER_GLN)
print("SSCC clean", sscc_clean)
