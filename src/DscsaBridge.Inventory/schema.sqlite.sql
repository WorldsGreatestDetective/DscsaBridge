-- Sample receiving and inventory schema (SQLite).
-- A SQL Server version of the same tables is in sql/sqlserver/schema.sql.

CREATE TABLE IF NOT EXISTS product (
    ndc11        TEXT PRIMARY KEY,          -- 11-digit NDC, digits only
    gtin         TEXT,                      -- 14-digit GTIN from the package barcode
    description  TEXT
);

-- One delivery: an invoice, its ship notice and its EPCIS data received together.
CREATE TABLE IF NOT EXISTS receipt (
    receipt_id             INTEGER PRIMARY KEY AUTOINCREMENT,
    purchase_order_number  TEXT,
    invoice_number         TEXT,
    shipment_id            TEXT,
    received_at            TEXT NOT NULL,
    status                 TEXT NOT NULL CHECK (status IN ('accepted', 'needs_review'))
);

CREATE TABLE IF NOT EXISTS invoice_line (
    receipt_id       INTEGER NOT NULL REFERENCES receipt (receipt_id),
    line_number      TEXT NOT NULL,
    ndc11            TEXT NOT NULL REFERENCES product (ndc11),
    quantity         NUMERIC NOT NULL,
    unit_of_measure  TEXT,
    unit_price       NUMERIC NOT NULL,
    PRIMARY KEY (receipt_id, line_number)
);

CREATE TABLE IF NOT EXISTS shipment_line (
    shipment_line_id  INTEGER PRIMARY KEY AUTOINCREMENT,
    receipt_id        INTEGER NOT NULL REFERENCES receipt (receipt_id),
    ndc11             TEXT NOT NULL REFERENCES product (ndc11),
    lot_number        TEXT,
    expiration_date   TEXT,
    quantity          NUMERIC NOT NULL
);

-- One row per serialized package. GTIN + serial number identifies a package uniquely,
-- so a second receipt of the same package is a red flag (possible counterfeit or data error).
CREATE TABLE IF NOT EXISTS serialized_item (
    gtin             TEXT NOT NULL,
    serial_number    TEXT NOT NULL,
    ndc11            TEXT REFERENCES product (ndc11),
    lot_number       TEXT,
    expiration_date  TEXT,
    receipt_id       INTEGER NOT NULL REFERENCES receipt (receipt_id),
    status           TEXT NOT NULL CHECK (status IN ('available', 'quarantined')),
    PRIMARY KEY (gtin, serial_number)
);

CREATE TABLE IF NOT EXISTS reconciliation_issue (
    issue_id    INTEGER PRIMARY KEY AUTOINCREMENT,
    receipt_id  INTEGER NOT NULL REFERENCES receipt (receipt_id),
    issue_type  TEXT NOT NULL,
    severity    TEXT NOT NULL,
    ndc11       TEXT,
    message     TEXT NOT NULL
);

-- The original documents, kept as received. DSCSA requires keeping transaction data for six years.
CREATE TABLE IF NOT EXISTS transaction_document (
    document_id    INTEGER PRIMARY KEY AUTOINCREMENT,
    receipt_id     INTEGER NOT NULL REFERENCES receipt (receipt_id),
    document_type  TEXT NOT NULL CHECK (document_type IN ('X12-810', 'X12-856', 'EPCIS')),
    content        TEXT NOT NULL,
    received_at    TEXT NOT NULL
);

CREATE VIEW IF NOT EXISTS on_hand AS
SELECT s.ndc11,
       p.description,
       s.lot_number,
       s.expiration_date,
       s.status,
       COUNT(*) AS units
FROM serialized_item AS s
LEFT JOIN product AS p ON p.ndc11 = s.ndc11
GROUP BY s.ndc11, p.description, s.lot_number, s.expiration_date, s.status;
