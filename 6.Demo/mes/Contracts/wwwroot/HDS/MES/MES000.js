'use strict';
let $MES000 = {
    hook: {
        pageLoad() {
            $demo.start('mes', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdOpenOrder_rowDoubleClick() {
            location.href = '/view/MES/MES030.html';
        }
    },

    method: {
        async load() {
            const result = await $demo.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, daily, equipments, openOrders] = result;
            for (const name of ['WeekGoodQty', 'WeekDefectRate', 'OpenOrders', 'LateOrders', 'RunningEquipments', 'AlarmEquipments']) {
                syn.$l.get(`lbl${name}`).textContent = $demo.number(summary[name]);
            }

            syn.uicontrols.$echarts.setValue('chtDaily', daily);
            syn.uicontrols.$opengrid.setValue('grdEquipment', equipments);
            syn.uicontrols.$opengrid.setValue('grdOpenOrder', openOrders);
            $demo.updateGridState('grdOpenOrder', 'lblOpenOrderCount', 'divOpenOrderEmpty');
        }
    }
};
