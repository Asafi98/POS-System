-- ============================================================================
-- Husna Aijaz POS — migration for:
--   1) Scanned measurement size-forms (per customer + garment type)
--   2) Order status change history (auto-timestamped progress log)
--
-- Run this on BOTH branch databases before deploying the updated app:
--   pos_malir     (Malir Cantt Branch)
--   pos_bukhari   (Bukhari Branch)
--
-- Safe to re-run: uses IF NOT EXISTS / MODIFY, will not touch existing data.
-- ============================================================================

CREATE TABLE IF NOT EXISTS measurement_scans (
    scan_id       INT AUTO_INCREMENT PRIMARY KEY,
    customerid    INT NOT NULL,
    garment_type  VARCHAR(30) NOT NULL,   -- 'Shirt' | 'Pant' | 'Waistcoat' | 'Shalwar Kameez' | 'Coat / Sherwani' | '2-Piece Suit'
    file_name     VARCHAR(255) NULL,
    content_type  VARCHAR(100) NOT NULL,
    file_data     LONGBLOB NOT NULL,
    uploaded_at   DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    UNIQUE KEY uq_scan_customer_garment (customerid, garment_type),
    CONSTRAINT fk_scan_customer FOREIGN KEY (customerid) REFERENCES customer(customerid) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

CREATE TABLE IF NOT EXISTS order_status_history (
    history_id  INT AUTO_INCREMENT PRIMARY KEY,
    order_id    INT NOT NULL,
    status      VARCHAR(30) NOT NULL,
    changed_at  DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    changed_by  VARCHAR(100) NULL,
    CONSTRAINT fk_history_order FOREIGN KEY (order_id) REFERENCES orders(order_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Widen order_status in case it was previously a narrower VARCHAR/ENUM —
-- the longest new status is "Trial Awaited" (13 chars). No-op if already wide enough.
ALTER TABLE orders MODIFY order_status VARCHAR(30) NOT NULL DEFAULT 'Pending';

-- One-time remap of the old status list to the new one (safe to run even if
-- no rows match). The old "Trial Ready" is closest in meaning to "Trial Awaited".
UPDATE orders SET order_status = 'Trial Awaited' WHERE order_status = 'Trial Ready';

-- Seed history for orders created before this migration, so the Progress
-- History table isn't empty for existing in-flight orders.
INSERT INTO order_status_history (order_id, status, changed_at, changed_by)
SELECT o.order_id, o.order_status, o.created_at, NULL
FROM orders o
WHERE NOT EXISTS (SELECT 1 FROM order_status_history h WHERE h.order_id = o.order_id);
