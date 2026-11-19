-- ============================================================================
-- Performance Indexes Migration
-- Run on BOTH pos_malir AND pos_bukhari
--
-- These are ADDITIVE ONLY — no data is modified, no columns changed.
-- If an index already exists, MySQL will show "Duplicate key name" error —
-- that's harmless, just skip it and continue to the next statement.
--
-- Run each statement one at a time in the DigitalOcean DB console.
-- ============================================================================


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: orders  (most queried table — every page touches it)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetPendingAsync, Factory stage filtering
CREATE INDEX idx_orders_order_status ON orders(order_status);

-- Used by: GetAllWithItemsAsync, LoadBranchOrdersAsync (ORDER BY created_at DESC)
CREATE INDEX idx_orders_created_at ON orders(created_at);

-- Used by: GetPendingAsync (WHERE delivery_date >= CURDATE() AND DATEDIFF <= 7)
CREATE INDEX idx_orders_delivery_date ON orders(delivery_date);

-- Used by: Overdue queries (WHERE closed_at IS NOT NULL AND DATEDIFF > 2)
CREATE INDEX idx_orders_closed_at ON orders(closed_at);

-- Used by: JOIN to invoices in LoadBranchOrdersAsync, overdue queries
CREATE INDEX idx_orders_invoice_id ON orders(invoice_id);

-- Used by: JOIN to customer in multiple queries
CREATE INDEX idx_orders_customerid ON orders(customerid);

-- Used by: JOIN to outlets
CREATE INDEX idx_orders_outlet_id ON orders(outlet_id);

-- Used by: Factory stage view filtering
CREATE INDEX idx_orders_factory_stage ON orders(factory_stage);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: order_items  (second most queried — every order detail needs items)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: Every items fetch (WHERE order_id IN @ids) — CRITICAL
CREATE INDEX idx_order_items_order_id ON order_items(order_id);

-- Used by: Sent to Factory queries, per-item tracking filters
CREATE INDEX idx_order_items_item_status ON order_items(item_status);

-- Used by: Garment type summary (GROUP BY garment_type)
CREATE INDEX idx_order_items_garment_type ON order_items(garment_type);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: factory_status_history  (factory stage tracking)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: Correlated subquery (SELECT MAX(changed_at) WHERE order_id=...) — CRITICAL
-- Also used by: GetStageHistoryAsync, GetStageAveragesAsync
CREATE INDEX idx_fsh_order_changed ON factory_status_history(order_id, changed_at);

-- Used by: GetThroughputAsync (WHERE changed_at on a specific date)
CREATE INDEX idx_fsh_changed_at ON factory_status_history(changed_at);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: order_status_history  (order status tracking)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetStatusHistoryAsync (WHERE order_id=@id)
CREATE INDEX idx_osh_order_id ON order_status_history(order_id);

-- Used by: GetItemStatusHistoryAsync (WHERE order_item_id=@id)
CREATE INDEX idx_osh_order_item_id ON order_status_history(order_item_id);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: order_item_remarks  (remarks on order items)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetRemarksAsync (WHERE order_item_id=@id)
CREATE INDEX idx_remarks_order_item_id ON order_item_remarks(order_item_id);

-- Used by: GetOrderRemarksAsync (WHERE order_id=@id)
CREATE INDEX idx_remarks_order_id ON order_item_remarks(order_id);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: invoices  (sales and billing)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetByDateRangeAsync, GetMonthlySalesAsync (WHERE invoice_date BETWEEN)
CREATE INDEX idx_invoices_date_void ON invoices(invoice_date, is_void);

-- Used by: GetByCustomerAsync, outstanding balance queries
CREATE INDEX idx_invoices_customerid ON invoices(customerid);

-- Used by: Overdue payment queries (WHERE balance > 0 AND is_void = 0)
CREATE INDEX idx_invoices_balance ON invoices(is_void, balance);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: invoice_items  (line items on invoices)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetItemsAsync, correlated COUNT subqueries — CRITICAL
CREATE INDEX idx_invoice_items_invoice_id ON invoice_items(invoice_id);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: customer  (customer records)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: SearchAsync (WHERE customername LIKE or customerphone LIKE)
-- Note: Leading % in LIKE prevents full index use, but this helps with
-- sorted scans and covering queries
CREATE INDEX idx_customer_active_name ON customer(is_active, customername);
CREATE INDEX idx_customer_phone ON customer(customerphone);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: customer_payments  (payment tracking)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetPaymentHistoryAsync (WHERE customerid=@id)
CREATE INDEX idx_cp_customerid ON customer_payments(customerid);

-- Used by: Report queries (WHERE payment_date BETWEEN)
CREATE INDEX idx_cp_payment_date ON customer_payments(payment_date);

-- Used by: Double-counting prevention (WHERE invoice_id=...)
CREATE INDEX idx_cp_invoice_id ON customer_payments(invoice_id);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: products  (product catalog)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetAllAsync, SearchAsync (WHERE is_active=1)
CREATE INDEX idx_products_active ON products(is_active, pro_name);

-- Used by: SearchAsync (WHERE pro_barcode = @b)
CREATE INDEX idx_products_barcode ON products(pro_barcode);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: stocks  (inventory)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: AddStockAsync ON DUPLICATE KEY, invoice stock deduction
CREATE UNIQUE INDEX idx_stocks_pro_outlet ON stocks(pro_id, outlet_id);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: expenses  (expense tracking)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetAllAsync, GetMonthlyExpensesAsync (WHERE expense_date BETWEEN)
CREATE INDEX idx_expenses_date ON expenses(expense_date);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: vendors / vendor_payments  (supplier tracking)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: GetPaymentHistoryAsync (WHERE vendor_id=@id)
CREATE INDEX idx_vp_vendor_id ON vendor_payments(vendor_id);

-- Used by: GetPurchasesAsync (WHERE vendor_id=@vid)
CREATE INDEX idx_vpurch_vendor_id ON vendor_purchases(vendor_id);


-- ═══════════════════════════════════════════════════════════════════════════
-- TABLE: measurement tables  (customer measurements)
-- ═══════════════════════════════════════════════════════════════════════════

-- Used by: All measurement lookups (WHERE customerid=@id)
-- Note: measurement_scans already has UNIQUE KEY on (customerid, garment_type)
CREATE INDEX idx_shirt_customerid ON shirt(customerid);
CREATE INDEX idx_pant_customerid ON pant(customerid);
CREATE INDEX idx_waistcoat_customerid ON waistcoat(customerid);
CREATE INDEX idx_shalwar_kameez_customerid ON shalwar_kameez(customerid);
CREATE INDEX idx_coat_customerid ON coat(customerid);
CREATE INDEX idx_suit_2piece_customerid ON suit_2piece(customerid);


-- ════════════════════════════════════════════════════════════════════
-- DONE! All indexes are additive-only. No data was changed.
-- If any statement showed "Duplicate key name", that just means
-- the index already existed — completely harmless.
-- ════════════════════════════════════════════════════════════════════
