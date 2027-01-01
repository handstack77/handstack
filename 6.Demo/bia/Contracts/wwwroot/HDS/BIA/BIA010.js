'use strict';
let $BIA010 = {
    hook: {
        pageLoad() {
            $demo.start('bia', () => $this.method.load());
        }
    },

    event: {
        btnRefresh_click() {
            $this.method.load();
        },

        async btnCollect_click() {
            const [result] = await $demo.call({ functionID: 'UD01', outputs: ['Form'] }) || [];
            if (result) {
                syn.$w.notify('success', `이벤트 ${$demo.number(result.InsertedCount)}건을 추가하고 ${$demo.number(result.RemovedCount)}건을 제거했습니다`);
                $this.method.load();
            }
        }
    },

    method: {
        async load() {
            const [types, logs] = await $demo.call({ functionID: 'LD01', outputs: ['Grid', 'Grid'] }) || [];
            if (types == null) {
                return;
            }

            syn.uicontrols.$opengrid.setValue('grdType', types);
            syn.uicontrols.$opengrid.setValue('grdLog', logs);
            syn.$l.get('lblPending').textContent = `미수집 ${$demo.number(types.reduce((total, item) => total + item.PendingCount, 0))}건`;
        }
    }
};
