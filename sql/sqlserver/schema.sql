-- SQL Server version of the sample receiving and inventory schema.
-- The demo itself uses SQLite (src/DscsaBridge.Inventory/schema.sqlite.sql) so it runs without a server;
-- this file shows the same model for teams on SQL Server. Run it in an empty database.

CREATE TABLE dbo.product (
    ndc11        CHAR(11)       NOT NULL CONSTRAINT pk_product PRIMARY KEY,
    gtin         CHAR(14)       NULL,
    description  NVARCHAR(200)  NULL
);

CREATE TABLE dbo.receipt (
    receipt_id             BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT pk_receipt PRIMARY KEY,
    purchase_order_number  NVARCHAR(30)    NULL,
    invoice_number         NVARCHAR(30)    NULL,
    shipment_id            NVARCHAR(30)    NULL,
    received_at            DATETIMEOFFSET  NOT NULL,
    status                 VARCHAR(20)     NOT NULL
        CONSTRAINT ck_receipt_status CHECK (status IN ('accepted', 'needs_review'))
);

CREATE TABLE dbo.invoice_line (
    receipt_id       BIGINT         NOT NULL CONSTRAINT fk_invoice_line_receipt REFERENCES dbo.receipt (receipt_id),
    line_number      NVARCHAR(20)   NOT NULL,
    ndc11            CHAR(11)       NOT NULL CONSTRAINT fk_invoice_line_product REFERENCES dbo.product (ndc11),
    quantity         DECIMAL(12, 3) NOT NULL,
    unit_of_measure  CHAR(2)        NULL,
    unit_price       DECIMAL(12, 4) NOT NULL,
    CONSTRAINT pk_invoice_line PRIMARY KEY (receipt_id, line_number)
);

CREATE TABLE dbo.shipment_line (
    shipment_line_id  BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT pk_shipment_line PRIMARY KEY,
    receipt_id        BIGINT         NOT NULL CONSTRAINT fk_shipment_line_receipt REFERENCES dbo.receipt (receipt_id),
    ndc11             CHAR(11)       NOT NULL CONSTRAINT fk_shipment_line_product REFERENCES dbo.product (ndc11),
    lot_number        NVARCHAR(20)   NULL,
    expiration_date   DATE           NULL,
    quantity          DECIMAL(12, 3) NOT NULL
);

-- GTIN + serial number identifies one package; receiving it twice is a red flag.
CREATE TABLE dbo.serialized_item (
    gtin             CHAR(14)      NOT NULL,
    serial_number    NVARCHAR(20)  NOT NULL,
    ndc11            CHAR(11)      NULL CONSTRAINT fk_serialized_item_product REFERENCES dbo.product (ndc11),
    lot_number       NVARCHAR(20)  NULL,
    expiration_date  DATE          NULL,
    receipt_id       BIGINT        NOT NULL CONSTRAINT fk_serialized_item_receipt REFERENCES dbo.receipt (receipt_id),
    status           VARCHAR(20)   NOT NULL
        CONSTRAINT ck_serialized_item_status CHECK (status IN ('available', 'quarantined')),
    CONSTRAINT pk_serialized_item PRIMARY KEY (gtin, serial_number)
);

CREATE TABLE dbo.reconciliation_issue (
    issue_id    BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT pk_reconciliation_issue PRIMARY KEY,
    receipt_id  BIGINT          NOT NULL CONSTRAINT fk_issue_receipt REFERENCES dbo.receipt (receipt_id),
    issue_type  VARCHAR(40)     NOT NULL,
    severity    VARCHAR(10)     NOT NULL,
    ndc11       CHAR(11)        NULL,
    message     NVARCHAR(1000)  NOT NULL
);

-- Original documents as received. DSCSA requires keeping transaction data for six years.
CREATE TABLE dbo.transaction_document (
    document_id    BIGINT IDENTITY(1, 1) NOT NULL CONSTRAINT pk_transaction_document PRIMARY KEY,
    receipt_id     BIGINT          NOT NULL CONSTRAINT fk_document_receipt REFERENCES dbo.receipt (receipt_id),
    document_type  VARCHAR(10)     NOT NULL
        CONSTRAINT ck_document_type CHECK (document_type IN ('X12-810', 'X12-856', 'EPCIS')),
    content        NVARCHAR(MAX)   NOT NULL,
    received_at    DATETIMEOFFSET  NOT NULL
);
GO

CREATE VIEW dbo.on_hand AS
SELECT s.ndc11,
       p.description,
       s.lot_number,
       s.expiration_date,
       s.status,
       COUNT(*) AS units
FROM dbo.serialized_item AS s
LEFT JOIN dbo.product AS p ON p.ndc11 = s.ndc11
GROUP BY s.ndc11, p.description, s.lot_number, s.expiration_date, s.status;
GO
