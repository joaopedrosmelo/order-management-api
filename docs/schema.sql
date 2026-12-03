CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" character varying(150) NOT NULL,
    "ProductVersion" character varying(32) NOT NULL,
    CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY ("MigrationId")
);

START TRANSACTION;
CREATE TABLE "Orders" (
    "Id" uuid NOT NULL,
    "CustomerId" character varying(64) NOT NULL,
    "Status" character varying(20) NOT NULL,
    "TotalAmount" numeric(18,2) NOT NULL,
    "CreatedAt" timestamp with time zone NOT NULL,
    "UpdatedAt" timestamp with time zone,
    "IdempotencyKey" character varying(100) NOT NULL,
    "RequestHash" character varying(64) NOT NULL,
    "Version" integer NOT NULL,
    CONSTRAINT "PK_Orders" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_Orders_TotalAmount_NonNegative" CHECK ("TotalAmount" >= 0)
);

CREATE TABLE "OutboxMessages" (
    "Id" uuid NOT NULL,
    "Type" character varying(200) NOT NULL,
    "Content" text NOT NULL,
    "OccurredAt" timestamp with time zone NOT NULL,
    "ProcessedAt" timestamp with time zone,
    "Attempts" integer NOT NULL,
    "LastError" character varying(2000),
    CONSTRAINT "PK_OutboxMessages" PRIMARY KEY ("Id")
);

CREATE TABLE "Products" (
    "Id" character varying(64) NOT NULL,
    "Name" character varying(200) NOT NULL,
    "UnitPrice" numeric(18,2) NOT NULL,
    "StockQuantity" integer NOT NULL,
    CONSTRAINT "PK_Products" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_Products_StockQuantity_NonNegative" CHECK ("StockQuantity" >= 0),
    CONSTRAINT "CK_Products_UnitPrice_NonNegative" CHECK ("UnitPrice" >= 0)
);

CREATE TABLE "OrderItems" (
    "OrderId" uuid NOT NULL,
    "ProductId" character varying(64) NOT NULL,
    "Quantity" integer NOT NULL,
    "UnitPrice" numeric(18,2) NOT NULL,
    "Subtotal" numeric(18,2) NOT NULL,
    CONSTRAINT "PK_OrderItems" PRIMARY KEY ("OrderId", "ProductId"),
    CONSTRAINT "CK_OrderItems_Quantity_Positive" CHECK ("Quantity" > 0),
    CONSTRAINT "CK_OrderItems_UnitPrice_NonNegative" CHECK ("UnitPrice" >= 0),
    CONSTRAINT "FK_OrderItems_Orders_OrderId" FOREIGN KEY ("OrderId") REFERENCES "Orders" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_OrderItems_Products_ProductId" FOREIGN KEY ("ProductId") REFERENCES "Products" ("Id") ON DELETE RESTRICT
);

INSERT INTO "Products" ("Id", "Name", "StockQuantity", "UnitPrice")
VALUES ('PROD-001', 'Wireless Mouse', 100, 50.0);
INSERT INTO "Products" ("Id", "Name", "StockQuantity", "UnitPrice")
VALUES ('PROD-002', 'USB-C Cable', 100, 50.0);
INSERT INTO "Products" ("Id", "Name", "StockQuantity", "UnitPrice")
VALUES ('PROD-003', 'Mechanical Keyboard', 25, 129.9);
INSERT INTO "Products" ("Id", "Name", "StockQuantity", "UnitPrice")
VALUES ('PROD-004', '27" Monitor', 5, 899.0);
INSERT INTO "Products" ("Id", "Name", "StockQuantity", "UnitPrice")
VALUES ('PROD-005', 'Webcam (out of stock)', 0, 75.5);

CREATE INDEX "IX_OrderItems_ProductId" ON "OrderItems" ("ProductId");

CREATE INDEX "IX_Orders_CustomerId_CreatedAt" ON "Orders" ("CustomerId", "CreatedAt" DESC);

CREATE UNIQUE INDEX "IX_Orders_CustomerId_IdempotencyKey" ON "Orders" ("CustomerId", "IdempotencyKey");

CREATE INDEX "IX_OutboxMessages_Pending" ON "OutboxMessages" ("OccurredAt") WHERE "ProcessedAt" IS NULL;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261203005407_InitialCreate', '10.0.15');

COMMIT;

