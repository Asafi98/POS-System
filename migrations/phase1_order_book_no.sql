-- ============================================================================
-- Phase 1: Order Book Number
-- Run on BOTH pos_malir and pos_bukhari
-- ============================================================================

-- UP (apply)
ALTER TABLE orders ADD COLUMN book_no VARCHAR(30) NULL AFTER order_id;

-- Optional index for fast lookup / duplicate checks (per-database = per-branch)
CREATE INDEX idx_orders_book_no ON orders(book_no);


-- ============================================================================
-- ROLLBACK (revert)
-- DROP INDEX idx_orders_book_no ON orders;
-- ALTER TABLE orders DROP COLUMN book_no;
-- ============================================================================
