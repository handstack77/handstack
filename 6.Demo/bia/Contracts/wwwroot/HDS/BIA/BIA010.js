'use strict';
let $BIA010 = {
    hook: {
        pageLoad() {
            $bia.start('bia', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        async btnCollect_click() {
            const [result] = await $bia.call({ functionID: 'UD01', outputs: ['Form'] }) || [];
            if (result) {
                syn.$w.notify('success', `이벤트 ${$bia.number(result.InsertedCount)}건을 추가하고 ${$bia.number(result.RemovedCount)}건을 제거했습니다`);
                $this.method.load();
            }
        }
    },

    method: {
        async load() {
            const [types, logs] = await $bia.call({ functionID: 'LD01', outputs: ['Grid', 'Grid'] }) || [];
            if (types == null) {
                return;
            }

            syn.uicontrols.$auigrid.setValue('grdType', types);
            syn.uicontrols.$auigrid.setValue('grdLog', logs);
            syn.$l.get('lblPending').textContent = `미수집 ${$bia.number(types.reduce((total, item) => total + item.PendingCount, 0))}건`;
        }
    }
};
