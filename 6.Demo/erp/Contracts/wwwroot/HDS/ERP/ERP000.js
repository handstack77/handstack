'use strict';
let $ERP000 = {
    hook: {
        pageLoad() {
            $erp.start('erp', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdOpenOrder_cellDoubleClick({ item: row }) {
            location.href = `/view/ERP/ERP031.html?orderNo=${encodeURIComponent(row.OrderNo)}`;
        }
    },

    method: {
        async load() {
            const result = await $erp.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, monthlySales, openOrders, shortages] = result;
            syn.$l.get('lblMonthSales').textContent = $erp.number(summary.MonthSales);
            syn.$l.get('lblOpenOrders').textContent = $erp.number(summary.OpenOrders);
            syn.$l.get('lblOutstanding').textContent = $erp.number(summary.Outstanding);
            syn.$l.get('lblShortageItems').textContent = $erp.number(summary.ShortageItems);

            syn.uicontrols.$echarts.setValue('chtSales', monthlySales.map((item) => ({ ...item, SalesMillion: Math.round(item.SupplyAmount / 10000) / 100 })));
            syn.uicontrols.$auigrid.setValue('grdMonthlySales', monthlySales);
            syn.uicontrols.$auigrid.setValue('grdOpenOrder', openOrders);
            syn.uicontrols.$auigrid.setValue('grdShortage', shortages);
            $erp.updateGridState('grdOpenOrder', 'lblOpenOrderCount', 'divOpenOrderEmpty');
            $erp.updateGridState('grdShortage', 'lblShortageCount', 'divShortageEmpty');
        }
    }
};
