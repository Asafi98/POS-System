window.printElement = function (elementId) {
    var el = document.getElementById(elementId);
    if (!el) { alert('Print area not found.'); return; }

    var w = window.open('', '_blank', 'width=900,height=700');
    w.document.write(`
        <!DOCTYPE html>
        <html>
        <head>
            <title>Husna Aijaz POS — Print</title>
            <style>
                * { box-sizing: border-box; margin: 0; padding: 0; }
                body { font-family: 'Segoe UI', Arial, sans-serif; font-size: 13px; color: #000; padding: 20px; }
                .print-header { text-align: center; border-bottom: 2px solid #000; padding-bottom: 14px; margin-bottom: 18px; }
                .print-header h1 { font-size: 22px; font-weight: 700; }
                .print-header p { font-size: 12px; color: #555; margin-top: 4px; }
                .print-meta { display: flex; justify-content: space-between; margin-bottom: 16px; font-size: 12px; color: #444; }
                .section-title { font-size: 13px; font-weight: 700; text-transform: uppercase; letter-spacing: 0.5px; border-bottom: 1px solid #ccc; padding-bottom: 4px; margin: 16px 0 10px; }
                table { width: 100%; border-collapse: collapse; margin-bottom: 16px; }
                th { background: #f0f0f0; font-weight: 600; font-size: 11px; text-transform: uppercase; padding: 7px 10px; border: 1px solid #ccc; text-align: left; }
                td { padding: 7px 10px; border: 1px solid #ddd; vertical-align: top; }
                tr:nth-child(even) td { background: #fafafa; }
                .badge { display: inline-block; padding: 2px 8px; border-radius: 10px; font-size: 11px; font-weight: 600; border: 1px solid #999; }
                .info-grid { display: grid; grid-template-columns: 1fr 1fr; gap: 8px 20px; margin-bottom: 16px; }
                .info-row { display: flex; gap: 8px; font-size: 12px; padding: 4px 0; border-bottom: 1px solid #eee; }
                .info-row .lbl { color: #666; min-width: 130px; font-weight: 600; }
                .totals { width: 280px; margin-left: auto; }
                .totals-row { display: flex; justify-content: space-between; padding: 5px 0; font-size: 13px; border-bottom: 1px solid #eee; }
                .totals-row.grand { font-weight: 700; font-size: 15px; border-top: 2px solid #000; border-bottom: none; padding-top: 8px; }
                .footer { margin-top: 30px; border-top: 1px solid #ccc; padding-top: 12px; font-size: 11px; color: #666; display: flex; justify-content: space-between; }
                .no-print { display: none !important; }
                .stat-card, .card { border: 1px solid #ccc; border-radius: 6px; padding: 10px; margin-bottom: 10px; background: white; }
                h2 { font-size: 16px; margin-bottom: 10px; }
                h3 { font-size: 14px; margin: 12px 0 6px; }
                .alert { display: none; }
                button, .btn, .btn-row, .tab-bar, .modal-overlay { display: none !important; }
                input, select, textarea { border: 1px solid #ccc; padding: 4px 6px; background: white; font-size: 12px; }
                @page { margin: 1.5cm; }
            </style>
        </head>
        <body>
            <div class="print-header">
                <h1>🏪 Husna Aijaz</h1>
                <p>Point of Sale System &nbsp;|&nbsp; Printed on: ${new Date().toLocaleString()}</p>
            </div>
            ${el.innerHTML}
            <div class="footer">
                <span>Husna Aijaz POS System</span>
                <span>Printed: ${new Date().toLocaleDateString()}</span>
            </div>
        </body>
        </html>
    `);
    w.document.close();
    w.focus();
    setTimeout(function () { w.print(); }, 600);
};
