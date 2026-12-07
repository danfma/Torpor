CREATE TABLE IF NOT EXISTS customers (
    id uuid PRIMARY KEY,
    name text NOT NULL
);

CREATE TABLE IF NOT EXISTS orders (
    id uuid PRIMARY KEY,
    number text NOT NULL,
    status text NOT NULL,
    notes text NULL,
    placed_at timestamp with time zone NULL,
    version integer NOT NULL,
    total_amount numeric NOT NULL,
    total_currency text NOT NULL,
    customer_id uuid NULL REFERENCES customers (id)
);

CREATE TABLE IF NOT EXISTS order_lines (
    id uuid PRIMARY KEY,
    description text NOT NULL,
    quantity integer NOT NULL,
    order_id uuid NOT NULL REFERENCES orders (id)
);

-- The lazy load of Order.Lines and the delete and orphan cascades filter by it.
CREATE INDEX IF NOT EXISTS order_lines_order_id_idx ON order_lines (order_id);

-- A database created before orders pointed to customers keeps its table: add the column once.
ALTER TABLE orders ADD COLUMN IF NOT EXISTS customer_id uuid NULL REFERENCES customers (id);

-- Tenant-owned notes deliberately allow equal identifiers in separate tenant scopes.
CREATE TABLE IF NOT EXISTS order_notes (
    id uuid NOT NULL,
    tenant_id uuid NOT NULL,
    text text NOT NULL,
    PRIMARY KEY (tenant_id, id)
);
