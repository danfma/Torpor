CREATE TABLE IF NOT EXISTS orders (
    id uuid PRIMARY KEY,
    number text NOT NULL,
    status text NOT NULL,
    notes text NULL,
    placed_at timestamp with time zone NULL,
    version integer NOT NULL,
    total_amount numeric NOT NULL,
    total_currency text NOT NULL
);
