'use strict';
let $ERP000 = {
    hook: {
        pageLoad() {
            $demo.start('erp', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdOpenOrder_rowDoubleClick(elID, rowIndex, row) {
            location.href = `/view/ERP/ERP031.html?orderNo=${encodeURIComponent(row.OrderNo)}`;
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, monthlySales, openOrders, shortages] = result;
            syn.$l.get('lblMonthSales').textContent = $demo.number(summary.MonthSales);
            syn.$l.get('lblOpenOrders').textContent = $demo.number(summary.OpenOrders);
            syn.$l.get('lblOutstanding').textContent = $demo.number(summary.Outstanding);
            syn.$l.get('lblShortageItems').textContent = $demo.number(summary.ShortageItems);

            syn.uicontrols.$echarts.setValue('chtSales', monthlySales.map((item) => ({ ...item, SalesMillion: Math.round(item.SupplyAmount / 10000) / 100 })));
            syn.uicontrols.$opengrid.setValue('grdMonthlySales', monthlySales);
            syn.uicontrols.$opengrid.setValue('grdOpenOrder', openOrders);
            syn.uicontrols.$opengrid.setValue('grdShortage', shortages);
            $demo.updateGridState('grdOpenOrder', 'lblOpenOrderCount', 'divOpenOrderEmpty');
            $demo.updateGridState('grdShortage', 'lblShortageCount', 'divShortageEmpty');
        }
    }
};
