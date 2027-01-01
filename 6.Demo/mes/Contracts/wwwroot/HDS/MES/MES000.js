'use strict';
let $MES000 = {
    hook: {
        pageLoad() {
            $mes.start('mes', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        grdOpenOrder_cellDoubleClick() {
            location.href = '/view/MES/MES030.html';
        }
    },

    method: {
        async load() {
            const result = await $mes.call({ functionID: 'LD01', outputs: ['Form', 'Grid', 'Grid', 'Grid'] });
            if (result == null) {
                return;
            }

            const [summary, daily, equipments, openOrders] = result;
            for (const name of ['WeekGoodQty', 'WeekDefectRate', 'OpenOrders', 'LateOrders', 'RunningEquipments', 'AlarmEquipments']) {
                syn.$l.get(`lbl${name}`).textContent = $mes.number(summary[name]);
            }

            syn.uicontrols.$echarts.setValue('chtDaily', daily);
            syn.uicontrols.$auigrid.setValue('grdEquipment', equipments);
            syn.uicontrols.$auigrid.setValue('grdOpenOrder', openOrders);
            $mes.updateGridState('grdOpenOrder', 'lblOpenOrderCount', 'divOpenOrderEmpty');
        }
    }
};
