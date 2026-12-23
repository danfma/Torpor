CREATE TABLE "customers" (
    "id" uuid NOT NULL,
    "name" text NOT NULL,
    CONSTRAINT "customers_pkey" PRIMARY KEY ("id")
);
CREATE TABLE "order_lines" (
    "id" uuid NOT NULL,
    "description" text NOT NULL,
    "quantity" integer NOT NULL,
    "order_id" uuid NOT NULL,
    CONSTRAINT "order_lines_pkey" PRIMARY KEY ("id")
);
CREATE TABLE "orders" (
    "id" uuid NOT NULL,
    "number" text NOT NULL,
    "status" text NOT NULL,
    "notes" text,
    "placed_at" timestamp with time zone,
    "version" integer NOT NULL,
    "total_amount" numeric NOT NULL,
    "total_currency" text NOT NULL,
    "customer_id" uuid,
    CONSTRAINT "orders_pkey" PRIMARY KEY ("id")
);
ALTER TABLE "orders" ADD CONSTRAINT "orders_status_enum_check" CHECK ("status" IN ('draft', 'placed'));
ALTER TABLE "order_lines" ADD CONSTRAINT "order_lines_order_id_fkey" FOREIGN KEY ("order_id") REFERENCES "orders" ("id");
ALTER TABLE "orders" ADD CONSTRAINT "orders_customer_id_fkey" FOREIGN KEY ("customer_id") REFERENCES "customers" ("id");
CREATE INDEX "order_lines_order_id_idx" ON "order_lines" ("order_id");
